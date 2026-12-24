using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Platform.Revenue;

/// <summary>
/// The one writer for the subscription revenue ledger — every MRR-affecting transition calls
/// this, so "compute before/after, skip if unchanged, build an idempotency key, insert" lives
/// in exactly one place. See architecture.md Decisions Log, "Subscription revenue ledger
/// (2026-09-24)".
/// <para>PB8 (6 Dec 2026): a movement is written once. The row's <c>IdempotencyKey</c> (see
/// <see cref="IdempotencyKeyFor"/>) is set when the row is saved, and a row that repeats a movement already in the
/// ledger is dropped there, not here: only at save time is the ledger's latest row known. See
/// <c>RevenueLedgerIdempotency</c> in Infrastructure.</para>
/// </summary>
public static class RevenueEventRecorder
{
    private static readonly HashSet<RevenueEventType> AlwaysRecord =
        [RevenueEventType.PastDue, RevenueEventType.Recovered, RevenueEventType.Paused, RevenueEventType.Resumed];

    /// <summary>Records a movement unless it's a no-op (the same amount before and after) for a type
    /// whose whole point IS the amount changing (New/Expansion/Contraction/Churn/Reactivation).
    /// PastDue/Recovered/Paused/Resumed are state-only movements — always record them even
    /// when the contracted amount didn't change, since Type alone carries the meaning.
    /// <paramref name="recordWhenUnchanged"/> records the row anyway: a subscription billed in a currency that is
    /// neither euro nor lek reads 0 before and after, and the end of a paid plan must still be in the history.
    /// <para>MRR2 (11 Dec 2026): each amount carries its currency. When a paying subscription goes from one currency to
    /// the other, the two amounts can't be compared, so the row is a <see cref="RevenueEventType.CurrencyChange"/>
    /// whatever <paramref name="type"/> says: it names both currencies and is neither churn nor an upgrade.</para></summary>
    public static void Record(
        IAppDbContext db, Subscription subscription, MrrAmount before, MrrAmount after,
        RevenueEventType type, string source, string? stripeEventId, DateTime? occurredAt = null,
        bool recordWhenUnchanged = false, ManualPaymentMethod? paymentMethod = null)
    {
        bool changesCurrency = before.Amount > 0m && after.Amount > 0m && before.Currency != after.Currency;
        if (changesCurrency) type = RevenueEventType.CurrencyChange;
        else if (before.Amount == after.Amount && !recordWhenUnchanged && !AlwaysRecord.Contains(type)) return;

        // A zero carries no currency of its own: a churn is in the currency the plan was billed in.
        MrrCurrency currency = after.Amount > 0m || before.Amount == 0m ? after.Currency : before.Currency;

        DateTime at = occurredAt ?? DateTime.UtcNow;

        db.SubscriptionRevenueEvents.Add(new SubscriptionRevenueEvent
        {
            SubscriptionId = subscription.Id,
            StudioId = subscription.StudioId,
            OccurredAt = at,
            Type = type,
            PlanId = subscription.PlanId,
            Interval = subscription.BillingInterval,
            MrrBefore = before.Amount,
            MrrAfter = after.Amount,
            Currency = MrrRules.CodeOf(currency),
            PreviousCurrency = changesCurrency ? MrrRules.CodeOf(before.Currency) : null,
            Source = source,
            PaymentMethod = paymentMethod,
            // Webhook sources pass the real Stripe event id (idempotent across redelivery).
            // Non-webhook sources get a deterministic synthetic key so the unique index still
            // rejects an accidental double-call with the same occurredAt, without needing a
            // nullable-unindexed column.
            StripeEventId = stripeEventId ?? $"{source}:{subscription.Id}:{type}:{at:O}",
        });
    }

