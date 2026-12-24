using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Feedback;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Emails the other side of a support request that a reply is waiting: the requester when the TattooOS team wrote, the
/// team when the requester wrote. At most one email for each request and direction in <see cref="Window"/>. A reply inside
/// that time waits for its end, and is then left out if an email sent since covers it, or the other side has answered
/// already. So two quick replies make one or two emails, never none.
/// The time of the last email is claimed with one UPDATE, so two workers can't both send; a failed send gives the claim
/// back and throws, and Hangfire tries again.
/// FeedbackReport and FeedbackMessage have no tenant filter (docs/claude/architecture.md, Support Escalation); both are
/// read by id.
/// </summary>
[AutomaticRetry(Attempts = MaxRetries)]
public class SupportReplyEmailJob(
    AppDbContext db,
    INotificationService notifications,
    IIdentityService identity,
    IAppSettings appSettings,
    IJobScheduler jobs,
    TimeProvider clock,
    ILogger<SupportReplyEmailJob> logger)
{
    public const int MaxRetries = 3;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private const string TeamRole = "admin";

    public async Task SendAsync(Guid feedbackMessageId, CancellationToken ct = default)
    {
        string outcome = await RunAsync(feedbackMessageId, ct);
        logger.LogInformation("SupportReplyEmailJob {FeedbackMessageId}: {Outcome}", feedbackMessageId, outcome);
    }

    private async Task<string> RunAsync(Guid feedbackMessageId, CancellationToken ct)
    {
        FeedbackMessage? message = await db.FeedbackMessages
            .AsNoTracking()
            .FirstOrDefaultAsync(m => m.Id == feedbackMessageId, ct);
        if (message is null) return "skipped, the message is gone";

        FeedbackReport? report = await db.FeedbackReports
            .AsNoTracking()
            .FirstOrDefaultAsync(r => r.Id == message.FeedbackReportId, ct);
        if (report is null) return "skipped, the request is gone";

        bool fromTeam = string.Equals(message.AuthorRole, TeamRole, StringComparison.OrdinalIgnoreCase);
        bool answered = await db.FeedbackMessages.AnyAsync(
            m => m.FeedbackReportId == report.Id && m.CreatedAt > message.CreatedAt
                 && (m.AuthorRole == TeamRole) != fromTeam, ct);
        if (answered) return "skipped, already answered";

        string? to = fromTeam
            ? await identity.GetUserEmailAsync(report.SubmitterUserId, ct)
            : PlatformContacts.SupportEmail;
        if (string.IsNullOrEmpty(to)) return "skipped, no address for the requester";

        string sentAtColumn = fromTeam ? nameof(FeedbackReport.RequesterEmailedAt) : nameof(FeedbackReport.SupportEmailedAt);
        DateTime? lastSentAt = fromTeam ? report.RequesterEmailedAt : report.SupportEmailedAt;
        DateTime now = clock.GetUtcNow().UtcDateTime;

        if (!await ClaimAsync(report.Id, sentAtColumn, message.CreatedAt, now, ct))
        {
            // Read again: another worker may have sent one since the report was loaded.
            lastSentAt = await db.FeedbackReports
                .Where(r => r.Id == report.Id)
                .Select(r => EF.Property<DateTime?>(r, sentAtColumn))
                .FirstOrDefaultAsync(ct);
            if (lastSentAt is null) return "skipped, the request is gone";
            if (lastSentAt >= message.CreatedAt) return "skipped, an email sent after this reply covers it";

            jobs.ScheduleSupportReplyEmail(
                message.Id, new DateTimeOffset(DateTime.SpecifyKind(lastSentAt.Value, DateTimeKind.Utc)) + Window);
            return "waits, the last email is under 10 minutes old";
        }

        SupportRequestEmail email = fromTeam
            ? SupportRequestEmails.ReplyToRequester(report.Id, appSettings.BaseUrl)
            : SupportRequestEmails.ReplyToTeam(report.Id, report.SubmitterRole, report.StudioName, appSettings.BaseUrl);
        try
        {
            await notifications.SendEmailAsync(to, email.Subject, email.Body, ct);
        }
        catch
        {
            await db.FeedbackReports
                .Where(r => r.Id == report.Id)
                .ExecuteUpdateAsync(
                    s => s.SetProperty(r => EF.Property<DateTime?>(r, sentAtColumn), lastSentAt), CancellationToken.None);
            throw;
        }

        return fromTeam ? "email sent to the requester" : "email sent to the team";
    }

    /// <summary>True for the one worker that may send now: no email yet, or the last one is older than both the window
    /// and this reply.</summary>
    private async Task<bool> ClaimAsync(
        Guid reportId, string sentAtColumn, DateTime messageCreatedAt, DateTime now, CancellationToken ct)
    {
        DateTime latestAllowed = now - Window;
        int claimed = await db.FeedbackReports
            .Where(r => r.Id == reportId
                        && (EF.Property<DateTime?>(r, sentAtColumn) == null
                            || (EF.Property<DateTime?>(r, sentAtColumn) <= latestAllowed
                                && EF.Property<DateTime?>(r, sentAtColumn) < messageCreatedAt)))
            .ExecuteUpdateAsync(s => s.SetProperty(r => EF.Property<DateTime?>(r, sentAtColumn), (DateTime?)now), ct);
        return claimed == 1;
    }
}
