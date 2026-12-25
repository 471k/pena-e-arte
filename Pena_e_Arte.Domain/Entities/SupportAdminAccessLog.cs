namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// An admin read the text of the chat behind a support request (SUPPORT-ASSISTANT, D11). The person who sent the request
/// sees the day in it. It hangs on the request and not on the chat, which is gone after seven days, and goes with the request.
/// </summary>
public class SupportAdminAccessLog
{
    public const int MinReasonLength = 10;
    public const int MaxReasonLength = 500;

    private SupportAdminAccessLog() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid FeedbackReportId { get; private set; }
    public Guid AdminUserId { get; private set; }

    /// <summary>Why, in the admin's words. Free text: never logged, and never in the audit log.</summary>
    public string Reason { get; private set; } = string.Empty;
    public DateTime ReadAt { get; private set; }

    public static SupportAdminAccessLog Create(Guid feedbackReportId, Guid adminUserId, string reason, DateTime readAt) =>
        new() { FeedbackReportId = feedbackReportId, AdminUserId = adminUserId, Reason = reason.Trim(), ReadAt = readAt };
}
