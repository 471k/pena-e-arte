using System.Globalization;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Notifications.Queries;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Appointments.Commands;

/// <summary>
/// STAFF-BOOKING (26 Dec 2026): tells the other side of the studio about an appointment staff booked. The owner (or an
/// admin) booked: the artist gets an email and an entry at their bell, and only the entry while the studio has its booking
/// emails switched off. An artist booked for themselves: the owner gets an entry at the bell and no email. Whoever booked isn't told, also not an owner who books with themselves.
/// The client's own message is <see cref="SendAppointmentConfirmationCommand"/>.
/// </summary>
public record SendStaffBookingNotificationCommand(Guid AppointmentId) : IRequest<Unit>;

public class SendStaffBookingNotificationHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    IEmailRenderer emailRenderer,
    INotificationService notifications,
    INotificationPreferenceService prefs,
    IRealtimeNotifier realtime,
    TimeProvider time,
    ILogger<SendStaffBookingNotificationHandler> logger)
    : IRequestHandler<SendStaffBookingNotificationCommand, Unit>
{
    public async Task<Unit> Handle(SendStaffBookingNotificationCommand command, CancellationToken ct)
    {
        Appointment? appointment = await db.Appointments
            .Include(a => a.Client)
            .Include(a => a.Artist)
            .FirstOrDefaultAsync(a => a.Id == command.AppointmentId, ct);
        Studio? studio = appointment is null
            ? null
            : await db.Studios.FirstOrDefaultAsync(s => s.Id == appointment.StudioId, ct);

        if (appointment?.Artist is null || studio is null)
        {
            logger.LogWarning(
                "Appointment {AppointmentId} has no studio or no artist for the staff-booking notification",
                command.AppointmentId);
            return Unit.Value;
        }

        string clientFullName = $"{appointment.Client.FirstName} {appointment.Client.LastName}";
        string artistFullName = $"{appointment.Artist.FirstName} {appointment.Artist.LastName}";
        DateTime localDate = TimezoneUtils.ToStudioLocal(appointment.Date, studio.Timezone);

        NotificationLog log;
        string recipientName;
        if (currentUser.Role == "artist")
        {
            // TODO(marketing)
            log = await WriteEntryAsync(
                studio.Id, NotificationRecipientType.Studio, studio.Id, $"{artistFullName} booked {clientFullName}", appointment, localDate, ct);
            recipientName = studio.Name;
        }
        else
        {
            if (appointment.Artist.UserId == currentUser.UserId)
                return Unit.Value;

            // TODO(marketing)
            string subject = $"New appointment with {clientFullName}";
            // The switch the artist's other booking emails have (ArtistBookingNotifier's two callers ask the same one). It
            // is about emails: an appointment nobody asked the artist about must still show up at their bell.
            log = await prefs.IsEnabledAsync(studio.Id, NotificationType.AppointmentCreated, NotificationChannel.Email, ct)
                ? await ArtistBookingNotifier.NotifyAsync(
                    db, notifications, logger, studio, appointment.Artist, appointment.Id, subject,
                    emailRenderer.RenderStaffBookingForArtist(
                        appointment.Artist.FirstName, clientFullName, localDate, appointment.DurationMinutes, appointment.Notes),
                    ownerEmailResult: null, ct)
                : await WriteEntryAsync(
                    studio.Id, NotificationRecipientType.Artist, appointment.Artist.Id, subject, appointment, localDate, ct);
            recipientName = artistFullName;
        }

        await realtime.NotifyStudioAsync(
            studio.Id, "NotificationReceived", GetNotificationsHandler.Map(log, recipientName), ct);
        return Unit.Value;
    }

    /// <summary>In-app only, like the other entries without an email: the studio's email and SMS switches don't cover it.</summary>
    private async Task<NotificationLog> WriteEntryAsync(
        Guid studioId, NotificationRecipientType recipientType, Guid recipientId, string subject,
        Appointment appointment, DateTime localDate, CancellationToken ct)
    {
        string when = localDate.ToString("dddd, dd MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture);
        // TODO(marketing)
        NotificationLog log = new()
        {
            StudioId = studioId,
            RecipientId = recipientId,
            RecipientType = recipientType,
            Channel = NotificationChannel.InApp,
            Subject = subject,
            Body = $"{when}, {appointment.DurationMinutes} minutes. The appointment is confirmed.",
            SentAt = time.GetUtcNow().UtcDateTime,
            IsSuccess = true,
        };
        db.NotificationLogs.Add(log);
        await db.SaveChangesAsync(ct);
        return log;
    }
}
