namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// Platform-wide aggregate statistics. All counts are point-in-time snapshots.
/// TotalStudios = ActiveSubscriptions + TrialStudios + GracePeriodStudios
///              + PastDueStudios + CancelledStudios
///              (every active studio falls into exactly one bucket).
/// SuspendedStudios are excluded from TotalStudios — they are deactivated by the admin.
/// </summary>
public record PlatformStatsResponse(
    int TotalStudios,
    int ActiveSubscriptions,
    int TrialStudios,
    int GracePeriodStudios,
    int PastDueStudios,
    int CancelledStudios,
    int SuspendedStudios,
    decimal Mrr,
    double? MrrGrowthPercent,
    double TrialConversionRate,
    int NewStudiosThisMonth,
    int PayingStudios,
    decimal AtRiskMrr,
    decimal ScheduledChurnMrr,
    decimal PausedMrr,
    decimal DiscountsThisMonth,
    decimal RefundsThisMonth,
    // W1 S4b: refunds owed by bank transfer and not yet marked paid (any currency), and how many days the oldest has
    // waited (Terms §8(f): within 14 days). Kept apart from RefundsThisMonth so owed money is never counted as paid.
    int RefundsOwedCount = 0,
    int? RefundsOwedOldestDays = null);
