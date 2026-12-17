namespace Pena_e_Arte.Contracts.Requests;

/// <summary>
/// RUN17 (D1): the studio's business details for the tax invoice. <see cref="IdKind"/> is "Nipt" or
/// "PersonalNumber": exactly one buyer id is kept. With "PersonalNumber", an empty <see cref="PersonalNumber"/> keeps
/// the number already stored (the page never has it: it shows only the last three characters).
/// <para>ToString is overridden: a record prints every property, and the personal number must never reach a log line
/// or an exception message by way of a request being formatted.</para>
/// </summary>
public record UpdateBillingDetailsRequest(
    string BillingName,
    string AddressLine,
    string City,
    string CountryCode,
    string IdKind,
    string? Nipt,
    string? PersonalNumber)
{
    public const string KindNipt = "Nipt";
    public const string KindPersonalNumber = "PersonalNumber";

    public override string ToString() =>
        $"{nameof(UpdateBillingDetailsRequest)} {{ IdKind = {IdKind}, HasPersonalNumber = {!string.IsNullOrWhiteSpace(PersonalNumber)} }}";
}
