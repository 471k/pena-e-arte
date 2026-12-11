using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Revenue;

/// <summary>
/// The euro total of a figure that exists in euros and in lek (B9, 8 Dec 2026): the euro part as it is, plus the lek
/// part converted at ONE stored Bank of Albania rate (lek per euro, <see cref="IExchangeRateProvider"/>). Pure and
/// DB-free, like <see cref="MrrRules"/>.
/// <para>Display only. The total is worked out when the dashboard is read, at the newest stored rate, and is never
/// stored: the same subscriptions read a little differently on a day the rate moves. The response carries the rate
/// and its date so the page can say what the total was converted at. Nothing here feeds the revenue ledger, an
/// invoice or a charge.</para>
/// </summary>
public static class MrrEuroTotal
{
    /// <summary>A rate that can divide: stored, and above zero. Anything else means "no euro total", never a total
    /// worked out with 0 or with a made-up rate. A stale rate is still usable: the response says it is stale and
    /// names its date.</summary>
    public static bool IsUsable(ExchangeRateSnapshot? rate) => rate is { Rate: > 0m };

    /// <summary>Lek to euros at <paramref name="lekPerEuro"/>, rounded once to the cent, a half away from zero (the
    /// rule of <c>CurrencyCatalog.Round</c>). Convert a total itself; never add up converted parts.</summary>
    public static decimal LekToEuro(decimal lek, decimal lekPerEuro) =>
        Math.Round(lek / lekPerEuro, 2, MidpointRounding.AwayFromZero);

    /// <summary>The euro part plus the converted lek part.</summary>
    public static decimal Of(decimal euro, decimal lek, decimal lekPerEuro) => euro + LekToEuro(lek, lekPerEuro);

    /// <summary>RUN8 Phase 7 (Finance, 10 Dec 2026): euros to lek at <paramref name="lekPerEuro"/>, rounded once to two
    /// places, a half away from zero. Convert the euro total itself; never add up converted parts.</summary>
    public static decimal EuroToLek(decimal euro, decimal lekPerEuro) =>
        Math.Round(euro * lekPerEuro, 2, MidpointRounding.AwayFromZero);

    /// <summary>RUN8 Phase 7: the lek total, the dashboard's headline: the lek part as it is, plus the euro part
    /// converted at the same one rate (2,000 ALL + €22 at 89.40 = 3,966.80 ALL).</summary>
    public static decimal LekOf(decimal euro, decimal lek, decimal lekPerEuro) => lek + EuroToLek(euro, lekPerEuro);
}