    /// <summary>
    /// The key that makes a ledger row unique (PB8): the subscription, the type, the amounts and the ledger row this
    /// movement follows ("first" when the subscription has none). <b>Source is deliberately not part of it</b>: the
    /// old synthetic key began with the source, so a grace-period job and the sweep ending the same grace period
    /// wrote two churn rows. The row it follows is what tells a repeat from a real second movement: upgrade,
    /// downgrade and upgrade again inside a minute are three rows, each following a different one.
    /// <para>MRR2: the currencies are in it too, except in a plain euro row, whose key is what it always was.</para>
    /// </summary>
    public static string IdempotencyKeyFor(SubscriptionRevenueEvent row, Guid? followsEventId)
    {
        string currencies = row is { Currency: MrrRules.PlatformCurrency, PreviousCurrency: null }
            ? string.Empty
            : $":{row.PreviousCurrency ?? row.Currency}-{row.Currency}";
        return string.Create(CultureInfo.InvariantCulture,
            $"{row.SubscriptionId:N}:{row.Type}:{row.MrrBefore:0.00}:{row.MrrAfter:0.00}:{(followsEventId is Guid id ? id.ToString("N") : "first")}{currencies}");
    }

    /// <summary>The MRR a subscription contributes right before an activation: its contracted
    /// amount only when it was already billing (Active), otherwise 0 — a Cancelled/Trialing/
    /// GracePeriod subscription keeps its old plan and billed-amount fields but is not billing,
    /// so treating those as "before" would turn a reactivation into a fake contraction.</summary>
    public static MrrAmount MrrBeforeActivation(Subscription subscription) =>
        subscription.Status == SubscriptionStatus.Active ? MrrRules.Billed(subscription) : MrrAmount.None;

    /// <summary>Records the ledger row for an activation (checkout, direct create, manual
    /// activation). A subscription that was already billing (an amount before above zero) becomes an
    /// Expansion/Contraction (or a CurrencyChange, see <see cref="Record"/>); otherwise it's New the first time the ledger sees this
    /// subscription and Reactivation every time after — the ledger itself is the source of
    /// truth for "ever billed", not Status, which can look identical for a fresh row and a
    /// churned-then-reactivating one at the moment of activation.
    /// <para><paramref name="occurredAt"/> is the caller's own "now" (its TimeProvider), as every other row gets: the
    /// ledger orders rows by it, so a row on another clock could sort before the churn it follows.</para>
    /// <para><paramref name="recordWhenUnchanged"/>: a payment recorded by hand has its row even when the price stays the
    /// same, because its tax invoice is made from it. It is an Expansion of zero, so no figure moves.</para></summary>
    public static async Task RecordActivationAsync(
        IAppDbContext db, Subscription subscription, MrrAmount before, MrrAmount after,
        string source, DateTime occurredAt, CancellationToken ct, bool knownNew = false,
        ManualPaymentMethod? paymentMethod = null, bool recordWhenUnchanged = false)
    {
        RevenueEventType type;
        if (before.Amount > 0m)
        {
            type = after.Amount >= before.Amount ? RevenueEventType.Expansion : RevenueEventType.Contraction;
        }
        else
        {
            bool everBilled = !knownNew
                && await db.SubscriptionRevenueEvents.AnyAsync(e => e.SubscriptionId == subscription.Id, ct);
            type = everBilled ? RevenueEventType.Reactivation : RevenueEventType.New;
        }

        Record(db, subscription, before, after, type, source, stripeEventId: null, occurredAt,
            recordWhenUnchanged: recordWhenUnchanged, paymentMethod: paymentMethod);
    }

    /// <summary>The Type of the most recent ledger row for a subscription (OccurredAt, then
    /// insertion order — same tiebreak as RevenueLedgerRules), or null when it has none. Used
    /// to keep state-only events (Paused/Resumed) from being written when they'd be
    /// meaningless or would resurrect a cancelled contract.</summary>
    public static Task<RevenueEventType?> LatestTypeAsync(
        IAppDbContext db, Guid subscriptionId, CancellationToken ct) =>
        db.SubscriptionRevenueEvents
            .Where(e => e.SubscriptionId == subscriptionId)
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.CreatedAt)
            .Select(e => (RevenueEventType?)e.Type)
            .FirstOrDefaultAsync(ct);
}
