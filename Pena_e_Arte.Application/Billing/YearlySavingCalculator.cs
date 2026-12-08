namespace Pena_e_Arte.Application.Billing;

/// <summary>
/// D7 — the yearly saving is computed from real prices, never typed or read from
/// Plan.YearlyDiscountPercent. Shared by GetPlansHandler (owner-facing plan catalogue)
/// and TrialExpiryWarningJob (trial warning email copy) so the rule lives in one place.
/// See architecture.md Decisions Log.
/// </summary>
public static class YearlySavingCalculator
{
    /// <summary>
    /// Null when Monthly is 0 or the computed saving isn't positive. Two decimals, half away from zero: the same
    /// direction as the app's money rule and as the frontend's own label (yearlySavingLabel.ts), so the two never
    /// disagree at a midpoint.
    /// </summary>
    public static decimal? MonthsFree(decimal monthly, decimal yearly)
    {
        if (monthly <= 0) return null;
        decimal saving = monthly * 12 - yearly;
        return saving > 0 ? Math.Round(saving / monthly, 2, MidpointRounding.AwayFromZero) : null;
    }

    /// <summary>Floored, so it never overstates the saving. Null under the same conditions as MonthsFree.</summary>
    public static int? PercentFloor(decimal monthly, decimal yearly)
    {
        if (monthly <= 0) return null;
        decimal saving = monthly * 12 - yearly;
        return saving > 0 ? (int)Math.Floor((1 - yearly / (monthly * 12)) * 100) : null;
    }
}
