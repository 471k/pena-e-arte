using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// S5b: one launch-offer subscriber's move to the standard price. One row per subscription (unique), so the notice is
/// recorded once and the move happens once however often the job runs.
/// <para>The row keeps the standard price the notice named (<see cref="StandardAmount"/>, from the POK plan row), when
/// the notice was sent, and the earliest moment the move may happen (<see cref="NotBefore"/>: one calendar month after
/// the notice, Europe/Tirane).</para>
/// <para>Platform scope like <see cref="PokUpgrade"/>: no tenant query filter (the job has no tenant). Owner handlers
/// always read it by the caller's own studio id.</para>
/// </summary>
public class LaunchOfferStepUp
{
    public Guid Id { get; init; } = Guid.NewGuid();

    public Guid SubscriptionId { get; set; }
    public Guid StudioId { get; set; }

    public LaunchOfferStepUpState State { get; set; } = LaunchOfferStepUpState.Pending;

    /// <summary>The offer subscription the notice was about. A studio on another subscription is never moved.</summary>
    public string PokSubscriptionId { get; set; } = string.Empty;

    public Guid OfferPokSubscriptionPlanId { get; set; }
    public Guid StandardPokSubscriptionPlanId { get; set; }

    /// <summary>The standard price the notice named, in the plan row's own currency.</summary>
    public decimal StandardAmount { get; set; }
    public string Currency { get; set; } = string.Empty;

    /// <summary>When the notice email was sent successfully; null until then.</summary>
    public DateTime? NoticeSentAt { get; set; }

    /// <summary>The move never happens at a renewal before this instant.</summary>
    public DateTime? NotBefore { get; set; }

    /// <summary>The period end the move is scheduled for; null until it is scheduled.</summary>
    public DateTime? DueAt { get; set; }

    /// <summary>#596 (e): committed just before POK is asked to end the offer subscription at its period end. If the
    /// database fails after POK accepted, POK's later "cancellation scheduled" event finds this and stores the same plan
    /// as pending (with the step-up's email), instead of reading it as the owner's own cancellation.</summary>
    public DateTime? EndRequestedAt { get; set; }

    /// <summary>A short code for the logs and the admin (never a POK message or an address).</summary>
    public string? Outcome { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime? ClosedAt { get; set; }

    public Subscription Subscription { get; set; } = null!;
}
