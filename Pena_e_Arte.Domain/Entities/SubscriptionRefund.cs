using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

/// <summary>One row per issued (or explicitly-declined) yearly-cancellation refund — one per
/// SubscriptionInvoicePayment (enforced by a unique index), recording exactly what was
/// refunded, why, and by whom. Deliberately not a TenantEntity, same reasoning as
/// Subscription/SubscriptionInvoicePayment — admin needs a cross-tenant read for the
/// "Refunds this month" platform-stats figure.</summary>
public class SubscriptionRefund
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SubscriptionId { get; set; }
    public Guid StudioId { get; set; }
    public Guid SubscriptionInvoicePaymentId { get; set; }

    // History (W9, 9 Dec 2026): set on refunds that went through Stripe. Never written any more; still read for the
    // admin's refund history ("did it reach Stripe").
    public string? StripeRefundId { get; set; }

    /// <summary>The Stripe invoice refunded; <c>""</c> on a bank-transfer row (W1 S4b: a POK charge has no Stripe invoice,
    /// and the column stays non-null so the existing readers keep working). The charge is SubscriptionInvoicePaymentId.</summary>
    public string StripeInvoiceId { get; set; } = string.Empty;

    /// <summary>W1 S4b: Stripe (existing rows) or BankTransfer (owed by TattooOS, paid by hand). The default stays
    /// Stripe because the column's stored default is (no migration in W9); every writer sets BankTransfer.</summary>
    public RefundMethod Method { get; set; } = RefundMethod.Stripe;

    /// <summary>BankTransfer only: when an admin marked it paid, who, and the transfer's own reference (never an account
    /// number: the validator refuses anything shaped like an IBAN; no bank details are stored).</summary>
    public DateTime? PaidAt { get; set; }
    public Guid? PaidByUserId { get; set; }
    public string? TransferReference { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;
    public int MonthsUsed { get; set; }
    public decimal AmountPaid { get; set; }
    public decimal MonthlyReferencePrice { get; set; }
    public RefundRule Rule { get; set; }
    public Guid InitiatedByUserId { get; set; }

    /// <summary>Required when Rule is AdminFull/AdminNone (validator) — never PII, a free-text
    /// business justification only.</summary>
    public string? AdminReason { get; set; }
    public RefundStatus Status { get; set; } = RefundStatus.Pending;
    public string? FailureReason { get; set; }
    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;
    public DateTime? UpdatedAt { get; set; }

    public Subscription Subscription { get; set; } = null!;
}
