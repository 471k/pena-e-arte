namespace Pena_e_Arte.Contracts.Responses;

public record MonthlyRevenuePoint(string Month, decimal Revenue);

public record ArtistRevenuePoint(Guid ArtistId, string ArtistName, decimal Revenue);

/// <param name="PeriodTotal">What the studio kept in the from/to period, in <paramref name="Currency"/>: the same
/// payments as <paramref name="PerArtist"/> (retained amount, studio currency only) plus those on appointments with
/// no artist, which <paramref name="PerArtist"/> can't show. The owner's dashboard reads it (OWNER-DASHBOARD, 21 Dec 2026).</param>
/// <param name="PeriodPaymentCount">How many of those payments kept money (a fully refunded one kept none).</param>
public record RevenueSummaryResponse(
    List<MonthlyRevenuePoint> MonthlyTrend,
    List<ArtistRevenuePoint> PerArtist,
    string Currency = "",
    int ExcludedOtherCurrencyCount = 0,
    decimal PeriodTotal = 0,
    int PeriodPaymentCount = 0);
