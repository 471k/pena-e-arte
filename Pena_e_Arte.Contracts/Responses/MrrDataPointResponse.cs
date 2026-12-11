namespace Pena_e_Arte.Contracts.Responses;

/// <summary>One point on the MRR trend. <paramref name="Mrr"/> is the euro figure (subscriptions billed in EUR).
/// IsEstimated is true when the month predates the revenue ledger and was reconstructed from current subscription
/// state; false when it was read from recorded ledger history.
/// <para><paramref name="MrrLek"/> (B9, 8 Dec 2026) is the lek figure, in lek, never converted.
/// <paramref name="IsLekEstimated"/> (MRR2, 11 Dec 2026) says the same about it as <paramref name="IsEstimated"/> does
/// about the euro one: lek has been recorded for a shorter time.</para></summary>
public record MrrDataPointResponse(
    string Month, decimal Mrr, bool IsEstimated, decimal MrrLek = 0m, bool IsLekEstimated = true);
