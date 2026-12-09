namespace Pena_e_Arte.Domain.Enums;

/// <summary>S4-auto: where a charge scheduled for the period end stands (<c>PokPeriodEndCharge</c>).</summary>
public enum PokPeriodEndChargeStatus
{
    /// <summary>Waiting for the period end, or being charged.</summary>
    Scheduled,
    /// <summary>The saved card paid and the studio is on the new plan.</summary>
    Completed,
    /// <summary>The card was not charged: the studio is on Free with "Confirm with your card".</summary>
    Failed,
    /// <summary>The owner stopped the automatic charge before it happened.</summary>
    Stopped,
    /// <summary>Something else happened first (the plan ended early, another checkout, the change is no longer pending).</summary>
    Superseded,
    /// <summary>#596 (b): the period-end charge failed; the studio keeps its plan while the card is tried again (or the
    /// owner is asked to confirm it) on days 1, 3 and 7. Then Completed, or Failed and the studio is on Free.</summary>
    Retrying,
}

/// <summary>S4-auto: why a charge is scheduled for the period end.</summary>
public enum PokPeriodEndChargeKind
{
    /// <summary>The owner scheduled a lower plan, or monthly instead of yearly.</summary>
    Downgrade,
    /// <summary>S5b: a launch-offer subscriber moves to the standard price of the same plan.</summary>
    StepUp,
}
