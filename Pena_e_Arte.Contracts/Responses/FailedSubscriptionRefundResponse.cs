namespace Pena_e_Arte.Contracts.Responses;

/// <summary>A yearly-cancellation refund that failed, on the platform-wide list (slice 8 phase 3, D07): what failed
/// (amount, currency, rule), when, for which studio, and why. Every such row is Stripe-era history (no new ones since
/// W9); HLP2 (RUN6) removed InvoiceReference and ReachedStripe, always "" and false since W9-COL.</summary>
public record FailedSubscriptionRefundResponse(
    Guid Id,
    Guid StudioId,
    string StudioName,
    decimal Amount,
    string Currency,
    string Rule,
    DateTime CreatedAt,
    DateTime FailedAt,
    string? FailureReason);

/// <summary>The newest failed refunds and how many there are in all, so a capped list says it is capped.</summary>
public record FailedSubscriptionRefundsResponse(List<FailedSubscriptionRefundResponse> Items, int TotalCount);
