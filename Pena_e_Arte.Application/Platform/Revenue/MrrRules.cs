using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Platform.Revenue;

/// <summary>
/// One studio's subscription plus the extra facts MrrRules needs that don't live on
/// Subscription itself: the studio's own TrialExpiresAt (survives conversion — Subscription's
/// copy is nulled), the latest cancellation audit timestamp — owner- or admin-initiated
/// (Cancelled subscriptions keep a future CurrentPeriodEnd otherwise, or need an immediate
/// end for a yearly cancellation — see §2.1.C, "AdminCancelledAt" renamed "CancelledAt" since
/// it's no longer admin-only), and current/latest suspension state (D6).
/// </summary>
public sealed record SubscriptionRevenueInput(
    Subscription Subscription,
    DateTime? StudioTrialExpiresAt,
    DateTime? CancelledAt,
    bool StudioIsActive,
    DateTime? SuspendedAt);

/// <summary>
/// The currency a revenue figure is counted in (B9, 8 Dec 2026). A subscription counts in exactly one of them, the
/// one it is billed in, and its amount is never moved to the other here: adding lek to euros as if they were euros
/// is the bug this type exists to rule out. Converting a lek total for display is <see cref="MrrEuroTotal"/>'s job.
/// </summary>
public enum MrrCurrency
{
    /// <summary>Euro: cash/transfer and POK plans priced in EUR.</summary>
    Eur,

    /// <summary>Albanian lek (ALL): POK plans priced in lek.</summary>
    Lek,
}

/// <summary>
/// The one definition of MRR — see architecture.md Decisions Log, "One MRR definition
/// (2026-09-23)". Pure and DB-free so both GetPlatformStatsHandler (a single point in time)
/// and GetMrrHistoryHandler (many points in time) agree by construction.
/// </summary>
public static class MrrRules
{
    /// <summary>The platform's reporting currency. Every cash-billed
    /// snapshot uses this. A subscription billed in lek counts in the lek figures
    /// (<see cref="MrrCurrency.Lek"/>), never in the euro ones; one billed in any other currency counts in neither
    /// (R7 — never converted here) and is reported as uncounted rather than silently misreported.</summary>
    public const string PlatformCurrency = "eur";

    /// <summary>ISO 4217 code of the Albanian lek, in the lower case <c>Subscription.BilledCurrency</c> is stored in.</summary>
    public const string LekCurrency = "all";

    /// <summary>
    /// The <b>euro</b> monthly equivalent: 0 for a subscription billed
    /// in another currency. Revenue-ledger writers use <see cref="Billed"/>, which keeps the currency. Reads the billed-amount snapshot first (what POK/cash actually charges this
    /// subscription) — see architecture.md Decisions Log, "Subscription billed-amount
    /// snapshot". Falls back to the live PlanPrice list only pre-snapshot (before Batch 2b's
    /// backfill, or a missed snapshot write).
    /// </summary>
    public static decimal MonthlyEquivalent(Subscription s)
    {
        if (s.BilledUnitAmount is decimal billed)
        {
            if (s.BilledCurrency is string currency && currency != PlatformCurrency)
                return 0m;

            return BilledMonthly(s, billed);
        }

        return s.Plan?.Prices.FirstOrDefault(pp => pp.Interval == s.BillingInterval) is PlanPrice pp
            ? MonthlyEquivalentOf(pp.Price, pp.Interval)
            : 0m;
    }

    /// <summary>
    /// The monthly equivalent in <paramref name="currency"/>: the amount for a subscription billed in it, 0 for any
    /// other. Euro is exactly <see cref="MonthlyEquivalent(Subscription)"/>. Lek reads the billed-amount snapshot
    /// only (the amount POK charges, so a launch-offer subscriber counts at the offer price) with the same
    /// arithmetic: unit amount x quantity, a yearly amount divided by 12. There is no price-list
    /// fallback for lek: the PlanPrice list is in euros.
    /// </summary>
    public static decimal MonthlyEquivalent(Subscription s, MrrCurrency currency) =>
        currency switch
        {
            MrrCurrency.Lek => s.BilledUnitAmount is decimal billed && IsBilledInLek(s) ? BilledMonthly(s, billed) : 0m,
            _ => MonthlyEquivalent(s),
        };

    /// <summary>The monthly equivalent in the currency the subscription is billed in: what the revenue ledger records
    /// (MRR2). Zero euros for a currency that is neither euro nor lek.</summary>
    public static MrrAmount Billed(Subscription s) =>
        IsBilledInLek(s)
            ? MrrAmount.Lek(MonthlyEquivalent(s, MrrCurrency.Lek))
            : MrrAmount.Eur(MonthlyEquivalent(s));

    /// <summary>The code a currency is stored under in <c>Subscription.BilledCurrency</c> and in the revenue ledger.</summary>
    public static string CodeOf(MrrCurrency currency) => currency == MrrCurrency.Lek ? LekCurrency : PlatformCurrency;

