using System.Text.RegularExpressions;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.BillingDetails;

/// <summary>
/// RUN17 (D1, D2): the rules for a studio's business details for the tax invoice, shared by the owner's own form and the
/// admin's manual activation, so both accept and store exactly the same thing.
/// </summary>
public static partial class BillingDetailsRules
{
    public const string KindNone = "None";

    /// <summary>The NIPT shape registration accepts (RegisterStudioRequestValidator): a letter, 8 digits, a letter.</summary>
    [GeneratedRegex(@"^[A-Z]\d{8}[A-Z]$")]
    private static partial Regex NiptShape();

    /// <summary>The common Albanian personal-number shape (10 characters: a letter, 8 digits, a letter). Only a hint shown
    /// on the page: no authoritative published rule was found, so a number of another shape is accepted (RUN17 §3).</summary>
    [GeneratedRegex(@"^[A-Z]\d{8}[A-Z]$")]
    private static partial Regex CommonPersonalNumberShape();

    /// <summary>What is refused outright: anything but letters and digits, or an implausible length.</summary>
    [GeneratedRegex(@"^[A-Z0-9]{5,20}$")]
    private static partial Regex PlausiblePersonalNumber();

    [GeneratedRegex(@"^[A-Z]{2}$")]
    private static partial Regex CountryShape();

    /// <summary>Upper-case, no spaces: how a NIPT or a personal number is compared and stored.</summary>
    public static string NormalizeId(string? value) =>
        string.Concat((value ?? string.Empty).Where(c => !char.IsWhiteSpace(c))).ToUpperInvariant();

    public static bool IsNipt(string? value) => NiptShape().IsMatch(NormalizeId(value));

    public static bool IsPlausiblePersonalNumber(string? value) => PlausiblePersonalNumber().IsMatch(NormalizeId(value));

    public static bool HasCommonPersonalNumberShape(string? value) => CommonPersonalNumberShape().IsMatch(NormalizeId(value));

    public static bool IsCountry(string? value) => CountryShape().IsMatch((value ?? string.Empty).Trim().ToUpperInvariant());

    public static string Last3(string normalizedPersonalNumber) =>
        normalizedPersonalNumber.Length <= 3 ? normalizedPersonalNumber : normalizedPersonalNumber[^3..];

    /// <summary>
    /// Writes <paramref name="request"/> onto <paramref name="details"/> (validated already). A NIPT clears any stored
    /// personal number; a personal number clears the NIPT. An empty personal number keeps the stored one, and is refused
    /// when there is none.
    /// </summary>
    public static void Apply(StudioBillingDetails details, UpdateBillingDetailsRequest request, IPersonalNumberProtector protector, DateTime now)
    {
        details.BillingName = request.BillingName.Trim();
        details.AddressLine = request.AddressLine.Trim();
        details.City = request.City.Trim();
        details.CountryCode = request.CountryCode.Trim().ToUpperInvariant();

        if (string.Equals(request.IdKind, UpdateBillingDetailsRequest.KindNipt, StringComparison.OrdinalIgnoreCase))
        {
            details.Nipt = NormalizeId(request.Nipt);
            details.EncryptedPersonalNumber = null;
            details.PersonalNumberLast3 = null;
        }
        else
        {
            string personalNumber = NormalizeId(request.PersonalNumber);
            if (personalNumber.Length > 0)
            {
                details.EncryptedPersonalNumber = protector.Protect(personalNumber);
                details.PersonalNumberLast3 = Last3(personalNumber);
            }
            else if (details.EncryptedPersonalNumber is null)
            {
                throw new BusinessRuleViolationException("Enter the personal number.");
            }

            details.Nipt = null;
        }

        details.UpdatedAt = now;
    }

