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
    string? FailureReason = null,
    // CMP3: emails whose outcome is unknown (the run stopped between claiming and sending them); never sent again.
    int UnknownCount = 0);

/// <summary>
/// GET /api/v1/campaigns/usage (CMP1): campaign emails this calendar month (UTC) against the plan's allowance.
/// <see cref="Limit"/> is always a number (CMP3: a plan without a cap allows 0, there is no "unlimited").
/// <see cref="Used"/> counts emails sent this month plus those of a campaign that is sending now.
/// </summary>
public record CampaignEmailUsageResponse(int Limit, int Used, int Remaining);
