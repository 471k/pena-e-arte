namespace Pena_e_Arte.Contracts.Responses;

/// <summary>One point on the MRR trend. <paramref name="Mrr"/> is the euro figure (subscriptions billed in EUR).
/// IsEstimated is true when the month predates the revenue ledger and was reconstructed from current subscription
/// state; false when it was read from recorded ledger history.
/// <para><paramref name="MrrLek"/> (B9, 8 Dec 2026) is the lek figure, in lek, never converted. The ledger records
/// euro amounts only, so the lek figure is ALWAYS reconstructed from current subscription state, whatever
/// <paramref name="IsEstimated"/> says about the euro one.</para></summary>
public record MrrDataPointResponse(string Month, decimal Mrr, bool IsEstimated, decimal MrrLek = 0m);
