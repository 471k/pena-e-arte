namespace Pena_e_Arte.Application.Platform.Revenue;

/// <summary>
/// A monthly revenue amount and the currency it is in (MRR2, 11 Dec 2026). What the revenue ledger's writer takes, so
/// an amount can't reach the ledger without its currency: a bare number used to mean euros, and a lek plan read 0.
/// </summary>
public readonly record struct MrrAmount(decimal Amount, MrrCurrency Currency)
{
    /// <summary>No revenue: what a subscription is worth before it starts and after it ends.</summary>
    public static MrrAmount None => Eur(0m);

    public static MrrAmount Eur(decimal amount) => new(amount, MrrCurrency.Eur);

    public static MrrAmount Lek(decimal amount) => new(amount, MrrCurrency.Lek);
}
