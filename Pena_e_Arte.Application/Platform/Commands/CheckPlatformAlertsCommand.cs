using System.Net;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Notifications.Queries;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Commands;

/// <summary>
/// RUN8 Phase 11 (Phi, 10 Dec 2026: "remind me"): the platform-admin reminders, on the same bell and admin email as
/// "New studio registered" (<c>SendStudioRegisteredNotificationCommand</c>). Run every few minutes by
/// <c>PlatformAlertsJob</c>.
/// <list type="bullet">
/// <item><b>First paying studio</b>: the first succeeded POK subscription charge on a studio that isn't a test studio.
/// Once, ever.</item>
/// <item><b>10 paying studios</b>: ten such studios. Once, ever.</item>
/// <item><b>Email volume</b>: the app's successful outgoing emails in one UTC day reach <see cref="EmailVolumeThreshold"/>
/// of Resend's 100-a-day free limit. At most once a UTC day. The email goes out first, while there's quota left.</item>
/// </list>
/// "Sent" is the admin notice row itself (<see cref="NotificationLog"/>, RecipientType Admin, its <see cref="Kind"/>):
/// the row the bell shows is also the record that the reminder went out, so no table was added. It is written whether
/// or not an email got through, so a failed email never repeats the reminder; the bell still shows it.
/// </summary>
public record CheckPlatformAlertsCommand : IRequest<PlatformAlertsRun>;

/// <summary>What one run sent, for the job's log line and the tests.</summary>
public record PlatformAlertsRun(bool FirstPaying, bool TenPaying, bool EmailVolume, int PayingStudios, int EmailsToday);

/// <summary>
/// Studios that are never counted as paying (Phase 11): Phi's own test studio, which has had a real, succeeded charge
/// since 11 Dec 2026 (SMK1), and the seeded demo studios (ids starting "bbbb", <c>DataSeeder</c>). There was no flag for
/// this; the same rule the read-only production counts use.
/// </summary>
public static class PlatformTestStudios
{
    /// <summary>Phi's test studio ("ali-kreku"), used for the go-live and SMK1 tests in production.</summary>
    public static readonly Guid PhisTestStudioId = new("09aa7d0c-482e-4cc2-a462-287cb9b744bb");

    public static bool IsTest(Guid studioId) =>
        studioId == PhisTestStudioId || studioId.ToString("D").StartsWith("bbbb", StringComparison.Ordinal);
}

