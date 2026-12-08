using System.Globalization;
using System.Text.Json;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>The charge part of a POK charge event (<c>data.charge</c>). <see cref="Id"/> is null on staging's
/// simulated charges (POK docs, Testing on staging).</summary>
public sealed record PokEventCharge(string? Id, string? Status, decimal? Amount, string? CurrencyCode, string? FailureReason);

/// <summary>
/// Reads the few fields W1 S3 needs from a stored POK subscription event body (<see cref="Domain.Entities.PokSubscriptionEvent.RawBody"/>).
/// Webhook rows hold POK's envelope (<c>{ id, type, createdAt, data: { subscription, charge, ... } }</c>); rows the
/// catch-up job inserted hold the same envelope around the event list's <c>payload</c>. A bare payload (no
/// <c>data</c>) is read as the data object itself, so either shape works. Never throws: a body that can't be read
/// yields empty values, and the caller decides from POK's GET (ruling R1), not from the body.
/// <para>The body carries no customer fields (POK docs 25 Nov 2026), and nothing read here is logged except ids by prefix.</para>
/// </summary>
public sealed class PokEventBody
{
    public PokEventCharge? Charge { get; private init; }
    public DateTime? CurrentPeriodStart { get; private init; }

    /// <summary><c>data.initiatedBy</c> on cancellation_scheduled and terminated: "merchant" or "customer".</summary>
    public string? InitiatedBy { get; private init; }

    /// <summary><c>data.nextRetryAt</c> on subscription.dunning.retry_scheduled (W1 S4, S4-8): when POK tries the card
    /// again, UTC.</summary>
    public DateTime? NextRetryAt { get; private init; }

    public static PokEventBody Parse(string? rawBody)
    {
        if (string.IsNullOrWhiteSpace(rawBody))
            return new PokEventBody();

        try
        {
            using JsonDocument doc = JsonDocument.Parse(rawBody);
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new PokEventBody();

            JsonElement data = root.TryGetProperty("data", out JsonElement d) && d.ValueKind == JsonValueKind.Object ? d : root;
            JsonElement subscription = data.TryGetProperty("subscription", out JsonElement s) && s.ValueKind == JsonValueKind.Object
                ? s : default;
            JsonElement charge = data.TryGetProperty("charge", out JsonElement c) && c.ValueKind == JsonValueKind.Object
                ? c : default;

            return new PokEventBody
            {
                Charge = charge.ValueKind == JsonValueKind.Object
                    ? new PokEventCharge(
                        String(charge, "id"), String(charge, "status"), Number(charge, "amount"),
                        String(charge, "currencyCode"), String(charge, "failureReason"))
                    : null,
                CurrentPeriodStart = subscription.ValueKind == JsonValueKind.Object ? Date(subscription, "currentPeriodStart") : null,
                InitiatedBy = String(data, "initiatedBy"),
                NextRetryAt = Date(data, "nextRetryAt"),
            };
        }
        catch (JsonException)
        {
            return new PokEventBody();
        }
    }

    private static string? String(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;

    private static decimal? Number(JsonElement e, string name) =>
        e.TryGetProperty(name, out JsonElement v) && v.ValueKind == JsonValueKind.Number && v.TryGetDecimal(out decimal n) ? n : null;

    private static DateTime? Date(JsonElement e, string name) =>
        String(e, name) is { } text
        && DateTime.TryParse(text, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out DateTime value)
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : null;
}
