using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

public class Subscription
{
    public Guid Id { get; init; } = Guid.NewGuid();
    public Guid StudioId { get; set; }
    public Guid? PlanId { get; set; }

    /// <summary>Which cadence this subscription is actually billed on. Independent of
    /// PlanId — see architecture.md Decisions Log, "Plan/PlanPrice split".</summary>
    public BillingInterval BillingInterval { get; set; } = BillingInterval.Monthly;

    /// <summary>Plan a scheduled downgrade switches to at the end of the current period. Null when no change is pending.</summary>
    public Guid? PendingPlanId { get; set; }

    /// <summary>Interval that PendingPlanId will apply under, once it lands. Set and
    /// cleared together with PendingPlanId — always both null or both non-null.</summary>
    public BillingInterval? PendingBillingInterval { get; set; }

    public SubscriptionStatus Status { get; set; }

    /// <summary>True when this subscription ends at CurrentPeriodEnd instead of renewing (POK cancels it then, or a
    /// cash plan's paid period runs out) — Status stays "Active" until then, so this is the only signal that the
    /// subscription is actually ending.</summary>
    public bool CancelAtPeriodEnd { get; set; }

    /// <summary>Null once the subscription converts to a paid plan — trial is no longer applicable.</summary>
    public DateTime? TrialExpiresAt { get; set; }

    /// <summary>The trial end the owner's 48-hour warning email was sent for (TrialExpiryWarningJob). A warning is due
    /// while this differs from <see cref="TrialExpiresAt"/>, so a trial an admin extends gets one warning for its new
    /// end, and the scheduled job and the hourly sweep claim it atomically (only one of them sends). Null when no
    /// warning was sent for any end.</summary>
    public DateTime? TrialWarningSentFor { get; set; }

    public DateTime CurrentPeriodEnd { get; set; }
    public DateTime GracePeriodEnd { get; set; }

    /// <summary>POK's subscription id when this studio is billed through POK (W1). Null on
    /// trial-only and cash-billed subscriptions.</summary>
    public string? PokSubscriptionId { get; set; }

    /// <summary>The POK merchant the POK subscription lives under, kept per subscription so studios can be
    /// moved to another merchant (the future company account) one re-subscription at a time.</summary>
    public string? PokMerchantId { get; set; }

    /// <summary>The <see cref="Entities.PokSubscriptionPlan"/> the POK subscription was created on.</summary>
    public Guid? PokSubscriptionPlanId { get; set; }

    public DateTime CreatedAt { get; init; } = DateTime.UtcNow;

    /// <summary>When Status most recently transitioned into PastDue. Null when not currently
    /// past due. Drives PastDueReminderJob's day-1/3/7 escalation schedule.</summary>
    public DateTime? PastDueSince { get; set; }

    /// <summary>W1 S4 (S4-8): when POK will next try the card of a past-due POK subscription, from
    /// <c>subscription.dunning.retry_scheduled</c>'s <c>data.nextRetryAt</c> (UTC). Cleared on recovery, on a drop to
    /// Free and whenever POK reports the subscription active. Null when unknown or not past due.</summary>
    public DateTime? PokNextRetryAt { get; set; }

    /// <summary>CASH-PLANS: the period end the owner was told about when a month paid in cash or by bank transfer ended
    /// with no payment recorded (SubscriptionLifecycleSweepJob, rule 6). A payment moves <see cref="CurrentPeriodEnd"/>,
    /// so this and the next two stop meaning anything by themselves and are never cleared. Null when never told.</summary>
    public DateTime? CashNoticeFor { get; set; }

    /// <summary>When that first email was accepted: the seven days before the move to Free start here. Empty while
    /// <see cref="CashNoticeFor"/> is set: the email is being sent.</summary>
    public DateTime? CashNoticeAt { get; set; }

    /// <summary>The period end the second email (day 3) was sent for. While the first email is being sent
    /// (<see cref="CashNoticeAt"/> empty) it holds when that started, so a run that died there is picked up an hour
    /// later.</summary>
    public DateTime? CashReminderFor { get; set; }

    /// <summary>CASH-MONTH-REMINDER: the period end the owner was told about three days before it came. Null when never
    /// told. Like the three above, a payment makes it meaningless and nothing clears it.</summary>
    public DateTime? CashEndsSoonFor { get; set; }

    /// <summary>Admin-set opt-out of the automated dunning email schedule for this studio. For a card plan only the
    /// reminder emails stop. For a plan paid in cash or by bank transfer it also stops the move to Free, so the studio
    /// stays on its plan (CASH-PLANS, Phi, 23 Dec 2026).</summary>
    public bool DunningExcludedManually { get; set; }

    /// <summary>What this subscription is actually billed, snapshotted from the POK plan (or the
    /// cash-billed Monthly PlanPrice) at activation time. Null until a billing
    /// event populates it or the backfill command runs — MrrRules.MonthlyEquivalent falls back
    /// to the live PlanPrice lookup while null. See architecture.md Decisions Log, "Subscription
    /// billed-amount snapshot".</summary>
    public decimal? BilledUnitAmount { get; set; }
    public int? BilledQuantity { get; set; }
    public string? BilledCurrency { get; set; }

    public Studio Studio { get; set; } = null!;
    public Plan? Plan { get; set; }
}
