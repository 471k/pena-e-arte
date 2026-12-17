namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// RUN17 (D1, D2): a studio's business details for the tax invoice, as the owner (and the admin's activation form)
/// sees them. Never carries the full personal number: only its last three characters. <see cref="IdKind"/> is "Nipt",
/// "PersonalNumber" or "None" (nothing saved yet). <see cref="Prefill"/> is set only while nothing is saved: the
/// studio's own name, address and NIPT, to start the form from.
/// </summary>
public record BillingDetailsResponse(
    bool IsComplete,
    string? BillingName,
    string? AddressLine,
    string? City,
    string? CountryCode,
    string IdKind,
    string? Nipt,
    string? PersonalNumberLast3,
    DateTime? UpdatedAt,
    BillingDetailsPrefill? Prefill);

public record BillingDetailsPrefill(
    string? BillingName,
    string? AddressLine,
    string? City,
    string? CountryCode,
    string? Nipt);
