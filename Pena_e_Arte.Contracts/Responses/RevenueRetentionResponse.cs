namespace Pena_e_Arte.Contracts.Responses;

/// <summary>Gross/net revenue retention for the last COMPLETED calendar month, as fractions
/// (0.95 = 95%). <paramref name="PeriodStart"/> is the first instant (UTC) of that month so the UI
/// can name it. Null rates when there was no MRR at the start of that month to retain.
/// <para>MRR2 (11 Dec 2026): euro and lek customers together, in euros. <paramref name="LekRate"/> (lek per euro) and
/// <paramref name="LekRateDate"/> (yyyy-MM-dd) are the Bank of Albania rate lek was converted at, null when no lek was.
/// <paramref name="RateMissing"/>: there is lek and no usable rate, so there are no percentages.</para></summary>
public record RevenueRetentionResponse(
    double? GrossRevenueRetention, double? NetRevenueRetention, decimal StartMrr, DateTime PeriodStart,
    decimal? LekRate = null, string? LekRateDate = null, bool LekRateIsStale = false, bool RateMissing = false);
