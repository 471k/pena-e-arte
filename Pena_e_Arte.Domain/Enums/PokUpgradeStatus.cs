namespace Pena_e_Arte.Domain.Enums;

/// <summary>W1 S4c: where an upgrade on POK stands. Open: the new plan's checkout was started and isn't paid yet.
/// Completed: the new plan is active and the studio moved to it. Abandoned: the checkout ended unpaid (nothing changed).</summary>
public enum PokUpgradeStatus
{
    Open,
    Completed,
    Abandoned,
}
