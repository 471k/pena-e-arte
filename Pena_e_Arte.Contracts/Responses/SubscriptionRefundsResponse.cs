namespace Pena_e_Arte.Contracts.Responses;

/// <summary>W1 S4b: one refund on the admin Refunds list (To pay / Paid). DueBy = CreatedAt + 14 days (Terms §8(f)).
/// Method and Status are enum names; Rule too (YearlyFormula, AdminFull, AdminNone).</summary>
public record SubscriptionRefundListItemResponse(
    Guid Id,
    Guid StudioId,
    string StudioName,
    decimal Amount,
    string Currency,
    string Rule,
    string Method,
    string Status,
    DateTime CreatedAt,
    DateTime DueBy,
    DateTime? PaidAt,
    string? TransferReference);

public record SubscriptionRefundsResponse(IReadOnlyList<SubscriptionRefundListItemResponse> Items, int TotalCount);
