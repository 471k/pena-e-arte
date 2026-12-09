namespace Pena_e_Arte.Contracts.Responses;

public record CampaignResponse(
    Guid Id,
    string Subject,
    string BodyHtml,
    string Audience,
    string Status,
    int? NoRecentVisitDays,
    IReadOnlyList<Guid> CustomClientIds,
    DateTime? SentAt,
    int RecipientCount,
    int DeliveredCount,
    DateTime CreatedAt,
    // CMP1: why a Failed campaign was not sent (the monthly campaign-email allowance); null otherwise.
    string? FailureReason = null);

/// <summary>
/// GET /api/v1/campaigns/usage (CMP1): campaign emails this calendar month (UTC) against the plan's allowance.
/// <see cref="Limit"/> null = no monthly limit on this plan, and then <see cref="Remaining"/> is null too.
/// <see cref="Used"/> counts emails sent this month plus those of a campaign that is sending now.
/// </summary>
public record CampaignEmailUsageResponse(int? Limit, int Used, int? Remaining);