public class CheckPlatformAlertsHandler(
    IAppDbContext db,
    INotificationService notifications,
    IIdentityService identity,
    IRealtimeNotifier realtime,
    TimeProvider clock,
    ILogger<CheckPlatformAlertsHandler> logger)
    : IRequestHandler<CheckPlatformAlertsCommand, PlatformAlertsRun>
{
    public const string FirstPayingKind = "platform-alert-first-paying";
    public const string TenPayingKind = "platform-alert-10-paying";
    public const string EmailVolumeKind = "platform-alert-email-70";

    public const int TenPayingStudios = 10;
    public const int EmailVolumeThreshold = 70;

    public const string FirstPayingText =
        "First paying studio: switch on the database standby and raise the spend alert to about $90";
    public const string TenPayingText =
        "10 paying studios: upgrade Resend to Pro ($20 a month, no daily limit), as you asked on 10 Dec";
    public const string TenPayingPb6Text =
        "Build the deposit fee/net and refund history (PB6) before about 10 studios connect POK.";
    public const string EmailVolumeSubject = "Today's emails reached 70 of Resend's 100-a-day free limit.";
    public const string EmailVolumeText =
        "Today's emails reached 70 of Resend's 100-a-day free limit. At 100, every studio's booking emails stop until " +
        "tomorrow. Upgrade Resend to Pro.";

    public async Task<PlatformAlertsRun> Handle(CheckPlatformAlertsCommand command, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime dayStart = now.Date;

        // The email volume first: it is the one that runs out.
        // IgnoreQueryFilters approved: usage #62, platform-wide counts for the admin reminders. See architecture.md.
        int emailsToday = await db.NotificationLogs.IgnoreQueryFilters()
            .CountAsync(n => n.DeletedAt == null && n.Channel == NotificationChannel.Email && n.IsSuccess
                             && n.SentAt >= dayStart, ct);
        bool emailVolume = false;
        if (emailsToday >= EmailVolumeThreshold && !await AlreadySentAsync(EmailVolumeKind, dayStart, ct))
        {
            await SendAsync(EmailVolumeKind, Guid.Empty, recipientId: null, EmailVolumeSubject, [EmailVolumeText], now, ct);
            emailVolume = true;
        }

        // Paying studios: a succeeded POK subscription charge (an amount above zero), in the order they first paid.
        List<FirstCharge> firstCharges = await db.SubscriptionInvoicePayments
            .Where(p => p.PokChargeId != null && p.AmountPaid > 0m)
            .GroupBy(p => p.StudioId)
            .Select(g => new FirstCharge(g.Key, g.Min(p => p.PaidAt)))
            .ToListAsync(ct);
        List<Guid> payers = firstCharges
            .Where(c => !PlatformTestStudios.IsTest(c.StudioId))
            .OrderBy(c => c.FirstPaidAt)
            .Select(c => c.StudioId)
            .ToList();

        bool firstPaying = false;
        if (payers.Count >= 1 && !await AlreadySentAsync(FirstPayingKind, since: null, ct))
        {
            await SendAsync(FirstPayingKind, payers[0], payers[0], FirstPayingText, [FirstPayingText], now, ct);
            firstPaying = true;
        }

        bool tenPaying = false;
        if (payers.Count >= TenPayingStudios && !await AlreadySentAsync(TenPayingKind, since: null, ct))
        {
            Guid tenth = payers[TenPayingStudios - 1];
            await SendAsync(TenPayingKind, tenth, tenth, TenPayingText, [TenPayingText, TenPayingPb6Text], now, ct);
            tenPaying = true;
        }

        return new PlatformAlertsRun(firstPaying, tenPaying, emailVolume, payers.Count, emailsToday);
    }

    private sealed record FirstCharge(Guid StudioId, DateTime FirstPaidAt);

    private Task<bool> AlreadySentAsync(string kind, DateTime? since, CancellationToken ct) =>
        // IgnoreQueryFilters approved: usage #62 (the admin notice rows carry no one studio's scope).
        db.NotificationLogs.IgnoreQueryFilters()
            .AnyAsync(n => n.RecipientType == NotificationRecipientType.Admin && n.Kind == kind
                           && (since == null || n.SentAt >= since), ct);

    /// <summary>Emails every admin first (while there is quota), then writes the one notice row the bell shows and pushes
    /// it live. Ids only in the logs.</summary>
    private async Task SendAsync(
        string kind, Guid studioId, Guid? recipientId, string subject, IReadOnlyList<string> lines, DateTime now,
        CancellationToken ct)
    {
        string body = "<html><body style=\"font-family:sans-serif;color:#222;max-width:600px;margin:auto\">"
                      + string.Concat(lines.Select(l => $"<p>{WebUtility.HtmlEncode(l)}</p>"))
                      + "</body></html>";

        IReadOnlyList<string> adminEmails = await identity.GetEmailsInRoleAsync("admin", ct);
        bool anySucceeded = false;
        foreach (string email in adminEmails)
        {
            try
            {
                await notifications.SendEmailAsync(email, subject, body, ct);
                anySucceeded = true;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogWarning(ex, "Platform alert {Kind}: an admin email failed", kind);
            }
        }

        NotificationLog log = new()
        {
            StudioId = studioId,
            RecipientId = recipientId,
            RecipientType = NotificationRecipientType.Admin,
            Channel = NotificationChannel.Email,
            Subject = subject,
            Body = body,
            SentAt = now,
            IsSuccess = anySucceeded,
            Kind = kind,
        };
        db.NotificationLogs.Add(log);
        await db.SaveChangesAsync(ct);

        await realtime.NotifyAdminsAsync("NotificationReceived", GetNotificationsHandler.Map(log), ct);
        logger.LogInformation("Platform alert {Kind} sent to {AdminCount} admin(s), email delivered {Delivered}",
            kind, adminEmails.Count, anySucceeded);
    }
}
