namespace Pena_e_Arte.Contracts.Requests;

/// <summary>W1 S4b: the bank transfer's own reference (max 64), never an account number.</summary>
public record MarkRefundPaidRequest(string Reference);
