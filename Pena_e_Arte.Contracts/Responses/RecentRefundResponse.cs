namespace Pena_e_Arte.Contracts.Responses;

/// <summary>One yearly-cancellation refund on the admin studio page. Currency is the refund's own (never assumed).
/// UpdatedAt is when the row last changed, which for a Failed refund is when it failed. HLP2 (RUN6) removed
/// InvoiceReference and ReachedStripe, always "" and false since W9-COL.</summary>
public record RecentRefundResponse(
    decimal Amount,
    string Currency,
    string Status,
    DateTime CreatedAt,
    DateTime? UpdatedAt,
    string? FailureReason);
