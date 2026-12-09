namespace Pena_e_Arte.Domain.Entities;

/// <summary>One row per paid Stripe invoice or succeeded POK charge — powers the "Discounts this month"
/// platform-stats figure and is reusable by the future revenue ledger/yearly-refund calc. Deliberately not a
/// TenantEntity, same reasoning as Subscription itself: admin needs a cross-tenant read for the
/// monthly aggregate.
/// <para>Exactly one of <see cref="StripeInvoiceId"/> and <see cref="PokChargeId"/> is set (W1 S3): a Stripe invoice
/// or a POK charge. Both are unique (MySQL's unique index allows many NULLs). Enforced in code
/// (<see cref="IsWellFormed"/>, checked by the writers' tests); the project uses no check constraints.</para></summary>
public class SubscriptionInvoicePayment
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SubscriptionId { get; set; }
    public Guid StudioId { get; set; }

    /// <summary>Stripe's invoice id; null on a POK charge row. History since W9 (9 Dec 2026): no new Stripe row is
    /// written, stored ones are still shown to the admin.</summary>
    public string? StripeInvoiceId { get; set; }

    /// <summary>POK's charge id (W1 S3); null on a Stripe row. Staging's simulated charges carry no id: their row is
    /// keyed <c>evt:</c> + the event id instead (never in production, where every charge has an id).</summary>
    public string? PokChargeId { get; set; }

    public bool IsWellFormed => StripeInvoiceId is null != (PokChargeId is null);

    public decimal AmountPaid { get; set; }
    public decimal DiscountAmount { get; set; }
    public string Currency { get; set; } = string.Empty;

    /// <summary>When Stripe actually paid this invoice — not the period it covers.</summary>
    public DateTime PaidAt { get; set; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>This invoice's billing period start (Stripe invoice line item). Null for
    /// invoices recorded before this column existed — the yearly-refund calculator treats
    /// that as "no quote available" rather than guessing.</summary>
    public DateTime? PeriodStart { get; set; }

    /// <summary>The tier's Monthly PlanPrice.Price at the moment this invoice paid — Yearly
    /// invoices only. Used by YearlyRefundCalculator so a later Monthly price change never
    /// retroactively changes what an already-issued refund would have been.</summary>
    public decimal? MonthlyReferencePrice { get; set; }

    /// <summary>History: the Stripe refund target of a Stripe invoice row. No longer read or written.
    /// W9 (9 Dec 2026): Stripe billing is removed. The column stays (no migration in W9); dropping it is a parked follow-up.</summary>
    public string? StripePaymentIntentId { get; set; }

    public Subscription Subscription { get; set; } = null!;
}
