using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

/// <summary>Append-only ledger row, written at the moment an MRR-affecting transition actually
/// happens — so MRR history on or after the ledger's start is recorded, not reconstructed from
/// current state. Deliberately not a TenantEntity, same reasoning as Subscription/
/// SubscriptionRefund — admin-only, cross-tenant aggregate reads.
///
/// MrrBefore/MrrAfter are the subscription's contracted monthly-equivalent MRR. Churn's
/// MrrAfter is always 0 (the contract ends); Paused/PastDue's MrrAfter equals MrrBefore (the
/// contract is unchanged, only its billing inclusion changes — derived from Type at query time).</summary>
public class SubscriptionRevenueEvent
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SubscriptionId { get; set; }
    public Guid StudioId { get; set; }
    public DateTime OccurredAt { get; set; }
    public RevenueEventType Type { get; set; }
    public Guid? PlanId { get; set; }
    public BillingInterval? Interval { get; set; }
    public decimal MrrBefore { get; set; }
    public decimal MrrAfter { get; set; }

    /// <summary>MRR2 (11 Dec 2026): the currency of MrrAfter, "eur" or "all" (lek), as <c>Subscription.BilledCurrency</c>
    /// writes it. Also that of MrrBefore, unless <see cref="PreviousCurrency"/> is set. Amounts in different currencies
    /// are never added up as they are.</summary>
    public string Currency { get; set; } = "eur";

    /// <summary>The currency of MrrBefore, on a CurrencyChange row only. Null on every other row.</summary>
    public string? PreviousCurrency { get; set; }

    /// <summary>
    /// RUN18 add-on (CASH-INVOICE-TIMING): on a manual activation's row, how the studio paid (cash: invoice at once;
    /// bank transfer: within 72 hours). Null on every other row, and on manual activations older than the column (shown
    /// as "cash or transfer, not recorded", with the 72-hour deadline they had).
    /// </summary>
    public ManualPaymentMethod? PaymentMethod { get; set; }

    /// <summary>The handler/job class name that wrote it.</summary>
    public string Source { get; set; } = string.Empty;

    /// <summary>Idempotency key: the real Stripe event id for webhook sources, a deterministic
    /// synthetic key for every other source (see RevenueEventRecorder).</summary>
    // Name kept from Stripe; it is the revenue ledger's duplicate check.
    public string? StripeEventId { get; set; }

    /// <summary>
    /// PB8 (6 Dec 2026): what makes this row the same movement as another, whoever wrote it. Built from the
    /// subscription, the type, the amounts and the ledger row this movement follows (never from Source), and unique in
    /// the database. Two writers acting on the same state at the same moment produce the same key, so the second insert
    /// is refused and dropped. Null on rows written before the key existed.
    /// </summary>
    public string? IdempotencyKey { get; set; }

    /// <summary>Insertion time — tiebreak for same-OccurredAt events, never itself the query axis.</summary>
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
}
