using System.Text.RegularExpressions;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Studios.Commands;

public record UpdateMyStudioCommand(UpdateStudioRequest Request) : IRequest<StudioResponse>;

public class UpdateMyStudioHandler(IAppDbContext db, ICurrentTenant tenant, ILogger<UpdateMyStudioHandler> logger)
    : IRequestHandler<UpdateMyStudioCommand, StudioResponse>
{
    public async Task<StudioResponse> Handle(UpdateMyStudioCommand command, CancellationToken ct)
    {
        Domain.Entities.Studio studio = await db.Studios
            .FirstOrDefaultAsync(s => s.Id == tenant.StudioId, ct)
            ?? throw new NotFoundException(nameof(Domain.Entities.Studio), tenant.StudioId);

        studio.Name = command.Request.Name;
        studio.City = command.Request.City;
        studio.Latitude = command.Request.Latitude;
        studio.Longitude = command.Request.Longitude;
        studio.PhoneNumber = string.IsNullOrWhiteSpace(command.Request.PhoneNumber)
                                  ? null : command.Request.PhoneNumber.Trim();

        if (!string.IsNullOrWhiteSpace(command.Request.Timezone))
            studio.Timezone = command.Request.Timezone.Trim();

        studio.AddressLine1 = string.IsNullOrWhiteSpace(command.Request.AddressLine1)
                                   ? null : command.Request.AddressLine1.Trim();
        studio.AddressLine2 = string.IsNullOrWhiteSpace(command.Request.AddressLine2)
                                   ? null : command.Request.AddressLine2.Trim();
        studio.PostalCode = string.IsNullOrWhiteSpace(command.Request.PostalCode)
                                   ? null : command.Request.PostalCode.Trim();

        // Country drives only the DEFAULT currency shown at registration — changing it here
        // never touches studio.Currency.
        if (!string.IsNullOrWhiteSpace(command.Request.CountryCode))
            studio.CountryCode = command.Request.CountryCode.Trim().ToUpperInvariant();

        // InstagramHandle is deliberately NOT written here anymore. The frontend form no
        // longer collects it (Instagram is now managed via SocialLinksCard →
        // UpdateSocialHandleCommand, writing to SocialAccountLink), so
        // UpdateStudioRequest.InstagramHandle is always null/omitted on every real call —
        // writing it unconditionally would silently null out the legacy column (kept only
        // for its one-time SocialAccountLink backfill history) on every unrelated save.

        if (!string.IsNullOrWhiteSpace(command.Request.Nipt))
        {
            string normalizedNipt = command.Request.Nipt.Trim().ToUpperInvariant();

            // Fetch candidates first, then compare owner email in memory — mirrors the
            // RegisterUserCommand owner-email cross-check pattern (OrdinalIgnoreCase does
            // not reliably translate to SQL for every provider).
            Domain.Entities.Studio? conflictingStudio = await db.Studios.IgnoreQueryFilters()
                .Where(s => s.Id != studio.Id && s.Nipt == normalizedNipt && s.IsActive)
                .FirstOrDefaultAsync(ct);
            if (conflictingStudio is not null &&
                !string.Equals(conflictingStudio.OwnerEmail, studio.OwnerEmail, StringComparison.OrdinalIgnoreCase))
            {
                throw new DuplicateNiptException();
            }

            studio.Nipt = normalizedNipt;
        }

        // (0, 0) as "location not yet set" is a deliberate, cheap sentinel — real-world
        // coordinates landing exactly on Null Island are not a realistic false-positive
        // for this product's userbase. One-way transition: this handler never un-publishes.
        if (studio.IsSolo && !studio.IsPublished &&
            !string.IsNullOrWhiteSpace(studio.City) &&
            (studio.Latitude != 0 || studio.Longitude != 0))
        {
            studio.IsPublished = true;
            logger.LogInformation("Solo studio {@StudioId} auto-published on real location", studio.Id);
        }

        await db.SaveChangesAsync(ct);

        bool currencyLocked = await StudioCurrencyLock.IsLockedAsync(db, studio.Id, ct);

        return new StudioResponse(
            studio.Id, studio.Name, studio.Slug, studio.City,
            studio.Latitude, studio.Longitude,
            studio.ShowPlatformBranding,
            AllowBrandingRemoval: false,
            AllowApiAccess: false,
            studio.TrialExpiresAt, studio.CreatedAt, studio.IsActive,
            studio.SlugLockedAt, studio.PhoneNumber, studio.InstagramHandle, studio.Nipt,
            studio.IsSolo, studio.IsPublished, studio.Timezone,
            AddressLine1: studio.AddressLine1, AddressLine2: studio.AddressLine2, PostalCode: studio.PostalCode,
            CountryCode: studio.CountryCode, Currency: studio.Currency, CurrencyLocked: currencyLocked,
            ListedOnDiscover: studio.ListedOnDiscover);
    }
}

public class UpdateMyStudioValidator : AbstractValidator<UpdateMyStudioCommand>
{
    private static readonly Regex NiptFormat = new(@"^[A-Z]\d{8}[A-Z]$", RegexOptions.Compiled);

    public UpdateMyStudioValidator()
    {
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.City).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.Latitude).InclusiveBetween(-90, 90);
        RuleFor(x => x.Request.Longitude).InclusiveBetween(-180, 180);
        RuleFor(x => x.Request.PhoneNumber)
            .Matches(PhoneValidationRules.E164Format)
            .WithMessage(PhoneValidationRules.E164ErrorMessage)
            .When(x => !string.IsNullOrWhiteSpace(x.Request.PhoneNumber));
        RuleFor(x => x.Request.Nipt)
            .Length(10)
            .Must(n => NiptFormat.IsMatch(n!.Trim().ToUpperInvariant()))
            .WithMessage("NIPT must be 10 characters: a letter, 8 digits, then a letter (e.g. L01234567A).")
            .When(x => !string.IsNullOrWhiteSpace(x.Request.Nipt));
        RuleFor(x => x.Request.Timezone)
            .Must(tz => tz is null || TimeZoneInfo.TryFindSystemTimeZoneById(tz, out _))
            .WithMessage("Timezone must be a valid IANA timezone identifier (e.g. 'Europe/Tirane').");
        RuleFor(x => x.Request.AddressLine1).MaximumLength(300);
        RuleFor(x => x.Request.AddressLine2).MaximumLength(150);
        RuleFor(x => x.Request.PostalCode).MaximumLength(20);
        RuleFor(x => x.Request.CountryCode)
            .Length(2)
            .Must(c => CountryCurrency.IsKnownCountry(c!.ToUpperInvariant()))
            .WithMessage("Country must be a known ISO 3166-1 alpha-2 code.")
            .When(x => !string.IsNullOrWhiteSpace(x.Request.CountryCode));
    }
}
