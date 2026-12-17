using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

/// <summary>One row per succeeded POK charge — powers the "Discounts this month"
/// platform-stats figure and is reusable by the future revenue ledger/yearly-refund calc. Deliberately not a
/// TenantEntity, same reasoning as Subscription itself: admin needs a cross-tenant read for the
/// monthly aggregate.
/// <para>A row is well formed when <see cref="PokChargeId"/> is set (unique index). W9-COL (9 Dec 2026): the Stripe
/// invoice and payment intent ids are out of the model. Enforced in code (<see cref="IsWellFormed"/>, checked by the
/// writers' tests); the project uses no check constraints.</para></summary>
public class SubscriptionInvoicePayment
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SubscriptionId { get; set; }
    public Guid StudioId { get; set; }

    /// <summary>POK's charge id (W1 S3). Staging's simulated charges carry no id: their row is
    /// keyed <c>evt:</c> + the event id instead (never in production, where every charge has an id).</summary>
    public string? PokChargeId { get; set; }

    public bool IsWellFormed => PokChargeId is not null;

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

    /// <summary>RUN17: the plan and interval this charge paid for (the POK plan row's), for the fiscal invoice. Null for
    /// charges recorded before RUN17; those fall back to the subscription's plan.</summary>
    public Guid? PlanId { get; set; }
    public BillingInterval? BillingInterval { get; set; }

    public Subscription Subscription { get; set; } = null!;
}
