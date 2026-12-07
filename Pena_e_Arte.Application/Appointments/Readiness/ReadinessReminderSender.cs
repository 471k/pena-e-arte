using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Appointments.Queries;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Application.Appointments.Readiness;

public sealed record ReadinessReminderRunResult(int Sent, int Failed, int NothingToDo, int AlreadySent, int StudiosTurnedOff);

/// <summary>
/// PB2: once a day, emails the clients of confirmed appointments about two days ahead that still have something the
/// client can do in the app (a form, a reference image, a deposit to pay by card). Email only, so no SMS allowance
/// is used. One email per appointment, ever: a sent reminder is a <see cref="NotificationLog"/> row of kind
/// <see cref="NotificationKinds.ReadinessReminder"/> for that appointment.
/// <para>Studios are read without a tenant (the studios table has no tenant filter); each studio's appointments are
/// read with the tenant set to that studio, so nothing here bypasses a query filter (the W6 generator's shape).</para>
/// </summary>
public class ReadinessReminderSender(
    IAppDbContext db,
    ICurrentTenant tenant,
    INotificationService notifications,
    INotificationPreferenceService prefs,
    IAppSettings appSettings,
    TimeProvider time,
    ILogger<ReadinessReminderSender> logger)
{
    /// <summary>
    /// The job runs daily, so "48 hours ahead" is the day-wide band around it: 36 to 62 hours from now. 26 hours,
    /// not 24: when the clocks go back the next run is 25 hours later, and a 24-hour band would leave an hour of
    /// appointments that no run sees. The overlap sends nothing twice (one email per appointment).
    /// </summary>
    public static readonly TimeSpan WindowStart = TimeSpan.FromHours(36);
    public static readonly TimeSpan WindowEnd = TimeSpan.FromHours(62);

    private sealed record DueRow(
        Guid Id, DateTime Date, Guid ClientId, string FirstName, string Email, bool HasAccount, bool AlreadySent);

    public async Task<ReadinessReminderRunResult> RunAsync(CancellationToken ct)
    {
        DateTime now = time.GetUtcNow().UtcDateTime;
        DateTime from = now + WindowStart;
        DateTime to = now + WindowEnd;

        List<Studio> studios = await db.Studios
            .AsNoTracking()
            .Where(s => s.IsActive && s.ClosedAt == null)
            .OrderBy(s => s.CreatedAt)
            .ToListAsync(ct);

        int sent = 0, failed = 0, nothingToDo = 0, alreadySent = 0, turnedOff = 0;
        foreach (Studio studio in studios)
        {
            if (!await prefs.IsEnabledAsync(studio.Id, NotificationType.ReadinessReminder, NotificationChannel.Email, ct))
            {
                turnedOff++;
                continue;
            }

            try
            {
                tenant.SetTenant(studio.Id);

                IQueryable<Appointment> due = db.Appointments
                    .Where(a => a.Status == AppointmentStatus.Confirmed && a.Date >= from && a.Date < to);

                List<DueRow> rows = await due
                    .Where(a => a.Client.ErasureRequestedAt == null && a.Client.Email != "")
                    .OrderBy(a => a.Date)
                    .Select(a => new DueRow(
                        a.Id, a.Date, a.ClientId, a.Client.FirstName, a.Client.Email, a.Client.UserId != null,
                        db.NotificationLogs.Any(n =>
                            n.AppointmentId == a.Id && n.Kind == NotificationKinds.ReadinessReminder && n.IsSuccess)))
                    .ToListAsync(ct);
                if (rows.Count == 0)
                    continue;

                Dictionary<Guid, ReadinessFacts> facts = await AppointmentReadinessReader.LoadAsync(db, due, ct);
                foreach (DueRow row in rows)
                {
                    if (row.AlreadySent)
                    {
                        alreadySent++;
                        continue;
                    }

                    ReadinessFacts appointmentFacts = facts[row.Id];
                    // Only what the client can do in the app right now: a cash deposit to pay at the studio is
                    // outstanding but not something an email link can settle, so it never triggers a reminder.
                    List<AppointmentReadinessItemResponse> outstanding = AppointmentReadinessReader
                        .Itemise(AppointmentReadiness.Derive(appointmentFacts), appointmentFacts, row.Id)
                        .Where(item => !item.Satisfied && item.Available)
                        .ToList();
                    if (outstanding.Count == 0)
                    {
                        nothingToDo++;
                        continue;
                    }

                    if (await SendAsync(studio, row, outstanding, now, ct))
                        sent++;
                    else
                        failed++;
                }
            }
            finally
            {
                tenant.ClearTenant();
            }
        }

        logger.LogInformation(
            "Readiness reminders: {Sent} sent, {Failed} failed, {NothingToDo} with nothing the client can do, {AlreadySent} already reminded, {StudiosTurnedOff} studios with the reminder turned off",
            sent, failed, nothingToDo, alreadySent, turnedOff);
        return new ReadinessReminderRunResult(sent, failed, nothingToDo, alreadySent, turnedOff);
    }

    private async Task<bool> SendAsync(
        Studio studio, DueRow row, IReadOnlyList<AppointmentReadinessItemResponse> outstanding, DateTime now, CancellationToken ct)
    {
        // The client reads the studio's wall-clock time, not UTC.
        DateTime local = TimezoneUtils.ToStudioLocalForRules(row.Date, studio.Timezone);
        string subject = ReadinessReminderEmail.Subject(local);
        string body = ReadinessReminderEmail.Body(
            row.FirstName, studio.Name, local, row.Id, outstanding, appSettings.BaseUrl, row.HasAccount);

        bool success = true;
        try
        {
            await notifications.SendEmailAsync(row.Email, subject, body, ct);
        }
        catch (Exception ex)
        {
            success = false;
            // The appointment id only: never the address or the name.
            logger.LogWarning(ex, "Readiness reminder email failed for appointment {AppointmentId}", row.Id);
        }

        // A failed send is recorded too, but only a successful one counts as "already reminded".
        db.NotificationLogs.Add(new NotificationLog
        {
            StudioId = studio.Id,
            RecipientId = row.ClientId,
            RecipientType = NotificationRecipientType.Client,
            Channel = NotificationChannel.Email,
            Subject = subject,
            Body = body,
            SentAt = now,
            IsSuccess = success,
            AppointmentId = row.Id,
            Kind = NotificationKinds.ReadinessReminder,
        });
        await db.SaveChangesAsync(ct);
        return success;
    }
}
