namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>Ruling B (W1): a studio pays its card subscription in its own currency, and only ALL and EUR are sold.</summary>
public static class PokCurrencies
{
    /// <summary>"ALL" or "EUR" for a qualifying studio currency (any case, trimmed); null otherwise.</summary>
    public static string? ForStudio(string? studioCurrency) =>
        (studioCurrency ?? string.Empty).Trim().ToUpperInvariant() switch
        {
            "ALL" => "ALL",
            "EUR" => "EUR",
            _ => null,
        };

    /// <summary>W1 S4c: an amount rounded DOWN to the currency's smallest unit: whole lek for ALL (lek has no subunit in
    /// use), cents otherwise. Refunds are rounded down, never up (H-new-2).</summary>
    public static decimal RoundDown(decimal amount, string currency)
    {
        decimal factor = string.Equals(currency, "ALL", StringComparison.OrdinalIgnoreCase) ? 1m : 100m;
        return Math.Floor(amount * factor) / factor;
    }
}
