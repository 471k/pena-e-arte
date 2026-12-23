using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Social;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Public.Queries;

// IHoldsOneConnection: five read-only queries, no external call,
// so they share one open connection. See docs/claude/architecture.md, "One database connection per marked handler".
public record GetPublicArtistQuery(string Slug, Guid? CurrentUserId)
    : IRequest<PublicArtistResponse?>, IHoldsOneConnection;

public class GetPublicArtistHandler(IAppDbContext db)
    : IRequestHandler<GetPublicArtistQuery, PublicArtistResponse?>
{
    public async Task<PublicArtistResponse?> Handle(
        GetPublicArtistQuery query, CancellationToken ct)
    {
        // Approved: public portfolio query — see architecture.md AllowAnonymous Exceptions.
        Artist? artist = await db.Artists
            .IgnoreQueryFilters()
            .Include(a => a.Portfolio)
            .FirstOrDefaultAsync(a => a.Slug == query.Slug && a.DeletedAt == null, ct);

        if (artist is null) return null;

        // Approved: public portfolio query.
        Studio? studio = await db.Studios
            .IgnoreQueryFilters()
            .FirstOrDefaultAsync(s => s.Id == artist.StudioId && s.IsActive, ct);

        if (studio is null) return null;

        // Artist-level review aggregate.
        // Approved: public portfolio query.
        var reviewStats = await db.Reviews
            .Where(r => r.ArtistId == artist.Id)
            .GroupBy(_ => 1)
            .Select(g => new { Sum = g.Sum(r => r.Rating), Count = g.Count() })
            .FirstOrDefaultAsync(ct);

        bool isOwnProfile = query.CurrentUserId.HasValue
                         && artist.UserId == query.CurrentUserId;

        // Approved: public portfolio query — same class as the other reads in this handler.
        List<SocialAccountLink> artistSocialLinks = await db.SocialAccountLinks
            .Where(s => s.SubjectType == SocialLinkSubjectType.Artist && s.SubjectId == artist.Id)
            .OrderBy(s => s.Platform)
            .ToListAsync(ct);

        IReadOnlyList<PublicSocialLinkResponse> socialLinks = artistSocialLinks
            .Select(s => new PublicSocialLinkResponse(
                s.Platform.ToString(), s.Handle, s.IsVerified, SocialProfileUrlBuilder.Build(s.Platform, s.Handle)))
            .ToList();

        // Approved: public portfolio query — see CanBeBookedAsync.
        bool canBeBooked = await db.CanBeBookedAsync(artist.StudioId, artist.Id, ct);

        return new PublicArtistResponse(
            artist.Id,
            $"{artist.FirstName} {artist.LastName}",
            artist.Slug!,
            artist.Bio,
            artist.ProfileImageUrl,
            artist.Portfolio
                .OrderByDescending(p => p.CreatedAt)
                .Select(p => new ArtistPortfolioImageResponse(p.Id, p.ImageUrl, p.Style, p.Category))
                .ToList(),
            artist.Specializations,
            artist.HourlyRate,
            RatingDisplay.Average(reviewStats?.Sum ?? 0, reviewStats?.Count ?? 0),
            reviewStats?.Count ?? 0,
            studio.Name,
            studio.Slug,
            ShowBookingCta: canBeBooked,
            isOwnProfile,
            socialLinks,
            studio.Currency,
            studio.CountryCode,
            ListedOnDiscover: studio.ListedOnDiscover,
            StudioCity: studio.City,
            StudioTimezone: studio.Timezone);
    }
}