    /// <summary>True when the billed-amount snapshot says lek, in any letter case.</summary>
    public static bool IsBilledInLek(Subscription s) =>
        string.Equals(s.BilledCurrency, LekCurrency, StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the snapshot names a currency that is neither euro nor lek: such a subscription is in no
    /// revenue figure. None exists today (plans are priced in EUR or ALL); the dashboard says so if one ever does.</summary>
    public static bool IsBilledInUncountedCurrency(Subscription s) =>
        s.BilledCurrency is string currency && currency != PlatformCurrency && !IsBilledInLek(s);

    private static decimal BilledMonthly(Subscription s, decimal billed)
    {
        // No discount factor since W9-COL: POK has no coupons, and the stored Stripe percent is out of the model.
        decimal monthlyAmount = billed * (s.BilledQuantity ?? 1);
        return s.BillingInterval == BillingInterval.Monthly ? monthlyAmount : monthlyAmount / 12m;
    }

    /// <summary>
    /// Normalises a price to a per-month cost so Monthly and Yearly compare fairly. Shared
    /// with ChangePlanHandler's upgrade/downgrade decision (same arithmetic, a different
    /// input — a plan's list price rather than a subscription's billed amount) so the one
    /// formula never drifts between the two call sites.
    /// </summary>
    public static decimal MonthlyEquivalentOf(decimal price, BillingInterval interval) =>
        interval == BillingInterval.Monthly ? price : price / 12m;

    /// <summary>
    /// The conservative window (D3) during which this subscription was billing, reconstructed
    /// from current state — can under-count but never over-count. Null when the subscription
    /// never billed anything (no plan, or a status that was never billed: Trialing/GracePeriod).
    /// </summary>
    public static (DateTime Start, DateTime? End)? BillingWindow(SubscriptionRevenueInput input, DateTime now)
    {
        Subscription s = input.Subscription;
        if (s.PlanId is null) return null;
        if (s.Status is not (SubscriptionStatus.Active or SubscriptionStatus.PastDue or SubscriptionStatus.Cancelled))
            return null;

        DateTime start = Min(Max(s.CreatedAt, input.StudioTrialExpiresAt ?? s.CreatedAt), now);

        DateTime? end = s.Status == SubscriptionStatus.Cancelled
            ? (input.CancelledAt is DateTime cancelledAt ? Min(s.CurrentPeriodEnd, cancelledAt) : s.CurrentPeriodEnd)
            : null; // Active/PastDue: open — still billing (or was, as of `now`)

        // D6: a suspended studio's window closes at the suspension, whatever its status.
        if (!input.StudioIsActive && input.SuspendedAt is DateTime suspendedAt)
            end = end is DateTime existingEnd ? Min(existingEnd, suspendedAt) : suspendedAt;

        return (start, end);
    }

    /// <summary>
    /// True when this subscription was billing at instant `t`. D2: for the current point
    /// (t == now, always clamped there by callers) this is simply "Active and not suspended" —
    /// no window needed. For any earlier point it falls back to the reconstructed D3 window.
    /// </summary>
    public static bool BillingAt(SubscriptionRevenueInput input, DateTime t, DateTime now)
    {
        if (input.Subscription.PlanId is null) return false;

        if (t >= now)
            return input.Subscription.Status == SubscriptionStatus.Active && input.StudioIsActive;

        (DateTime Start, DateTime? End)? window = BillingWindow(input, now);
        if (window is null) return false;
        (DateTime start, DateTime? end) = window.Value;
        return start <= t && (end is null || end > t);
    }

    // Every total below counts ONE currency (euro unless the caller asks for lek): the same subscriptions pass the
    // same status rules either way, and each contributes only in the currency it is billed in.

    public static decimal MrrAt(
        IEnumerable<SubscriptionRevenueInput> inputs, DateTime t, DateTime now, MrrCurrency currency = MrrCurrency.Eur) =>
        inputs.Where(i => BillingAt(i, t, now)).Sum(i => MonthlyEquivalent(i.Subscription, currency));

    /// <summary>PastDue, now — not in headline MRR, reported on its own line.</summary>
    public static decimal AtRiskMrr(IEnumerable<SubscriptionRevenueInput> inputs, MrrCurrency currency = MrrCurrency.Eur) =>
        inputs
            .Where(i => i.Subscription.Status == SubscriptionStatus.PastDue && i.StudioIsActive)
            .Sum(i => MonthlyEquivalent(i.Subscription, currency));

    /// <summary>Active + CancelAtPeriodEnd, now — still counted in headline MRR (D1), also reported separately.</summary>
    public static decimal ScheduledChurnMrr(
        IEnumerable<SubscriptionRevenueInput> inputs, MrrCurrency currency = MrrCurrency.Eur) =>
        inputs
            .Where(i => i.Subscription.Status == SubscriptionStatus.Active
                        && i.Subscription.CancelAtPeriodEnd
                        && i.StudioIsActive)
            .Sum(i => MonthlyEquivalent(i.Subscription, currency));

    /// <summary>Active or PastDue, studio suspended (D6) — excluded from headline MRR, reported on its own line.</summary>
    public static decimal PausedMrr(IEnumerable<SubscriptionRevenueInput> inputs, MrrCurrency currency = MrrCurrency.Eur) =>
        inputs
            .Where(i => i.Subscription.Status is SubscriptionStatus.Active or SubscriptionStatus.PastDue
                        && !i.StudioIsActive)
            .Sum(i => MonthlyEquivalent(i.Subscription, currency));

    /// <summary>Active, not suspended, monthly-equivalent above zero — the ARPA denominator (D4). A studio has one
    /// subscription in one currency, so the euro and lek counts never overlap and may be added.</summary>
    public static int PayingStudios(IEnumerable<SubscriptionRevenueInput> inputs, MrrCurrency currency = MrrCurrency.Eur) =>
        inputs.Count(i =>
            i.Subscription.Status == SubscriptionStatus.Active
            && i.StudioIsActive
            && MonthlyEquivalent(i.Subscription, currency) > 0);

    public static DateTime EndOfMonth(DateTime monthStart) => monthStart.AddMonths(1).AddTicks(-1);

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    private static DateTime Max(DateTime a, DateTime b) => a > b ? a : b;
}
