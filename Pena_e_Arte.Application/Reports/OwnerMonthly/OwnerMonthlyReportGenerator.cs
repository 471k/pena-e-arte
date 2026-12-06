using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Reports.OwnerMonthly;

public sealed record OwnerMonthlyRunResult(int Created, int Overwritten, int Unchanged, int Emailed, int EmailSkipped, int EmailFailed);

/// <summary>
/// W6: stores each active studio's summary for one month, then emails the owner. The monthly job runs it with
/// <c>overwrite: false</c>, so a retried or repeated run leaves stored months (and sent emails) alone; an admin
/// re-run passes <c>overwrite: true</c> and recomputes without emailing again. Studios are read without a tenant
/// (the studios table has no tenant filter); each studio's own rows are read with the tenant set to that studio, so
/// nothing here bypasses a query filter.
/// </summary>
public class OwnerMonthlyReportGenerator(
    IAppDbContext db,
    ICurrentTenant tenant,
    INotificationService notifications,
    INotificationPreferenceService prefs,
    IAppSettings appSettings,
    TimeProvider time,
    ILogger<OwnerMonthlyReportGenerator> logger)
{
    /// <summary>The job's clock: it runs at 08:00 on the 1st in this zone and reports the month before.</summary>
    public const string JobTimeZone = "Europe/Tirane";

    public static DateOnly PreviousMonth(DateTime utcNow)
    {
        DateTime local = TimezoneUtils.ToStudioLocalForRules(utcNow, JobTimeZone);
        return new DateOnly(local.Year, local.Month, 1).AddMonths(-1);
    }

    public async Task<OwnerMonthlyRunResult> RunAsync(DateOnly month, bool overwrite, CancellationToken ct)
    {
        DateTime now = time.GetUtcNow().UtcDateTime;
        List<Studio> studios = await db.Studios
            .AsNoTracking()
            .Where(s => s.IsActive && s.ClosedAt == null)
            .OrderBy(s => s.CreatedAt)
            .ToListAsync(ct);

        int created = 0, overwritten = 0, unchanged = 0, summariesSent = 0, summariesSkipped = 0, summariesFailed = 0;
        foreach (Studio studio in studios)
        {
            (DateTime _, DateTime end) = OwnerMonthlyReportCalculator.MonthWindow(month, studio.Timezone);
            if (studio.CreatedAt >= end)
                continue;

            try
            {
                tenant.SetTenant(studio.Id);
                OwnerMonthlyReport? report = await db.OwnerMonthlyReports.FirstOrDefaultAsync(r => r.Month == month, ct);
                if (report is not null && !overwrite)
                {
                    unchanged++;
                    continue;
                }

                OwnerMonthlyFigures figures = await OwnerMonthlyReportCalculator.ComputeAsync(db, studio, month, ct);
                bool isNew = report is null;
                report ??= new OwnerMonthlyReport { StudioId = studio.Id, Month = month };
                report.DepositsKeptCount = figures.DepositsKeptCount;
                report.DepositsKeptAmount = figures.DepositsKeptAmount;
                report.Currency = figures.Currency;
                report.DepositsOtherCurrencyCount = figures.DepositsOtherCurrencyCount;
                report.AfterHoursBookingsCount = figures.AfterHoursBookingsCount;
                report.RemindersSentSms = figures.RemindersSentSms;
                report.RemindersSentEmail = figures.RemindersSentEmail;
                report.GeneratedAt = now;
                report.UpdatedAt = now;
                if (isNew)
                {
                    db.OwnerMonthlyReports.Add(report);
                    created++;
                }
                else
                {
                    overwritten++;
                }

                await db.SaveChangesAsync(ct);

                if (overwrite)
                    continue;

                // An all-zero email reads as a reproach: no appointment in the month, no email (the card still shows it).
                if (figures.AppointmentsInMonth == 0
                    || !await prefs.IsEnabledAsync(studio.Id, NotificationType.MonthlySummary, NotificationChannel.Email, ct))
                {
                    summariesSkipped++;
                    continue;
                }

                if (await SendAsync(studio, report, now, ct))
                    summariesSent++;
                else
                    summariesFailed++;
            }
            finally
            {
                tenant.ClearTenant();
            }
        }

        logger.LogInformation(
            "Owner monthly summaries for {Month}: {Created} created, {Overwritten} overwritten, {Unchanged} already stored, {Sent} sent by email, {Skipped} not sent (no activity or turned off), {Failed} failed to send",
            month.ToString("yyyy-MM"), created, overwritten, unchanged, summariesSent, summariesSkipped, summariesFailed);
        return new OwnerMonthlyRunResult(created, overwritten, unchanged, summariesSent, summariesSkipped, summariesFailed);
    }

    private async Task<bool> SendAsync(Studio studio, OwnerMonthlyReport report, DateTime now, CancellationToken ct)
    {
        string subject = OwnerMonthlyReportEmail.Subject(report.Month);
        string body = OwnerMonthlyReportEmail.Body(studio.Name, report, $"{appSettings.BaseUrl}/reports");
        bool success = true;
        try
        {
            await notifications.SendEmailAsync(studio.OwnerEmail, subject, body, ct);
            report.EmailedAt = now;
        }
        catch (Exception ex)
        {
            success = false;
            logger.LogWarning(ex, "Owner monthly summary email failed for studio {StudioId}", studio.Id);
        }

        db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = studio.Id,
            RecipientId = studio.Id,
            RecipientType = NotificationRecipientType.Studio,
            Channel = NotificationChannel.Email,
            Subject = subject,
            Body = body,
            SentAt = now,
            IsSuccess = success,
        });
        await db.SaveChangesAsync(ct);
        return success;
    }
}
