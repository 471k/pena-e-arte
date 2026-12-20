using System.Text.RegularExpressions;
using FluentValidation;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Studios.Validators;

public class RegisterStudioValidator : AbstractValidator<RegisterStudioCommand>
{
    private static readonly Regex NiptFormat = new(@"^[A-Z]\d{8}[A-Z]$", RegexOptions.Compiled);

    public RegisterStudioValidator()
    {
        RuleFor(x => x.Request.Name).NotEmpty().MaximumLength(200);
        RuleFor(x => x.Request.Slug)
            .NotEmpty().MaximumLength(100)
            .Matches("^[a-z0-9-]+$")
            .WithMessage("Slug may only contain lowercase letters, numbers, and hyphens.");
        RuleFor(x => x.Request.City).NotEmpty().MaximumLength(100);
        RuleFor(x => x.Request.OwnerEmail).NotEmpty().MaximumLength(256).EmailAddress();
        RuleFor(x => x.Request.Nipt)
            .Length(10)
            .Must(n => NiptFormat.IsMatch(n!.Trim().ToUpperInvariant()))
            .WithMessage("NIPT must be 10 characters: a letter, 8 digits, then a letter (e.g. L01234567A).")
            .When(x => !string.IsNullOrWhiteSpace(x.Request.Nipt));
        RuleFor(x => x.Request.AddressLine1).NotEmpty().MaximumLength(300);
        RuleFor(x => x.Request.AddressLine2).MaximumLength(150);
        RuleFor(x => x.Request.PostalCode).MaximumLength(20);
        RuleFor(x => x.Request.Latitude).InclusiveBetween(-90, 90);
        RuleFor(x => x.Request.Longitude).InclusiveBetween(-180, 180);

        RuleFor(x => x.Request.CountryCode)
            .NotEmpty().Length(2)
            .Must(CountryCurrency.IsKnownCountry)
            .WithMessage("Country must be a known ISO 3166-1 alpha-2 code.");
        // No currency sent -> RegisterStudioHandler uses StudioCurrencies.DefaultFor, which is never null.
        RuleFor(x => x.Request.Currency)
            .Must(StudioCurrencies.IsOffered)
            .WithMessage("Currency must be ALL (Albanian lek) or EUR (euro).")
            .When(x => x.Request.Currency is not null);
        RuleFor(x => x.Request.Timezone)
            .Must(tz => TimeZoneInfo.TryFindSystemTimeZoneById(tz!.Trim(), out _))
            .WithMessage("Timezone must be a valid IANA time zone id.")
            .When(x => !string.IsNullOrWhiteSpace(x.Request.Timezone));
    }
}
