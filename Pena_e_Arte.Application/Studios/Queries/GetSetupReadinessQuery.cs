using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Application.Studios.Queries;

/// <summary>
/// GET /studios/me/setup-readiness (OwnerOnly): where each setup area stands (E05a, O02). Replaces the
/// checklist's old "a row exists" test, which called every new studio's hours done because registration
/// seeds them. The derivation is <see cref="SetupReadiness"/>; this only reads the facts, in one query.
/// </summary>
public record GetSetupReadinessQuery : IRequest<SetupReadinessResponse>;

public class GetSetupReadinessValidator : AbstractValidator<GetSetupReadinessQuery>
{
    // No input: the studio comes from the caller's tenant.
}

public class GetSetupReadinessHandler(IAppDbContext db, ICurrentTenant tenant)
    : IRequestHandler<GetSetupReadinessQuery, SetupReadinessResponse>
{
    private sealed record Facts(
        bool AnyArtist, bool AnyWorkingDay, bool HasContact, bool AnyActiveService, bool AnyDepositRule, bool AnyHours, DateTime? HoursReviewedAt, DateTime? PayModelReviewedAt,
        DateTime? BookingPageSharedAt, bool HasCover, bool HasDescription, bool HasLogo, int PortfolioPhotos);

    public async Task<SetupReadinessResponse> Handle(GetSetupReadinessQuery query, CancellationToken ct)
    {
        // One statement: each fact is an EXISTS (or COUNT) subquery on the studio row, tenant filters applied.
        Facts facts = await db.Studios
            .Where(s => s.Id == tenant.StudioId)
            .Select(s => new Facts(
                db.Artists.Any(a => a.IsActive),
                // The same rule as CanBeBookedAsync, with the tenant filters on: the caller is this studio's owner.
                db.ArtistSchedules.Any(w => w.IsAvailable && db.Artists.Any(a => a.Id == w.ArtistId && a.IsActive)),
                // SocialAccountLink has no tenant filter, so the studio is named. Its row is the studio's own link, not
                // an artist's.
                (s.PhoneNumber != null && s.PhoneNumber != "")
                    || db.SocialAccountLinks.Any(l => l.SubjectType == SocialLinkSubjectType.Studio && l.SubjectId == s.Id),
                db.Services.Any(sv => sv.IsActive),
                db.DepositRules.Any(),
                db.StudioHours.Any(),
                s.HoursReviewedAt,
                s.PayModelReviewedAt,
                s.BookingPageSharedAt,
                s.CoverImageUrl != null,
                s.Description != null && s.Description != "",
                s.LogoUrl != null,
                // Only photos the public page can show: their artist has a page (a slug) and isn't deleted.
                db.PortfolioImages.Count(p => db.Artists.Any(a => a.Id == p.ArtistId && a.Slug != null))))
            .FirstOrDefaultAsync(ct)
            ?? throw new NotFoundException(nameof(Domain.Entities.Studio), tenant.StudioId);

        (SetupAreaState artistsState, string? artistsDetail) = SetupReadiness.Artists(facts.AnyArtist, facts.AnyWorkingDay);

        return new SetupReadinessResponse(
        [
            new SetupAreaResponse("Artists", artistsState.ToString(), null, artistsDetail),
            // C04 (22 Nov 2026): with no ACTIVE service, a client booking online is asked for a session length
            // instead of a service. Nothing seeds services, so "one is active" is the owner's own act; an
            // inactive-only list counts as not set up, because the booking form offers none of it.
            new SetupAreaResponse("Services", SetupReadiness.OwnerCreated(facts.AnyActiveService).ToString(), null),
            // STUDIO-PAGE (22 Dec 2026): what makes the page worth sharing, so before the step that shares it.
            new SetupAreaResponse(
                "PortfolioPhotos",
                SetupReadiness.OwnerCreated(facts.PortfolioPhotos >= SetupReadiness.PortfolioPhotosWanted).ToString(),
                null),
            new SetupAreaResponse("CoverPhoto", SetupReadiness.OwnerCreated(facts.HasCover).ToString(), null),
            new SetupAreaResponse("Description", SetupReadiness.OwnerCreated(facts.HasDescription).ToString(), null),
            new SetupAreaResponse("Logo", SetupReadiness.OwnerCreated(facts.HasLogo).ToString(), null),
            // OWNER-DASHBOARD (21 Dec 2026): clients book through that page. An open tab on an older frontend skips an
            // area key it doesn't know (SetupChecklist's filter).
            new SetupAreaResponse(
                "BookingPage",
                SetupReadiness.BookingPage(facts.BookingPageSharedAt).ToString(),
                facts.BookingPageSharedAt),
            new SetupAreaResponse("DepositRules", SetupReadiness.OwnerCreated(facts.AnyDepositRule).ToString(), null),
            new SetupAreaResponse(
                "Hours",
                SetupReadiness.Hours(facts.AnyHours, facts.HoursReviewedAt).ToString(),
                facts.HoursReviewedAt),
            new SetupAreaResponse(
                "PayModel",
                SetupReadiness.PayModel(facts.PayModelReviewedAt).ToString(),
                facts.PayModelReviewedAt),
            // STUDIO-ARTIST-BOOK (23 Dec 2026): a way to ask a question, shown on the page as "Questions?".
            new SetupAreaResponse("Contact", SetupReadiness.OwnerCreated(facts.HasContact).ToString(), null),
        ]);
    }
}
