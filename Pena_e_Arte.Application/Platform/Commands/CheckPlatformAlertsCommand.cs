using System.Net;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Notifications.Queries;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Invoices;
using Pena_e_Arte.Domain.Constants;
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
/// <item><b>Invoices to issue</b> (RUN17 D5): one email when items to invoice become due (each item once, marked on its
/// <see cref="FiscalInvoiceRecord.DueNoticeSentAt"/>), and once a Tirana day from <see cref="InvoiceDailyHourTirane"/>:00 a
/// line with the items overdue or due within 24 hours. Studio names, counts and times only: never a buyer's name, NIPT,
/// personal number or address. A test studio's items are not needed by default, so they never remind.</item>
/// <item><b>Unpaid cash plans</b> (CASH-PLANS, 23 Dec 2026): at most once a Tirana day, from
/// <see cref="InvoiceDailyHourTirane"/>:00, when a plan paid in cash or by bank transfer became unpaid since the last one,
/// or moves to Free tomorrow, or its first email to the owner couldn't be sent (every day while that lasts, because its
/// seven days don't start before). Studio names, plans and dates only.</item>
/// </list>
/// "Sent" is the admin notice row itself (<see cref="NotificationLog"/>, RecipientType Admin, its <see cref="Kind"/>):
/// the row the bell shows is also the record that the reminder went out, so no table was added. It is written whether
/// or not an email got through, so a failed email never repeats the reminder; the bell still shows it.
/// </summary>
public record CheckPlatformAlertsCommand : IRequest<PlatformAlertsRun>;

/// <summary>What one run sent, for the job's log line and the tests.</summary>
public record PlatformAlertsRun(
    bool FirstPaying, bool TenPaying, bool SendVolume, int PayingStudios, int SentToday,
    int NewInvoiceItems = 0, bool InvoiceDaily = false, bool CashUnpaid = false);

/// <summary>
/// Studios that are never counted as paying (Phase 11): Phi's own test studio, which has had a real, succeeded charge
/// since 11 Dec 2026 (SMK1), the Meta app reviewer's studio (RUN17), and the seeded demo studios (ids starting "bbbb",
/// <c>DataSeeder</c>). There was no flag for this; the same rule the read-only production counts use. RUN17 (D6): their
/// items to invoice are "Not needed" unless the admin says otherwise.
/// </summary>
public static class PlatformTestStudios
{
    /// <summary>Phi's test studio ("ali-kreku"), used for the go-live and SMK1 tests in production.</summary>
    public static readonly Guid PhisTestStudioId = new("09aa7d0c-482e-4cc2-a462-287cb9b744bb");

    /// <summary>The studio made for Meta's app review (Instagram Connect), in production.</summary>
    public static readonly Guid MetaReviewerStudioId = new("d97e718d-7102-4153-a7f4-6637851da832");

    public static bool IsTest(Guid studioId) =>
        studioId == PhisTestStudioId || studioId == MetaReviewerStudioId
        || studioId.ToString("D").StartsWith("bbbb", StringComparison.Ordinal);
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
    public const string SendVolumeKind = "platform-alert-volume-70";
    public const string InvoiceNewKind = "platform-alert-invoice-new";
    public const string InvoiceDailyKind = "platform-alert-invoices-daily";
    public const string CashUnpaidKind = "platform-alert-cash-unpaid";

    /// <summary>The daily lines (invoices, unpaid cash plans) wait until 08:00 in Tirana, not the first minutes after midnight.</summary>
    public const int InvoiceDailyHourTirane = 8;
    public const string InvoiceAction = "Issue each on SelfCare within 72 hours of the payment, then record its NIVF on Invoices to issue.";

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
        int sentToday = await db.NotificationLogs.IgnoreQueryFilters()
            .CountAsync(n => n.DeletedAt == null && n.Channel == NotificationChannel.Email && n.IsSuccess
                             && n.SentAt >= dayStart, ct);
        bool sendVolume = false;
        if (sentToday >= EmailVolumeThreshold && !await AlreadySentAsync(SendVolumeKind, dayStart, ct))
        {
            await SendAsync(SendVolumeKind, Guid.Empty, recipientId: null, EmailVolumeSubject, [EmailVolumeText], now, ct);
            sendVolume = true;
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

        (int newInvoiceItems, bool invoiceDaily) = await RemindInvoicesAsync(now, ct);
        bool cashUnpaid = await RemindUnpaidCashPlansAsync(now, ct);

        return new PlatformAlertsRun(
            firstPaying, tenPaying, sendVolume, payers.Count, sentToday, newInvoiceItems, invoiceDaily, cashUnpaid);
    }

