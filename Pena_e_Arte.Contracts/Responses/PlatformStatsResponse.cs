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
    int? RefundsOwedOldestDays = null,
    // B9 (8 Dec 2026), MRR in lek. Every money figure above stays a EURO figure (subscriptions billed in EUR), as
    // before. Lek-billed subscriptions are reported here, in lek, never added to the euro figures.
    LekRevenueResponse? Lek = null,
    // The euro figures plus the lek ones converted at the stored Bank of Albania rate. Null when no usable rate is
    // stored: the page then shows both currencies and says the euro total is unavailable.
    EuroTotalRevenueResponse? EuroTotal = null,
    // Subscriptions billed in a currency that is neither EUR nor ALL: in no figure above, so the page says so.
    int UncountedCurrencySubscriptions = 0);

/// <summary>
/// The revenue figures of subscriptions billed in lek (ALL), in lek, with the same rules as their euro counterparts
/// on <see cref="PlatformStatsResponse"/> (monthly equivalent of the billed amount, a yearly amount divided by 12).
/// Nothing here is converted.
/// </summary>
/// <param name="Mrr">Lek MRR now.</param>
/// <param name="MrrGrowthPercent">Change against the end of last month, in percent; null when last month was 0.</param>
/// <param name="PayingStudios">Studios with an active lek subscription above zero (the lek ARPA denominator).</param>
/// <param name="AtRiskMrr">Past due, in lek.</param>
/// <param name="ScheduledChurnMrr">Active and set to cancel at period end, in lek (still in <paramref name="Mrr"/>).</param>
/// <param name="PausedMrr">Suspended studios, in lek.</param>
public record LekRevenueResponse(
    decimal Mrr,
    double? MrrGrowthPercent,
    int PayingStudios,
    decimal AtRiskMrr,
    decimal ScheduledChurnMrr,
    decimal PausedMrr);

/// <summary>
/// MRR in one reporting currency: euro MRR plus lek MRR converted at <paramref name="Rate"/>. A converted figure is
/// never shown without its rate and the rate's date, so both travel with it.
/// </summary>
/// <param name="Mrr">Euro MRR + lek MRR / rate, the lek part rounded once to the cent.</param>
/// <param name="MrrGrowthPercent">Change against the end of last month with BOTH months converted at this same rate,
/// so it shows subscriptions changing, not the exchange rate moving. Null when last month was 0.</param>
/// <param name="PayingStudios">Euro and lek paying studios together (the ARPA denominator).</param>
/// <param name="Rate">Lek per one euro.</param>
/// <param name="RateDate">The date the Bank of Albania states for the rate, "yyyy-MM-dd".</param>
/// <param name="RateSource">For example "BoA-Fix".</param>
/// <param name="RateIsStale">True when the rate is more than 7 calendar days old (Europe/Tirane).</param>
/// <param name="LekTotalMrr">RUN8 Phase 7, the dashboard's headline: lek MRR + euro MRR × rate, the euro part rounded
/// once to two places. The same rate and date as <paramref name="Mrr"/>.</param>
/// <param name="LekTotalMrrGrowthPercent">Change against the end of last month, both months at this same rate.</param>
public record EuroTotalRevenueResponse(
    decimal Mrr,
    double? MrrGrowthPercent,
    int PayingStudios,
    decimal Rate,
    string RateDate,
    string RateSource,
    bool RateIsStale,
    decimal LekTotalMrr = 0m,
    double? LekTotalMrrGrowthPercent = null);
