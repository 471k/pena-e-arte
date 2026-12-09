namespace Pena_e_Arte.Application.Billing;

/// <summary>
/// The studio trial's length and the grace period after it (W2 phase 5, contracts §1.8). One place for both numbers, so
/// registration, a trial extension and the public catalogue's <c>trialDays</c> can't disagree. Changing a value changes
/// new studios only: existing studios keep the dates stored on them.
/// </summary>
public static class TrialPolicy
{
    /// <summary>Days of free trial a new studio gets (D11: no card, nothing charged). The standard trial, and the
    /// number the public catalogue shows as <c>trialDays</c>.</summary>
    public const int Days = 14;

    /// <summary>Extra trial days for a studio that registers with a valid referral code (REF1, D13: 14 + 30 = 44
    /// days). The referrer's own reward is a separate decision and is not part of this.</summary>
    public const int ReferralBonusDays = 30;

    /// <summary>Days between the trial end and the stored <c>GracePeriodEnd</c>. W9 (9 Dec 2026): a trial that ends
    /// moves to Free at once, so no studio spends these days read-only any more; the date is still stored at
    /// registration and on a trial extension, and still ends a row that was already in GracePeriod.</summary>
    public const int GraceDays = 7;

    /// <summary>SMS a trialing studio (a subscription with no plan yet) may send per calendar month, counted like a
    /// plan's <c>MaxSmsPerMonth</c>; past it, email instead (W3 F5, Phi 5 Dec: Studio's 120).</summary>
    public const int SmsDuringTrial = 120;

    /// <summary>The trial length of a new studio: <see cref="Days"/>, plus <see cref="ReferralBonusDays"/> when a
    /// valid referral code was applied at registration.</summary>
    public static int DaysFor(bool referralCodeApplied) =>
        referralCodeApplied ? Days + ReferralBonusDays : Days;

    /// <summary>The trial end and the grace end of a studio that registers at <paramref name="utcNow"/>. The one
    /// place that turns the policy into dates, so every registration path gives a referred studio the same trial and
    /// starts the grace period after that longer trial, not after day 14.</summary>
    public static TrialPeriod StartingAt(DateTime utcNow, bool referralCodeApplied)
    {
        DateTime trialEnd = utcNow.AddDays(DaysFor(referralCodeApplied));
        return new TrialPeriod(trialEnd, trialEnd.AddDays(GraceDays));
    }
}

/// <summary>A new studio's trial end and the end of the grace period after it, both UTC.</summary>
public readonly record struct TrialPeriod(DateTime TrialEnd, DateTime GraceEnd);
