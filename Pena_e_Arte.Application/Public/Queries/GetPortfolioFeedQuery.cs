using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Entities;
using StackExchange.Redis;

namespace Pena_e_Arte.Application.Public.Queries;

public record GetPortfolioFeedQuery(
    double? Lat,
    double? Lng,
    double RadiusKm,
    int Page,
    int PageSize = 24,
    string? Style = null,
    string? Category = null,
    string? Search = null,
    string? Sort = null) : IRequest<PortfolioFeedPage>
{
    /// <summary>Latest upload first. Also what a missing <see cref="Sort"/> means.</summary>
    public const string SortNewest = "newest";

    /// <summary>Nearest studio first, then latest upload. Needs <see cref="Lat"/> and <see cref="Lng"/>.</summary>
    public const string SortNearest = "nearest";
}

public class GetPortfolioFeedHandler(IAppDbContext db, IConnectionMultiplexer redis)
    : IRequestHandler<GetPortfolioFeedQuery, PortfolioFeedPage>
{
    public async Task<PortfolioFeedPage> Handle(
        GetPortfolioFeedQuery query, CancellationToken ct)
    {
        // Approved: public portfolio discovery — no tenant scope required.
        // All IgnoreQueryFilters calls below are intentional (cross-tenant public data).

        static double Haversine(double lat1, double lon1, double lat2, double lon2)
        {
            const double R = 6371.0;
            double dLat = (lat2 - lat1) * Math.PI / 180;
            double dLon = (lon2 - lon1) * Math.PI / 180;
            double a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                     + Math.Cos(lat1 * Math.PI / 180) * Math.Cos(lat2 * Math.PI / 180)
                     * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
            return R * 2 * Math.Atan2(Math.Sqrt(a), Math.Sqrt(1 - a));
        }

        // 1. Optional: the studios within radius, with their distance (the nearest sort orders by it).
        Dictionary<Guid, double>? studioDistance = null;
        if (query.Lat.HasValue && query.Lng.HasValue)
        {
            // Awaited before anything reads it: a visitor who leaves cancels the query, and only an awaited one says so
            // (OperationCanceledException). The middleware knows that as a closed request, not as an error.
            List<(Guid Id, double Lat, double Lng)> allStudios = (await db.Studios
                    .IgnoreQueryFilters()
                    .Where(s => s.IsActive)
                    .Select(s => new { s.Id, s.Latitude, s.Longitude })
                    .ToListAsync(ct))
                .Select(s => (s.Id, s.Latitude, s.Longitude))
                .ToList();

            studioDistance = allStudios
                .Select(s => (s.Id, Km: Haversine(query.Lat.Value, query.Lng.Value, s.Lat, s.Lng)))
                .Where(s => s.Km <= query.RadiusKm)
                .ToDictionary(s => s.Id, s => s.Km);
        }

        // 2. Load portfolio images with artist.
        IQueryable<PortfolioImage> imageQuery = db.PortfolioImages
            .IgnoreQueryFilters()
            .Include(p => p.Artist)
            .Where(p => p.Artist.DeletedAt == null && !string.IsNullOrEmpty(p.Artist.Slug))
            // A studio whose owner took it off Discover is not offered here either. In the query, not after
            // paging, so a page is never short because of images nobody may see. Studio has no query filter.
            .Where(p => !db.Studios.Any(s => s.Id == p.StudioId && !s.ListedOnDiscover))
            // An inactive studio's images are out here too, before paging and counting, so the total never counts
            // an image nobody is shown.
            .Where(p => db.Studios.Any(s => s.Id == p.StudioId && s.IsActive));

        if (studioDistance is not null)
        {
            List<Guid> studiosInRadius = studioDistance.Keys.ToList();
            imageQuery = imageQuery.Where(p => studiosInRadius.Contains(p.StudioId));
        }

        if (!string.IsNullOrWhiteSpace(query.Style))
            imageQuery = imageQuery.Where(p => p.Style == query.Style);

        if (!string.IsNullOrWhiteSpace(query.Category))
            imageQuery = imageQuery.Where(p => p.Category == query.Category);

        // Known limitation: leading-wildcard Contains() across 4 columns can't use an index and
        // runs on every debounced keystroke from this unauthenticated public endpoint. Matches
        // existing precedent (GetArtistsQuery/GetClientsQuery) rather than introducing a new
        // pattern; revisit with full-text search or a MySQL FULLTEXT index if this becomes hot.
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            string search = query.Search.Trim().ToLower();

            // Specializations is a JSON-converted List<string> column — EF Core can't translate
            // a LINQ predicate over its pre-conversion collection shape into SQL, so matching it
            // against the search term has to happen after a small, separate materialization
            // (same pattern as the Haversine studio pre-filter above), not inside imageQuery.
            List<Guid> specializationMatchArtistIds = (await db.Artists
                    .IgnoreQueryFilters()
                    .Select(a => new { a.Id, a.Specializations })
                    .ToListAsync(ct))
                .Where(a => a.Specializations.Any(s => s.Contains(search)))
                .Select(a => a.Id)
                .ToList();

            imageQuery = imageQuery.Where(p =>
                (p.Style != null && p.Style.ToLower().Contains(search)) ||
                p.Artist.FirstName.ToLower().Contains(search) ||
                p.Artist.LastName.ToLower().Contains(search) ||
                specializationMatchArtistIds.Contains(p.ArtistId));
        }

        // After every filter, before paging: the same number on every page of one feed.
        int total = await imageQuery.CountAsync(ct);

        List<PortfolioImage> images = query.Sort == GetPortfolioFeedQuery.SortNearest && studioDistance is not null
            ? await NearestPageAsync(imageQuery, studioDistance, query, ct)
            : await imageQuery
                .OrderByDescending(p => p.CreatedAt)
                // Images uploaded together can share a timestamp; without a second key the database may order them
                // differently for each page, and an image would show twice or never.
                .ThenBy(p => p.Id)
                .Skip((query.Page - 1) * query.PageSize)
                .Take(query.PageSize)
                .ToListAsync(ct);

        // The total can be above zero here: a page past the end.
        if (images.Count == 0) return new PortfolioFeedPage([], total);

        List<Guid> imageIds = images.Select(p => p.Id).ToList();
        List<Guid> artistIds = images.Select(p => p.ArtistId).Distinct().ToList();

        // 3. Per-image review aggregates.
        Dictionary<Guid, (int Sum, int Count)> imageReviews = await db.Reviews
            .Where(r => r.PortfolioImageId.HasValue && imageIds.Contains(r.PortfolioImageId!.Value))
            .GroupBy(r => r.PortfolioImageId!.Value)
            .Select(g => new { Id = g.Key, Sum = g.Sum(r => r.Rating), Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => (x.Sum, x.Count), ct);

        // 4. Artist-level review aggregates.
        Dictionary<Guid, (int Sum, int Count)> artistReviews = await db.Reviews
            .Where(r => r.ArtistId.HasValue && artistIds.Contains(r.ArtistId!.Value))
            .GroupBy(r => r.ArtistId!.Value)
            .Select(g => new { Id = g.Key, Sum = g.Sum(r => r.Rating), Count = g.Count() })
            .ToDictionaryAsync(x => x.Id, x => (x.Sum, x.Count), ct);

        // 5. Redis view counts — batch MGET (falls back to 0 if Redis is unavailable).
        Dictionary<Guid, long> viewCounts;
        try
        {
            IDatabase redisDb = redis.GetDatabase();
            RedisKey[] redisKeys = artistIds.Select(id => (RedisKey)$"portfolio:views:{id}").ToArray();
            RedisValue[] redisValues = await redisDb.StringGetAsync(redisKeys);
            viewCounts = artistIds
                .Zip(redisValues, (id, v) => (id, count: v.HasValue ? (long)v : 0L))
                .ToDictionary(x => x.id, x => x.count);
        }
        catch
        {
            viewCounts = artistIds.ToDictionary(id => id, _ => 0L);
        }

        // 6. Studios for the artists on this page.
        List<Guid> studioIds = images.Select(p => p.Artist.StudioId).Distinct().ToList();
        Dictionary<Guid, Studio> studiosById = await db.Studios
            .IgnoreQueryFilters()
            .Where(s => studioIds.Contains(s.Id) && s.IsActive)
            .ToDictionaryAsync(s => s.Id, ct);

        // 7. Project, in the order the page was read (DISCOVER-FIXES D6: the old rating and view score re-sorted each
        // page on its own, so a feed called "newest" wasn't). The Where is a safety net and should drop nothing: an
        // inactive studio's images are already filtered out of the query above.
        List<PortfolioImageResponse> items = images
            .Where(img => studiosById.ContainsKey(img.Artist.StudioId))
            .Select(img =>
            {
                imageReviews.TryGetValue(img.Id, out (int Sum, int Count) ir);
                artistReviews.TryGetValue(img.ArtistId, out (int Sum, int Count) ar);
                viewCounts.TryGetValue(img.ArtistId, out long views);

                Artist a = img.Artist;
                Studio studio = studiosById[a.StudioId];

                double? distKm = (query.Lat.HasValue && query.Lng.HasValue)
                    ? Math.Round(Haversine(query.Lat.Value, query.Lng.Value, studio.Latitude, studio.Longitude), 1)
                    : null;

                return new PortfolioImageResponse(
                    ImageId: img.Id,
                    ImageUrl: img.ImageUrl,
                    Style: img.Style,
                    Category: img.Category,
                    ArtistName: $"{a.FirstName} {a.LastName}".Trim(),
                    ArtistSlug: a.Slug!,
                    StudioName: studio.Name,
                    StudioSlug: studio.Slug,
                    AverageRating: RatingDisplay.Average(ar.Sum, ar.Count),
                    ReviewCount: ar.Count,
                    ImageAverageRating: RatingDisplay.Average(ir.Sum, ir.Count),
                    ImageReviewCount: ir.Count,
                    DistanceKm: distKm,
                    ViewCount: views);
            })
            .ToList();

        return new PortfolioFeedPage(items, total);
    }

    /// <summary>
    /// One page ordered by studio distance, then latest upload. The distance isn't in the database, so the matching
    /// images' ids are read and ordered here. Scale limit: that is one small row per matching image on every page
    /// request. Past about 5,000 listed images, move the distance into SQL (or page by studio) instead.
    /// </summary>
    private async Task<List<PortfolioImage>> NearestPageAsync(
        IQueryable<PortfolioImage> imageQuery,
        Dictionary<Guid, double> studioDistance,
        GetPortfolioFeedQuery query,
        CancellationToken ct)
    {
        var candidates = await imageQuery
            .Select(p => new { p.Id, p.StudioId, p.CreatedAt })
            .ToListAsync(ct);

        List<Guid> pageIds = candidates
            .OrderBy(c => studioDistance[c.StudioId])
            .ThenByDescending(c => c.CreatedAt)
            .ThenBy(c => c.Id)
            .Skip((query.Page - 1) * query.PageSize)
            .Take(query.PageSize)
            .Select(c => c.Id)
            .ToList();
        if (pageIds.Count == 0) return [];

        // From imageQuery, so every filter above still holds for the rows that are sent.
        Dictionary<Guid, PortfolioImage> byId = await imageQuery
            .Where(p => pageIds.Contains(p.Id))
            .ToDictionaryAsync(p => p.Id, ct);

        return pageIds.Where(byId.ContainsKey).Select(id => byId[id]).ToList();
    }
}
