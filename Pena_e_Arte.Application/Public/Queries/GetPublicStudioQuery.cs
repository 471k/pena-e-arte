using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Social;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Public.Queries;

// IHoldsOneConnection: eight read-only queries (seven until the owner has reviewed the hours), no external call (no payment, email, SMS, storage or HTTP call), so
// they share one open connection. See docs/claude/architecture.md, "One database connection per marked handler".
public record GetPublicStudioQuery(string Slug) : IRequest<PublicStudioResponse?>, IHoldsOneConnection;

public class GetPublicStudioHandler(IAppDbContext db, TimeProvider time)
    : IRequestHandler<GetPublicStudioQuery, PublicStudioResponse?>
{
    public async Task<PublicStudioResponse?> Handle(
        GetPublicStudioQuery query, CancellationToken ct)
    {
        // Approved: public portfolio query — see architecture.md AllowAnonymous Exceptions.
        // Shared with the guest-checkout-booking handlers via PublicStudioLookupExtensions.
        Studio? studio = await db.GetPublishedStudioBySlugAsync(query.Slug, ct);

        if (studio is null) return null;

        // Approved: public portfolio query.
        // DistinctBy guards against data-layer duplicates (e.g., two records with the same Id).
        List<Artist> artists = await db.Artists
            .IgnoreQueryFilters()
            .Include(a => a.Portfolio)
            .Where(a => a.StudioId == studio.Id && a.DeletedAt == null && a.Slug != null)
            .ToListAsync(ct);

        artists = artists.DistinctBy(a => a.Id).ToList();

        List<Guid> artistIds = artists.Select(a => a.Id).ToList();

        // Per-artist review aggregates.
        // Approved: public portfolio query.
        Dictionary<Guid, (int Sum, int Count)> artistReviewStats = await db.Reviews
            .Where(r => r.ArtistId != null && artistIds.Contains(r.ArtistId.Value))
            .GroupBy(r => r.ArtistId!.Value)
            .Select(g => new { ArtistId = g.Key, Sum = g.Sum(r => r.Rating), Count = g.Count() })
            .ToDictionaryAsync(x => x.ArtistId, x => (x.Sum, x.Count), ct);

        // Studio-level review aggregate.
        // Approved: public portfolio query.
        var studioReviewStats = await db.Reviews
            .Where(r => r.StudioId == studio.Id)
            .GroupBy(_ => 1)
            .Select(g => new { Sum = g.Sum(r => r.Rating), Count = g.Count() })
            .FirstOrDefaultAsync(ct);

        // Each artist's photos for this page, newest first. Fresh/Healed tattoo photos before Design images: a
        // design/flash sketch only fills up to 3 when an artist has fewer than 3 photos.
        Dictionary<Guid, List<string>> imagesByArtist = artists.ToDictionary(a => a.Id, a => PageImages(a.Portfolio));

        // Gallery: max 9 total, round-robin so no single artist dominates; one artist alone can fill all 9.
        List<string> galleryImages = [];
        for (int i = 0; i < MaxGalleryImages && galleryImages.Count < MaxGalleryImages; i++)
        {
            foreach (Artist artist in artists)
            {
                List<string> images = imagesByArtist[artist.Id];
                if (i < images.Count && galleryImages.Count < MaxGalleryImages)
                    galleryImages.Add(images[i]);
            }
        }

        // Approved: public portfolio query — same class as the other reads in this handler.
        List<SocialAccountLink> studioSocialLinks = await db.SocialAccountLinks
            .Where(s => s.SubjectType == SocialLinkSubjectType.Studio && s.SubjectId == studio.Id)
            .OrderBy(s => s.Platform)
            .ToListAsync(ct);

        IReadOnlyList<PublicSocialLinkResponse> socialLinks = studioSocialLinks
            .Select(s => new PublicSocialLinkResponse(
                s.Platform.ToString(), s.Handle, s.IsVerified, SocialProfileUrlBuilder.Build(s.Platform, s.Handle)))
            .ToList();

        // Registration fills the hours in, so until the owner has kept or saved them they are a guess: they stay off the
        // page and out of the structured data (SeoShellHtmlWriter), while booking goes on using them (Phi, 23 Dec 2026).
        // Approved: public portfolio query — same class as the other reads in this handler.
        IReadOnlyList<PublicStudioHoursResponse> hours = studio.HoursReviewedAt is null
            ? []
            : await db.StudioHours
                .IgnoreQueryFilters()
                .Where(h => h.StudioId == studio.Id && h.DeletedAt == null)
                .OrderBy(h => h.DayOfWeek)
                .Select(h => new PublicStudioHoursResponse(h.DayOfWeek, h.StartTime, h.EndTime, h.IsOpen))
                .ToListAsync(ct);

        // Approved: public portfolio query — same class as the other reads in this handler. Dates are whole days on the
        // studio's own calendar, both ends included; from yesterday, because "today" there can still be yesterday in
        // UTC. The page decides what "today" is. The reason never leaves the server: it isn't even read.
        DateTime todayUtc = time.GetUtcNow().UtcDateTime.Date;
        DateTime closuresFrom = todayUtc.AddDays(-1);
        DateTime closuresUntil = todayUtc.AddDays(60);
        var closures = await db.StudioClosures
            .IgnoreQueryFilters()
            .Where(c => c.StudioId == studio.Id && c.DeletedAt == null
                && c.EndDate >= closuresFrom && c.StartDate <= closuresUntil)
            .OrderBy(c => c.StartDate)
            .Take(5)
            .Select(c => new { c.StartDate, c.EndDate })
            .ToListAsync(ct);

        // Approved: public portfolio query — see CanBeBookedAsync.
        bool canBeBooked = await db.CanBeBookedAsync(studio.Id, null, ct);

        IReadOnlyList<PublicArtistSummary> artistSummaries = artists
            .Select(a =>
            {
                (int sum, int count) = artistReviewStats.GetValueOrDefault(a.Id, (0, 0));
                return new PublicArtistSummary(
                    a.Id,
                    $"{a.FirstName} {a.LastName}",
                    a.Slug!,
                    a.Bio,
                    a.ProfileImageUrl,
                    a.Specializations,
                    RatingDisplay.Average(sum, count),
                    count,
                    imagesByArtist[a.Id].Take(MaxPreviewImages).ToList());
            })
            .ToList();

        return new PublicStudioResponse(
            studio.Id,
            studio.Name,
            studio.Slug,
            studio.City,
            studio.Latitude,
            studio.Longitude,
            studio.Description,
            studio.CoverImageUrl,
            studio.PhoneNumber,
            RatingDisplay.Average(studioReviewStats?.Sum ?? 0, studioReviewStats?.Count ?? 0),
            studioReviewStats?.Count ?? 0,
            galleryImages,
            artistSummaries,
            ShowBookingCta: canBeBooked,
            socialLinks,
            hours,
            studio.Timezone,
            studio.ShowPlatformBranding,
            AddressLine1: studio.AddressLine1, AddressLine2: studio.AddressLine2, PostalCode: studio.PostalCode,
            Currency: studio.Currency,
            CountryCode: studio.CountryCode,
            ListedOnDiscover: studio.ListedOnDiscover,
            LogoUrl: studio.LogoUrl,
            UpcomingClosures: closures
                .Select(c => new PublicStudioClosureResponse(DateOnly.FromDateTime(c.StartDate), DateOnly.FromDateTime(c.EndDate)))
                .ToList());
    }

    private const int MaxGalleryImages = 9;
    private const int MaxPreviewImages = 4;
    private const int FillWithDesignsUpTo = 3;

    private static List<string> PageImages(IEnumerable<PortfolioImage> portfolio)
    {
        List<PortfolioImage> newestFirst = portfolio.OrderByDescending(p => p.CreatedAt).ToList();
        List<string> images = newestFirst.Where(p => p.Category != PortfolioImageCategory.Design)
            .Take(MaxGalleryImages).Select(p => p.ImageUrl).ToList();
        if (images.Count < FillWithDesignsUpTo)
        {
            images.AddRange(newestFirst.Where(p => p.Category == PortfolioImageCategory.Design)
                .Take(FillWithDesignsUpTo - images.Count).Select(p => p.ImageUrl));
        }
        return images;
    }
}
