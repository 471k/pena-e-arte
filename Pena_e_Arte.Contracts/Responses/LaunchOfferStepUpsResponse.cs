namespace Pena_e_Arte.Contracts.Responses;

/// <summary>#596 (d): one studio on the admin launch-offer step-up list (read-only). State is the enum name (Pending,
/// Notified, Scheduled, Moved, FellBack, Skipped); Interval is Monthly or Yearly. NoticeSentAt, EarliestMove and DueAt
/// are UTC; null until set. Outcome is a short code, never a POK message.</summary>
public record LaunchOfferStepUpListItemResponse(
    Guid Id,
    Guid StudioId,
    string StudioName,
    string PlanName,
    string Interval,
    string State,
    DateTime? NoticeSentAt,
    DateTime? EarliestMove,
    DateTime? DueAt,
    decimal StandardAmount,
    string Currency,
    string? Outcome);

public record LaunchOfferStepUpsResponse(IReadOnlyList<LaunchOfferStepUpListItemResponse> Items, int TotalCount, int Page, int PageSize);