    /// <summary>CASH-PLANS: tells the admin before a studio loses its plan. Returns whether the alert went.</summary>
    private async Task<bool> RemindUnpaidCashPlansAsync(DateTime now, CancellationToken ct)
    {
        if (InvoiceDeadlines.ToTirane(now).Hour < InvoiceDailyHourTirane
            || await AlreadySentAsync(CashUnpaidKind, InvoiceDeadlines.TiraneDayStartUtc(now), ct))
            return false;

        // Subscription and Studio carry no tenant filter.
        List<Subscription> unpaid = (await db.Subscriptions.AsNoTracking()
                .WhereUnpaidCashPlanMovesToFree(db, now)
                .Include(s => s.Studio)
                .Include(s => s.Plan)
                .OrderBy(s => s.CurrentPeriodEnd)
                .ToListAsync(ct))
            .Where(s => !PlatformTestStudios.IsTest(s.StudioId))
            .ToList();
        if (unpaid.Count == 0)
            return false;

        // IgnoreQueryFilters approved: usage #62 (platform-wide reads for the admin reminders). See architecture.md.
        DateTime? lastAlert = await db.NotificationLogs.IgnoreQueryFilters()
            .Where(n => n.RecipientType == NotificationRecipientType.Admin && n.Kind == CashUnpaidKind)
            .MaxAsync(n => n.SentAt, ct);

        // The owner's first email failed and hasn't gone out since.
        List<Guid> untold = unpaid.Where(s => UnpaidCashPlan.NoticeAcceptedAt(s, now) is null).Select(s => s.StudioId).ToList();
        DateTime oldestEnd = unpaid[0].CurrentPeriodEnd;
        HashSet<Guid> emailFailed = untold.Count == 0
            ? []
            : (await db.NotificationLogs.IgnoreQueryFilters()
                .Where(n => n.DeletedAt == null && untold.Contains(n.StudioId) && n.Kind == NotificationKinds.CashPlanEnded
                            && !n.IsSuccess && n.SentAt >= oldestEnd)
                .Select(n => n.StudioId).Distinct().ToListAsync(ct)).ToHashSet();

        DateOnly tomorrow = InvoiceDeadlines.TiraneDate(now).AddDays(1);
        List<Subscription> named = unpaid
            .Where(s => lastAlert is null || s.CurrentPeriodEnd > lastAlert
                || InvoiceDeadlines.TiraneDate(UnpaidCashPlan.MovesToFreeOn(s, now)) <= tomorrow
                || emailFailed.Contains(s.StudioId))
            .ToList();
        if (named.Count == 0)
            return false;

        string subject = named.Count == 1
            ? $"Unpaid plan: {StudioName(named[0].Studio.Name)}"
            : $"{named.Count} unpaid plans (cash or bank transfer)";
        List<string> lines = named.Select(s => UnpaidLine(s, emailFailed.Contains(s.StudioId), now)).ToList();
        await SendAsync(CashUnpaidKind, named.Count == 1 ? named[0].StudioId : Guid.Empty, recipientId: null, subject, lines, now, ct);
        return true;
    }

    private static string UnpaidLine(Subscription subscription, bool emailFailed, DateTime now)
    {
        string plan = subscription.Plan?.Name ?? "a paid plan";
        string what = $"{StudioName(subscription.Studio.Name)}: the month paid on {plan} ended on {TiraneDay(subscription.CurrentPeriodEnd)}. ";
        return what + (emailFailed
            ? $"The email to the owner couldn't be sent, so it stays on {plan} until one goes out. Contact the owner, and record the payment if there is one."
            : $"Record the payment, or it moves to Free on {TiraneDay(UnpaidCashPlan.MovesToFreeOn(subscription, now))}.");
    }

