namespace Pena_e_Arte.Application.Billing;

/// <summary>
/// The studio trial's length and the grace period after it (W2 phase 5, contracts §1.8). One place for both numbers, so
/// registration, a trial extension and the public catalogue's <c>trialDays</c> can't disagree. Changing a value changes
/// new studios only: existing studios keep the dates stored on them.
/// </summary>
public static class TrialPolicy
{
    /// <summary>Days of free trial a new studio gets (D11: no card, nothing charged).</summary>
    public const int Days = 14;

    /// <summary>Days of grace after the trial ends before the studio moves on (read-only on Stripe, Free on POK).</summary>
    public const int GraceDays = 7;
}
