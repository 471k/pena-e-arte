using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// S4-auto: a new plan to be paid with the saved card when the current POK subscription reaches its period end (a
/// scheduled downgrade, or the S5b step-up). POK can't change a subscription's plan, so the current one is cancelled at
/// the period end and, once it has ended, a new POK subscription is started on the card POK saved for it.
/// <para>The row holds what was agreed (the POK plan row, its amount and currency) and the subscription whose saved
/// card pays (<see cref="SourcePokSubscriptionId"/>: the studio's own, taken from its row on the server when the charge
/// was scheduled). The card id itself is never stored: the POK client reads it at the moment of use.</para>
/// <para>Platform scope like <see cref="PokUpgrade"/>: no tenant query filter (the job has no tenant). Owner handlers
/// always read it by the caller's own studio id.</para>
/// </summary>
public class PokPeriodEndCharge
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public Guid SubscriptionId { get; set; }
    public Guid StudioId { get; set; }

    public PokPeriodEndChargeKind Kind { get; set; }
    public PokPeriodEndChargeStatus Status { get; set; } = PokPeriodEndChargeStatus.Scheduled;

    /// <summary>The merchant of both subscriptions (a saved card belongs to its merchant).</summary>
    public string PokMerchantId { get; set; } = string.Empty;

    /// <summary>The POK subscription that ends at <see cref="DueAt"/> and whose saved card pays the new one.</summary>
    public string SourcePokSubscriptionId { get; set; } = string.Empty;

    /// <summary>What was agreed: the POK plan row and its price when the charge was scheduled. A row that changed
    /// since is never charged.</summary>
    public Guid PokSubscriptionPlanId { get; set; }
    public decimal Amount { get; set; }
    public string Currency { get; set; } = string.Empty;

    /// <summary>The period end of the source subscription: nothing is charged before it.</summary>
    public DateTime DueAt { get; set; }

    /// <summary>The new POK subscription, stored before POK is asked to charge.</summary>
    public string? NewPokSubscriptionId { get; set; }

    /// <summary>Set (and committed) before the one charge call; a later run only reads POK's state.</summary>
    public DateTime? ChargeAttemptedAt { get; set; }

    public DateTime? ClosedAt { get; set; }

    /// <summary>#596 (a): when the source subscription ended and the studio kept its plan, waiting for the charge's
    /// outcome (at most 24 hours after <see cref="DueAt"/>), instead of dropping to Free. Null: no plan is held.</summary>
    public DateTime? PlanKeptAt { get; set; }

    /// <summary>#596 (b): when the charge was first found failed; the retry days count from here.</summary>
    public DateTime? FailedAt { get; set; }

    /// <summary>#596 (b): how many of the retry steps (days 1, 3 and 7) are done.</summary>
    public int RetryCount { get; set; }

    /// <summary>#596 (b): when the job next looks at a <c>Retrying</c> row (the next step, or the reading of an attempt).</summary>
    public DateTime? NextRetryAt { get; set; }

    /// <summary>A short code for the logs and the admin (never a POK message or an address).</summary>
    public string? Outcome { get; set; }

    /// <summary>The owner who confirmed the change; null for the S5b step-up (the job).</summary>
    public Guid? RequestedByUserId { get; set; }
    public Guid? StoppedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }

    public Subscription Subscription { get; set; } = null!;
}
