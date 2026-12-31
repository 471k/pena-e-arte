using Pena_e_Arte.Domain.Constants;
using System.Globalization;
using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Appointments;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Jobs;

public class AppointmentReminderJob(
    INotificationService notifications,
    AppDbContext db,
    IRealtimeNotifier realtime,
    ISmsAllowance smsAllowance,
    IAppSettings appSettings,
    IClientPreferenceLinkTokens preferenceLinks,
    IJobScheduler jobs,
    TimeProvider time,
    ILogger<AppointmentReminderJob> logger)
{
    public async Task SendReminderAsync(Guid appointmentId, string type, CancellationToken ct = default)
    {
        Appointment? appointment = await db.Appointments
            .IgnoreQueryFilters()
            .Include(a => a.Client)
            .FirstOrDefaultAsync(a => a.Id == appointmentId && a.DeletedAt == null, ct);

        if (appointment is null)
        {
            logger.LogWarning("Appointment {@AppointmentId} not found for reminder job", appointmentId);
            return;
        }

        if (appointment.Status == AppointmentStatus.Cancelled)
        {
            logger.LogInformation("Skipping reminder for cancelled appointment {@AppointmentId}", appointmentId);
            return;
        }

        // The words say how far away the appointment is, so they are only sent when that is true.
        DateTime nowUtc = time.GetUtcNow().UtcDateTime;
        ReminderTiming timing = AppointmentReminders.TimingOf(type, appointment.Date, nowUtc);
        if (timing != ReminderTiming.Due)
        {
            if (timing == ReminderTiming.TooEarly)
            {
                AppointmentReminders.PlanOne(jobs, appointment, type, nowUtc);
                await db.SaveChangesAsync(ct);
            }
            logger.LogInformation(
                "AppointmentReminderJob {AppointmentId}: {ReminderType} reminder not sent now ({ReminderTiming})",
                appointmentId, type, timing);
            return;
        }

        // appointment.Date is UTC; the client reads the studio's wall-clock time (was printed as UTC,
        // i.e. 1–2 h early for an Albanian studio, until 2026-10-21).
        string? timezone = await db.Studios
            .IgnoreQueryFilters()
            .Where(s => s.Id == appointment.StudioId)
            .Select(s => s.Timezone)
            .FirstOrDefaultAsync(ct);
        DateTime localDate = TimezoneUtils.ToStudioLocalForRules(appointment.Date, timezone);

        string timeLabel = type == AppointmentReminders.TwoDays ? "48 hours" : "24 hours";
        string subject = $"Appointment Reminder — {localDate.ToString("ddd, dd MMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture)}";
        // OPT2: the footer links to this client's email preferences at this studio, signed, account or not.
        string preferencesUrl = ClientPreferenceLinks.PageUrl(
            appSettings.BaseUrl, preferenceLinks.Issue(appointment.ClientId, appointment.StudioId));
        string emailBody = BuildEmailBody(appointment, localDate, timeLabel, preferencesUrl);

        List<NotificationLog> logs = [];

        // OPT1: the client may have turned this studio's automatic reminder emails off. The SMS below is not a
        // preference and follows exactly the same rules either way.
        bool emailOn = await ClientReminderEmails.IsOnAsync(
            db, appointment.Client.UserId, appointment.ClientId, appointment.StudioId, NotificationType.AppointmentReminder, ct);
        if (emailOn)
        {
            bool emailSuccess = await TrySendEmailAsync(appointment, subject, emailBody, ct);
            NotificationLog emailLog = BuildLog(appointment, NotificationChannel.Email, subject, emailBody, emailSuccess);
            db.NotificationLogs.Add(emailLog);
            logs.Add(emailLog);
        }
        else
        {
            logger.LogInformation(
                "AppointmentReminderJob {AppointmentId}: reminder email not sent, the client turned reminder emails off for studio {StudioId}",
                appointment.Id, appointment.StudioId);
        }

        // AlreadyEmailed stays true when the email was skipped above: over the SMS allowance the text is then
        // skipped as before, and no email goes in place of it either, since the client turned reminder emails off.
        if (appointment.Client.Phone is not null
            && await smsAllowance.CheckOrFallBackAsync(new SmsFallback(
                appointment.StudioId, "AppointmentReminder", AlreadyEmailed: true, appointment.Client.Email, subject, emailBody,
                appointment.ClientId, NotificationRecipientType.Client, appointment.Id), ct))
        {
            string smsBody = SmsTemplates.AppointmentReminder(timeLabel, localDate);
            bool smsSuccess = await TrySendSmsAsync(appointment, smsBody, ct);
            NotificationLog smsLog = BuildLog(appointment, NotificationChannel.Sms, null, smsBody, smsSuccess);
            db.NotificationLogs.Add(smsLog);
            logs.Add(smsLog);
        }

        await db.SaveChangesAsync(ct);
        await smsAllowance.InvalidateSmsUsageAsync(appointment.StudioId, ct);

        string recipientName = $"{appointment.Client.FirstName} {appointment.Client.LastName}";
        foreach (NotificationLog log in logs)
            await realtime.NotifyStudioAsync(
                appointment.StudioId, "NotificationReceived", ToResponse(log, recipientName), ct);

        // Nothing derived from the client's contact details goes in this line (CodeQL flags even a
        // send-success flag as private data); each channel's result is in its NotificationLog row and
        // a failed send already logs its own Warning above.
        logger.LogInformation(
            "AppointmentReminderJob {AppointmentId}: {ReminderType} reminder processed, results recorded in the notification log",
            appointment.Id, type);
    }

    private static NotificationLogResponse ToResponse(NotificationLog log, string? recipientName) => new(
        log.Id, log.RecipientId, recipientName, log.Channel.ToString(),
        log.Subject, log.Body, log.SentAt, log.IsSuccess, log.CreatedAt);

    private async Task<bool> TrySendEmailAsync(Appointment appointment, string subject, string body, CancellationToken ct)
    {
        try
        {
            await notifications.SendEmailAsync(appointment.Client.Email, subject, body, ct);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send reminder email for appointment {@AppointmentId}", appointment.Id);
            return false;
        }
    }

    private async Task<bool> TrySendSmsAsync(Appointment appointment, string body, CancellationToken ct)
    {
        try
        {
            await notifications.SendSmsAsync(appointment.Client.Phone!, body, ct);
            return true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send reminder SMS for appointment {@AppointmentId}", appointment.Id);
            return false;
        }
    }

    private static NotificationLog BuildLog(
        Appointment appointment,
        NotificationChannel channel,
        string? subject,
        string body,
        bool success) => new()
        {
            StudioId = appointment.StudioId,
            RecipientId = appointment.ClientId,
            RecipientType = NotificationRecipientType.Client,
            Channel = channel,
            Subject = subject,
            Body = body,
            SentAt = DateTime.UtcNow,
            IsSuccess = success,
            Kind = NotificationKinds.Reminder,
        };

    private static string BuildEmailBody(Appointment appointment, DateTime localDate, string timeLabel, string preferencesUrl) =>
        $"""
        <!DOCTYPE html>
        <html>
        <body style="font-family:sans-serif;color:#222;max-width:600px;margin:auto">
          <h2 style="color:#1a1a1a">Your appointment is in {timeLabel}</h2>
          <p>Hi {WebUtility.HtmlEncode(appointment.Client.FirstName)},</p>
          <p>This is a reminder that your tattoo appointment is scheduled for:</p>
          <p style="font-size:1.1em;font-weight:bold">{localDate.ToString("dddd, dd MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture)}</p>
          <p>Duration: {appointment.DurationMinutes} minutes</p>
          <p>If you need to reschedule, please contact us as soon as possible.</p>
          <hr/>
          {ClientReminderEmails.FooterHtml(preferencesUrl)}
          <p style="font-size:0.85em;color:#666">TattooOS — Your Tattoo Studio</p>
        </body>
        </html>
        """;
}
