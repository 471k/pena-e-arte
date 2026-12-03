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
}
