using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Notifications.Queries;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Appointments.Commands;

public record SendAppointmentConfirmationCommand(Guid AppointmentId) : IRequest<Unit>;

public class SendAppointmentConfirmationHandler(
    IAppDbContext db,
    IEmailRenderer emailRenderer,
    INotificationService notifications,
    INotificationPreferenceService prefs,
    ISmsAllowance smsAllowance,
    IRealtimeNotifier realtime,
    ILogger<SendAppointmentConfirmationHandler> logger)
    : IRequestHandler<SendAppointmentConfirmationCommand, Unit>
{
    public async Task<Unit> Handle(SendAppointmentConfirmationCommand command, CancellationToken ct)
    {
        Appointment? appointment = await db.Appointments
            .Include(a => a.Client)
            .FirstOrDefaultAsync(a => a.Id == command.AppointmentId, ct);

        if (appointment is null)
        {
            logger.LogWarning("Appointment {@AppointmentId} not found for confirmation email",
                command.AppointmentId);
            return Unit.Value;
        }

        Studio? studio = await db.Studios
            .FirstOrDefaultAsync(s => s.Id == appointment.StudioId, ct);

        if (studio is null)
        {
            logger.LogWarning(
                "Studio {@StudioId} not found for confirmation email of appointment {@AppointmentId}",
                appointment.StudioId, appointment.Id);
            return Unit.Value;
        }

        // Studio-local time for every human-readable rendering below (email body, subject,
        // SMS) — appointment.Date itself stays UTC throughout; only these display strings
        // convert. See TimezoneUtils.ToStudioLocal.
        DateTime localDate = TimezoneUtils.ToStudioLocal(appointment.Date, studio.Timezone);

        string body = emailRenderer.RenderAppointmentConfirmation(
            appointment.Client.FirstName,
            localDate,
            appointment.DurationMinutes,
            studio.ShowPlatformBranding);

        string subject = $"Appointment Confirmed — {localDate:ddd, dd MMM yyyy 'at' HH:mm}";

        bool emailEnabled = await prefs.IsEnabledAsync(
            studio.Id, NotificationType.AppointmentConfirmed, NotificationChannel.Email, ct);
        bool smsEnabled = await prefs.IsEnabledAsync(
            studio.Id, NotificationType.AppointmentConfirmed, NotificationChannel.Sms, ct);

        NotificationLog? log = null;
        if (emailEnabled)
        {
            bool success = false;
            try
            {
                await notifications.SendEmailAsync(appointment.Client.Email, subject, body, ct);
                success = true;
                logger.LogInformation(
                    "Confirmation email sent for appointment {@AppointmentId}",
                    appointment.Id);
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex,
                    "Failed to send confirmation email for appointment {@AppointmentId}",
                    appointment.Id);
            }

            log = new()
            {
                StudioId = appointment.StudioId,
                RecipientId = appointment.ClientId,
                RecipientType = NotificationRecipientType.Client,
                Channel = NotificationChannel.Email,
                Subject = subject,
                Body = body,
                SentAt = DateTime.UtcNow,
                IsSuccess = success,
            };
            db.NotificationLogs.Add(log);
            await db.SaveChangesAsync(ct);
        }

        if (log is not null)
        {
            await realtime.NotifyStudioAsync(
                appointment.StudioId, "NotificationReceived",
                GetNotificationsHandler.Map(log, $"{appointment.Client.FirstName} {appointment.Client.LastName}"), ct);
        }

        if (smsEnabled && appointment.Client.Phone is not null
            && await smsAllowance.CheckOrFallBackAsync(new SmsFallback(
                studio.Id, "AppointmentConfirmed", AlreadyEmailed: emailEnabled, appointment.Client.Email, subject, body,
                appointment.ClientId, NotificationRecipientType.Client, appointment.Id), ct))
        {
            string smsBody =
                $"Hi {appointment.Client.FirstName}, your tattoo appointment at " +
                $"{studio.Name} on {localDate:dd MMM yyyy 'at' HH:mm} is confirmed. " +
                $"See you soon!";

            bool smsSent = true;
            try
            {
                await notifications.SendSmsAsync(appointment.Client.Phone, smsBody, ct);
            }
            catch (Exception ex)
            {
                smsSent = false;
                logger.LogWarning(ex,
                    "SMS confirmation failed for appointment {@AppointmentId} tenant {@TenantId}",
                    command.AppointmentId, studio.Id);
            }

            db.NotificationLogs.Add(new NotificationLog
            {
                StudioId = studio.Id,
                RecipientId = appointment.ClientId,
                RecipientType = NotificationRecipientType.Client,
                Channel = NotificationChannel.Sms,
                Subject = "Appointment Confirmation",
                Body = smsBody,
                SentAt = DateTime.UtcNow,
                IsSuccess = smsSent,
            });
            await db.SaveChangesAsync(ct);
            await smsAllowance.InvalidateSmsUsageAsync(studio.Id, ct);
        }

        return Unit.Value;
    }
}
