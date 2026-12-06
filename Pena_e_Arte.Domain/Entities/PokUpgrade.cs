using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// W1 S4c (D15): an upgrade of a plan paid by card through POK. POK can't change a subscription's plan, so an upgrade is
/// a new POK subscription for the new plan (paid in full at checkout) that replaces the current one only once it is
/// active. This row holds what the owner confirmed (the refund owed for the unused part of the current charge) and the
/// subscription being replaced, so the switch, the refund and the old subscription's cancel happen once, whichever path
/// (the return page, the webhook job, the hourly catch-up) sees the new subscription active first.
/// <para>Platform scope like <see cref="Subscription"/>: no tenant query filter (the webhook job has no tenant). Owner
/// handlers always read it by the caller's own studio id.</para>
/// </summary>
public class PokUpgrade
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid SubscriptionId { get; set; }
    public Guid StudioId { get; set; }
    public PokUpgradeStatus Status { get; set; } = PokUpgradeStatus.Open;

    /// <summary>The new POK subscription (the upgrade's checkout) and its merchant and plan row.</summary>
    public string PokMerchantId { get; set; } = string.Empty;
    public string PokSubscriptionId { get; set; } = string.Empty;
    public Guid PokSubscriptionPlanId { get; set; }

    /// <summary>The POK subscription being replaced, and its merchant (the active merchant may have changed since).</summary>
    public string ReplacedPokMerchantId { get; set; } = string.Empty;
    public string ReplacedPokSubscriptionId { get; set; } = string.Empty;

    /// <summary>When the replaced subscription was cancelled on POK; null until then (the retry job keeps trying).</summary>
    public DateTime? ReplacedCancelledAt { get; set; }

    /// <summary>The refund the owner confirmed for the current charge: recorded as owed when the upgrade completes.
    /// RefundChargeId is the <see cref="SubscriptionInvoicePayment"/> refunded.</summary>
    public Guid RefundChargeId { get; set; }
    public decimal RefundAmount { get; set; }
    public string RefundCurrency { get; set; } = string.Empty;
    public RefundRule RefundRule { get; set; }
    public int MonthsUsed { get; set; }
    public decimal MonthlyReferencePrice { get; set; }

    public Guid RequestedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? CompletedAt { get; set; }

    public Subscription Subscription { get; set; } = null!;
}
