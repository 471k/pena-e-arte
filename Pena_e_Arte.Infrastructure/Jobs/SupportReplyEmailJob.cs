using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Feedback;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Emails the other side of a support request that a reply is waiting: the requester when its reader wrote (the TattooOS
/// team, or the studio's owner), the reader when the requester wrote. A visitor has no account to read it in, so each
/// answer goes to them as it is, one email each. For everyone else, at most one email for each request and direction in <see cref="Window"/>. A reply inside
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

        if (report.SubmitterUserId is not Guid requesterId) return await SendToVisitorAsync(report, message, ct);

        bool fromReader = message.AuthorUserId != requesterId;
        bool answered = await db.FeedbackMessages.AnyAsync(
            m => m.FeedbackReportId == report.Id && m.CreatedAt > message.CreatedAt
                 && (m.AuthorUserId != requesterId) != fromReader, ct);
        if (answered) return "skipped, already answered";

        // A studio has no tenant filter: it is the tenant.
        string? ownerAddress = report.RoutedTo == SupportRoute.StudioOwner
            ? await db.Studios.Where(s => s.Id == report.StudioId).Select(s => s.OwnerEmail).FirstOrDefaultAsync(ct)
            : null;
        bool readerIsTheOwner = !string.IsNullOrWhiteSpace(ownerAddress);
        string? to = fromReader
            ? await identity.GetUserEmailAsync(requesterId, ct)
            : readerIsTheOwner ? ownerAddress : PlatformContacts.SupportEmail;
        if (string.IsNullOrEmpty(to)) return "skipped, no address for the requester";

        string sentAtColumn = fromReader ? nameof(FeedbackReport.RequesterEmailedAt) : nameof(FeedbackReport.SupportEmailedAt);
        DateTime? lastSentAt = fromReader ? report.RequesterEmailedAt : report.SupportEmailedAt;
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

        SupportRequestEmail email = fromReader
            ? SupportRequestEmails.ReplyToRequester(report.Id, appSettings.BaseUrl)
            : readerIsTheOwner
            ? SupportRequestEmails.ReplyToOwner(report.Id, report.SubmitterRole, appSettings.BaseUrl)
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

        return fromReader ? "email sent to the requester" : readerIsTheOwner ? "email sent to the studio's owner" : "email sent to the team";
    }

    /// <summary>The answer itself, at once and every time: one that waits and is then "covered" by the next would be lost,
    /// because this email is the only place a visitor can read it.</summary>
    private async Task<string> SendToVisitorAsync(FeedbackReport report, FeedbackMessage message, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(report.GuestEmail)) return "skipped, no address for the requester";

        SupportRequestEmail email = SupportRequestEmails.ReplyToVisitor(report.Id, message.Body, appSettings.BaseUrl);
        await notifications.SendEmailAsync(report.GuestEmail, email.Subject, email.Body, ct);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        // It is sent. Noting when may not fail the job, or Hangfire would send it again.
        await db.FeedbackReports.Where(r => r.Id == report.Id)
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.RequesterEmailedAt, (DateTime?)now), CancellationToken.None);
        return "answer sent to the visitor";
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