    public static BillingDetailsResponse Map(StudioBillingDetails? details, Studio? studio) =>
        details is null
            ? new BillingDetailsResponse(
                IsComplete: false, BillingName: null, AddressLine: null, City: null, CountryCode: null,
                IdKind: KindNone, Nipt: null, PersonalNumberLast3: null, UpdatedAt: null,
                Prefill: studio is null ? null : new BillingDetailsPrefill(
                    BillingName: NullIfBlank(studio.Name),
                    AddressLine: NullIfBlank(studio.AddressLine1),
                    City: NullIfBlank(studio.City),
                    CountryCode: NullIfBlank(studio.CountryCode),
                    Nipt: IsNipt(studio.Nipt) ? NormalizeId(studio.Nipt) : null))
            : new BillingDetailsResponse(
                IsComplete: details.IsComplete,
                BillingName: details.BillingName,
                AddressLine: details.AddressLine,
                City: details.City,
                CountryCode: details.CountryCode,
                IdKind: details.Nipt is not null
                    ? UpdateBillingDetailsRequest.KindNipt
                    : details.EncryptedPersonalNumber is not null ? UpdateBillingDetailsRequest.KindPersonalNumber : KindNone,
                Nipt: details.Nipt,
                PersonalNumberLast3: details.PersonalNumberLast3,
                UpdatedAt: details.UpdatedAt,
                Prefill: null);

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}

/// <summary>The request's own rules, used by the owner's command and by manual activation (SetValidator).</summary>
public class UpdateBillingDetailsRequestValidator : AbstractValidator<UpdateBillingDetailsRequest>
{
    public UpdateBillingDetailsRequestValidator()
    {
        RuleFor(r => r.BillingName).NotEmpty().MaximumLength(StudioBillingDetails.NameMaxLength)
            .WithMessage("Enter the name for the invoice.");
        RuleFor(r => r.AddressLine).NotEmpty().MaximumLength(StudioBillingDetails.AddressMaxLength)
            .WithMessage("Enter the address for the invoice.");
        RuleFor(r => r.City).NotEmpty().MaximumLength(StudioBillingDetails.CityMaxLength)
            .WithMessage("Enter the city.");
        RuleFor(r => r.CountryCode).Must(BillingDetailsRules.IsCountry)
            .WithMessage("Choose the country.");
        RuleFor(r => r.IdKind)
            .Must(k => string.Equals(k, UpdateBillingDetailsRequest.KindNipt, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(k, UpdateBillingDetailsRequest.KindPersonalNumber, StringComparison.OrdinalIgnoreCase))
            .WithMessage("Choose NIPT or personal number.");

        // The messages never repeat the value: a validation answer can end up in a log or a screenshot.
        When(r => string.Equals(r.IdKind, UpdateBillingDetailsRequest.KindNipt, StringComparison.OrdinalIgnoreCase), () =>
            RuleFor(r => r.Nipt).Must(BillingDetailsRules.IsNipt)
                .WithMessage("The NIPT must be a letter, 8 digits and a letter."));
        When(r => string.Equals(r.IdKind, UpdateBillingDetailsRequest.KindPersonalNumber, StringComparison.OrdinalIgnoreCase)
                  && !string.IsNullOrWhiteSpace(r.PersonalNumber), () =>
            RuleFor(r => r.PersonalNumber).Must(BillingDetailsRules.IsPlausiblePersonalNumber)
                .WithMessage("The personal number can only contain letters and digits (5 to 20)."));
    }
}

/// <summary>The gate every paid charge passes (D1): POK checkout, POK plan change, manual activation.</summary>
public static class BillingDetailsGate
{
    /// <summary>Owner paths: read under the tenant filter (the caller's own studio).</summary>
    public static async Task EnsureCompleteAsync(IAppDbContext db, Guid studioId, CancellationToken ct)
    {
        StudioBillingDetails? details = await db.StudioBillingDetails.AsNoTracking()
            .FirstOrDefaultAsync(d => d.StudioId == studioId, ct);
        if (details is not { IsComplete: true })
            throw new BillingDetailsRequiredException();
    }
}
