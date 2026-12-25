using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Platform;

/// <param name="Total">Every email of the platform, the policy notices included.</param>
/// <param name="PolicyNotices">The policy notices alone.</param>
public readonly record struct EmailsToday(int Total, int PolicyNotices);

/// <summary>
/// How many emails the whole platform has sent since 00:00 UTC, the day Resend's free plan counts in (100 a day). The
/// "70 of 100" reminder and the policy notice both read it, so each knows about the other's emails.
/// </summary>
public static class PlatformEmailVolume
{
    public static async Task<EmailsToday> CountTodayAsync(IAppDbContext db, DateTime nowUtc, CancellationToken ct)
    {
        DateTime dayStart = nowUtc.Date;

        // IgnoreQueryFilters approved: usage #71, one count over every studio. See architecture.md.
        int studioEmails = await db.NotificationLogs.IgnoreQueryFilters()
            .CountAsync(n => n.DeletedAt == null && n.Channel == NotificationChannel.Email && n.IsSuccess
                             && n.SentAt >= dayStart, ct);
        // A policy notice belongs to a person and not to a studio, so it has no NotificationLog row.
        int notices = await db.PolicyNoticeReceipts.CountAsync(r => r.EmailSentAt >= dayStart, ct);

        return new EmailsToday(studioEmails + notices, notices);
    }
}
