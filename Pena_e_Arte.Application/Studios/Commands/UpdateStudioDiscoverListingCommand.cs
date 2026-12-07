using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Studios.Commands;

/// <summary>
/// Owner-only: whether the studio and its artists are offered on Discover, the Studio Map and the sitemap
/// (<see cref="Domain.Entities.Studio.ListedOnDiscover"/>). Turning it off hides them there and marks the public
/// pages "noindex"; the pages, booking and every direct link keep working. Every plan may use it: it is the
/// owner's choice about being found, not a paid feature. Same shape as UpdateStudioCurrencyCommand (own studio
/// only, no-op when unchanged, audited). See architecture.md Decisions Log, "Listed on Discover (2026-12-07)".
/// </summary>
public record UpdateStudioDiscoverListingCommand(Guid StudioId, bool? ListedOnDiscover)
    : IRequest<StudioResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.StudioDiscoverListingChanged;
    public string AuditTargetType => AuditTargetTypes.Studio;
    public Guid AuditTargetId => StudioId;
}

public class UpdateStudioDiscoverListingHandler(IAppDbContext db, ICurrentTenant tenant)
    : IRequestHandler<UpdateStudioDiscoverListingCommand, StudioResponse>
{
    public async Task<StudioResponse> Handle(UpdateStudioDiscoverListingCommand command, CancellationToken ct)
    {
        if (command.StudioId != tenant.StudioId)
            throw new NotFoundException(nameof(Domain.Entities.Studio), command.StudioId);

        Domain.Entities.Studio studio = await db.Studios
            .Include(s => s.Subscription)
            .ThenInclude(sub => sub == null ? null : sub.Plan)
            .FirstOrDefaultAsync(s => s.Id == command.StudioId, ct)
            ?? throw new NotFoundException(nameof(Domain.Entities.Studio), command.StudioId);

        // The validator has already refused a missing value.
        bool listed = command.ListedOnDiscover!.Value;
        if (studio.ListedOnDiscover != listed)
        {
            studio.ListedOnDiscover = listed;
            await db.SaveChangesAsync(ct);
        }

        bool allowBrandingRemoval = studio.Subscription?.Plan?.AllowBrandingRemoval ?? false;
        bool allowApiAccess = studio.Subscription?.Plan?.AllowApiAccess ?? false;
        bool currencyLocked = await StudioCurrencyLock.IsLockedAsync(db, studio.Id, ct);

        return new StudioResponse(
            studio.Id, studio.Name, studio.Slug, studio.City,
            studio.Latitude, studio.Longitude,
            studio.ShowPlatformBranding,
            allowBrandingRemoval,
            allowApiAccess,
            studio.TrialExpiresAt, studio.CreatedAt, studio.IsActive,
            studio.SlugLockedAt, studio.PhoneNumber, studio.InstagramHandle, studio.Nipt,
            studio.IsSolo, studio.IsPublished, studio.Timezone,
            AddressLine1: studio.AddressLine1, AddressLine2: studio.AddressLine2, PostalCode: studio.PostalCode,
            CountryCode: studio.CountryCode, Currency: studio.Currency, CurrencyLocked: currencyLocked,
            ListedOnDiscover: studio.ListedOnDiscover);
    }
}

public class UpdateStudioDiscoverListingValidator : AbstractValidator<UpdateStudioDiscoverListingCommand>
{
    public UpdateStudioDiscoverListingValidator()
    {
        RuleFor(x => x.StudioId).NotEmpty();
        // Nullable on purpose: a body without the field must be refused, not read as "false" (unlisted).
        RuleFor(x => x.ListedOnDiscover)
            .NotNull()
            .WithMessage("Say whether the studio is listed on Discover (true or false).");
    }
}