    private static string TiraneDay(DateTime utc) =>
        InvoiceDeadlines.ToTirane(utc).ToString("d MMMM yyyy", System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>RUN17 (D5): the invoice reminders. Returns how many items were announced and whether the daily line went.</summary>
    private async Task<(int NewItems, bool Daily)> RemindInvoicesAsync(DateTime now, CancellationToken ct)
    {
        List<InvoiceItem> open = await InvoiceItemsLoader.LoadAsync(db, now, null, null, openOnly: true, ct);

        List<InvoiceItem> fresh = open.Where(i => i.Record?.DueNoticeSentAt is null).ToList();
        if (fresh.Count > 0)
        {
            // Mark each item announced; the save in SendAsync stores these with the notice row.
            List<Guid> freshIds = fresh.Select(i => i.SourceId).ToList();
            Dictionary<Guid, FiscalInvoiceRecord> tracked = await db.FiscalInvoiceRecords
                .Where(r => freshIds.Contains(r.SourceId)).ToDictionaryAsync(r => r.SourceId, ct);
            foreach (InvoiceItem item in fresh)
            {
                if (!tracked.TryGetValue(item.SourceId, out FiscalInvoiceRecord? record))
                {
                    record = new FiscalInvoiceRecord { SourceKind = item.Kind, SourceId = item.SourceId, StudioId = item.StudioId, CreatedAt = now };
                    db.FiscalInvoiceRecords.Add(record);
                }

                record.DueNoticeSentAt = now;
                record.UpdatedAt = now;
            }

            string subject = fresh.Count == 1
                ? $"New invoice to issue: {StudioLabel(fresh[0])}"
                : $"{fresh.Count} new invoices to issue";
            List<string> lines = fresh
                .Select(i => $"{KindLabel(i)} for {StudioLabel(i)}: received {TiraneTime(i.ReceivedAt)}, due by {TiraneTime(i.DueBy)} (Tirana time).")
                .Append(InvoiceAction)
                .ToList();
            await SendAsync(InvoiceNewKind, fresh.Count == 1 ? fresh[0].StudioId : Guid.Empty, recipientId: null, subject, lines, now, ct);
        }

        List<InvoiceItem> urgent = open
            .Where(i => i.Status == InvoiceItemStatus.Overdue || i.DueBy - now <= InvoiceDeadlines.DueSoonWindow)
            .ToList();
        bool daily = false;
        if (urgent.Count > 0
            && InvoiceDeadlines.ToTirane(now).Hour >= InvoiceDailyHourTirane
            && !await AlreadySentAsync(InvoiceDailyKind, InvoiceDeadlines.TiraneDayStartUtc(now), ct))
        {
            int overdue = urgent.Count(i => i.Status == InvoiceItemStatus.Overdue);
            int dueSoon = urgent.Count - overdue;
            string subject = $"Invoices to issue: {overdue} overdue, {dueSoon} due within 24 hours";
            List<string> lines =
            [
                subject + ".",
                "Studios: " + string.Join(", ", urgent.Select(StudioLabel).Distinct(StringComparer.Ordinal)) + ".",
                InvoiceAction,
            ];
            await SendAsync(InvoiceDailyKind, Guid.Empty, recipientId: null, subject, lines, now, ct);
            daily = true;
        }

        return (fresh.Count, daily);
    }

    private static string StudioLabel(InvoiceItem item) => StudioName(item.StudioName);

    private static string StudioName(string? name) => string.IsNullOrWhiteSpace(name) ? "a studio" : name;

    /// <summary>RUN18 add-on (D2): a manual activation says how it was paid; a cash one says its invoice is due now.</summary>
    internal static string KindLabel(InvoiceItem item) => item.Kind switch
    {
        FiscalInvoiceSourceKind.Refund => "Corrective invoice (refund)",
        FiscalInvoiceSourceKind.ManualActivation => item.PaymentMethod switch
        {
            ManualPaymentMethod.Cash => "Cash invoice (issue now, at the moment of payment)",
            ManualPaymentMethod.BankTransfer => "Manual activation paid by bank transfer",
            _ => "Manual activation (cash or transfer, not recorded)",
        },
        _ => "Card payment",
    };

    private static string TiraneTime(DateTime utc) =>
        InvoiceDeadlines.ToTirane(utc).ToString("d MMM yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture);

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
