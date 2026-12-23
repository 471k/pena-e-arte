using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Platform.Revenue;

/// <summary>
/// Ledger-based MRR — pure and DB-free, mirroring MrrRules. Where MrrRules reconstructs a past
/// month from current subscription state, these read what was actually recorded. For a fully
/// up-to-date ledger, MrrAt(events, now) equals MrrRules.MrrAt(inputs, now, now), in each currency.
/// <para>MRR2 (11 Dec 2026): a row has a currency, and each figure counts one currency, euro unless the caller asks for
/// lek, as in MrrRules. <see cref="MovementsInEuro"/> is the exception: it converts, for the retention rates.</para>
/// </summary>
public static class RevenueLedgerRules
{
    // Types that represent an actively-billing state. Resumed is deliberately included — it
    // hands back the contracted MrrAfter that the preceding Paused row left excluded.
    private static readonly HashSet<RevenueEventType> BillingTypes =
    [
        RevenueEventType.New, RevenueEventType.Expansion, RevenueEventType.Contraction,
        RevenueEventType.Reactivation, RevenueEventType.Recovered, RevenueEventType.Resumed,
        RevenueEventType.CurrencyChange,
    ];

    /// <summary>The latest event at-or-before t, per subscription, counts toward MRR only when
    /// its Type represents an actively-billing state. Ties on OccurredAt are broken by
    /// CreatedAt (insertion order) — never by Id, which is a random Guid. The latest event is found first and its
    /// currency looked at second: a subscription that moved from euros to lek no longer counts in euros.</summary>
    public static decimal MrrAt(
        IEnumerable<SubscriptionRevenueEvent> events, DateTime t, MrrCurrency currency = MrrCurrency.Eur) =>
        events
            .Where(e => e.OccurredAt <= t)
            .GroupBy(e => e.SubscriptionId)
            .Select(g => g.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.CreatedAt).First())
            .Where(latest => BillingTypes.Contains(latest.Type) && latest.Currency == MrrRules.CodeOf(currency))
            .Sum(latest => latest.MrrAfter);

    /// <summary>When the ledger first says anything about a currency: the start of its recorded history. Null when it
    /// never has.</summary>
    public static DateTime? FirstEventAt(IEnumerable<SubscriptionRevenueEvent> events, MrrCurrency currency)
    {
        string code = MrrRules.CodeOf(currency);
        return events
            .Where(e => e.Currency == code || e.PreviousCurrency == code)
            .Min(e => (DateTime?)e.OccurredAt);
    }

    // Two webhook/request handlers can act on the same real-world transition at the same instant
    // (observed with real Stripe test-mode webhooks: invoice.paid and customer.subscription.updated
    // for one recovered payment arrived in the same second, both read the row as PastDue before
    // either committed, and both wrote a Recovered). The ledger is append-only, so the duplicate row
    // stays, but it must not be counted twice in a movement total. Rows for the same subscription,
    // type, amounts and currency within this window are one movement.
    public static readonly TimeSpan SimultaneousDuplicateWindow = TimeSpan.FromSeconds(60);

    /// <summary>The rule above for one pair: <paramref name="row"/> is the same movement as <paramref name="stored"/>, a
    /// row of the same subscription that is already in the ledger. Since PB8 the writer applies it too (RevenueLedgerIdempotency),
    /// so such a row is no longer written; the collapse below stays for the rows written before that.
    /// <para>The gap counts in both directions. The row saved second can carry the EARLIER time: its writer noted
    /// the time first and saved last. (The collapse below sorts by time before it compares, which comes to the same.)</para>
    /// <para>CASH-PLANS: a row that records a payment by hand is never a repeat. Two months recorded one after the other,
    /// at the same price, look like one, and dropping the second would lose its tax invoice. What stops the same payment
    /// from being recorded twice is the activation itself (its lock and the period end it expects).</para></summary>
    public static bool IsSameMovement(LedgerMovement stored, LedgerMovement row) =>
        row.PaymentMethod is null
        && stored with { OccurredAt = row.OccurredAt, PaymentMethod = null } == row
        && (row.OccurredAt - stored.OccurredAt).Duration() <= SimultaneousDuplicateWindow;

    private static List<SubscriptionRevenueEvent> CollapseNearSimultaneousDuplicates(
        IEnumerable<SubscriptionRevenueEvent> events)
    {
        List<SubscriptionRevenueEvent> kept = [];
        foreach (SubscriptionRevenueEvent e in events.OrderBy(x => x.OccurredAt).ThenBy(x => x.CreatedAt))
        {
            bool duplicate = kept.Any(k =>
                k.SubscriptionId == e.SubscriptionId
                && k.Type == e.Type
                && k.MrrBefore == e.MrrBefore
                && k.MrrAfter == e.MrrAfter
                && k.Currency == e.Currency
                && k.PreviousCurrency == e.PreviousCurrency
                && e.OccurredAt - k.OccurredAt <= SimultaneousDuplicateWindow);
            if (!duplicate) kept.Add(e);
        }
        return kept;
    }

    /// <summary>The subscriptions actively billing (with MRR above zero, in either currency) at instant t — the
    /// "existing customers" cohort a retention rate is measured against.</summary>
    public static HashSet<Guid> BillingSubscriptionsAt(IEnumerable<SubscriptionRevenueEvent> events, DateTime t) =>
        events
            .Where(e => e.OccurredAt <= t)
            .GroupBy(e => e.SubscriptionId)
            .Select(g => g.OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.CreatedAt).First())
            .Where(latest => BillingTypes.Contains(latest.Type) && latest.MrrAfter > 0m)
            .Select(latest => latest.SubscriptionId)
            .ToHashSet();

    /// <summary>Movement totals in one currency for one calendar month — only the five ChartMogul/Baremetrics
    /// movement types and CurrencyChange feed this; Paused/Resumed/PastDue/Recovered are state, not MRR movement,
    /// and are excluded here even though they're real ledger rows. A currency change takes the old amount out of one
    /// currency and puts the new one in the other, so each currency's Net still equals its change in MRR.</summary>
    public static MrrMovementTotals MovementsFor(
        IEnumerable<SubscriptionRevenueEvent> monthEvents, MrrCurrency currency = MrrCurrency.Eur)
    {
        string code = MrrRules.CodeOf(currency);
        return Totals(
            CollapseNearSimultaneousDuplicates(monthEvents),
            e => e.Type,
            e => (e.Currency == code ? e.MrrAfter : 0m)
                 - ((e.PreviousCurrency ?? e.Currency) == code ? e.MrrBefore : 0m));
    }

    /// <summary>Movement totals of both currencies together, in euros, lek converted at <paramref name="lekPerEuro"/>:
    /// what a retention rate over all customers needs. One rate for every amount, so the rate moving is never read as
    /// customers leaving. A currency change counts by what it did to revenue: an expansion when the new plan is worth
    /// more at that rate, otherwise a contraction. Not rounded: round what is shown.</summary>
    public static MrrMovementTotals MovementsInEuro(IEnumerable<SubscriptionRevenueEvent> monthEvents, decimal lekPerEuro)
    {
        decimal InEuro(decimal amount, string code) => code == MrrRules.LekCurrency ? amount / lekPerEuro : amount;
        decimal Delta(SubscriptionRevenueEvent e) =>
            InEuro(e.MrrAfter, e.Currency) - InEuro(e.MrrBefore, e.PreviousCurrency ?? e.Currency);

        return Totals(
            CollapseNearSimultaneousDuplicates(monthEvents),
            e => e.Type != RevenueEventType.CurrencyChange ? e.Type
                : Delta(e) >= 0m ? RevenueEventType.Expansion
                : RevenueEventType.Contraction,
            Delta);
    }

    private static MrrMovementTotals Totals(
        List<SubscriptionRevenueEvent> events,
        Func<SubscriptionRevenueEvent, RevenueEventType> typeOf,
        Func<SubscriptionRevenueEvent, decimal> delta)
    {
        decimal Sum(RevenueEventType type) => events.Where(e => typeOf(e) == type).Sum(delta);

        decimal newMrr = Sum(RevenueEventType.New);
        decimal expansion = Sum(RevenueEventType.Expansion);
        decimal reactivation = Sum(RevenueEventType.Reactivation);
        decimal contraction = Sum(RevenueEventType.Contraction); // already negative (MrrAfter < MrrBefore)
        decimal churn = Sum(RevenueEventType.Churn);             // already negative (MrrAfter == 0)

        decimal currencyChange = Sum(RevenueEventType.CurrencyChange); // either sign

        return new MrrMovementTotals(newMrr, expansion, reactivation, contraction, churn, currencyChange,
            newMrr + expansion + reactivation + contraction + churn + currencyChange);
    }
}

public sealed record MrrMovementTotals(
    decimal New, decimal Expansion, decimal Reactivation, decimal Contraction, decimal Churn, decimal CurrencyChange,
    decimal Net);

/// <summary>What makes two ledger rows of one subscription the same movement, plus when it happened.</summary>
public sealed record LedgerMovement(
    RevenueEventType Type, decimal MrrBefore, decimal MrrAfter, string Currency, string? PreviousCurrency, DateTime OccurredAt,
    ManualPaymentMethod? PaymentMethod = null)
{
    public static LedgerMovement Of(SubscriptionRevenueEvent e) =>
        new(e.Type, e.MrrBefore, e.MrrAfter, e.Currency, e.PreviousCurrency, e.OccurredAt, e.PaymentMethod);
}
