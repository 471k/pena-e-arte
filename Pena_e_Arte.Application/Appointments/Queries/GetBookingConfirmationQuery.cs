using MediatR;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Appointments.Queries;

/// <summary>
/// STAFF-BOOKING: whether the client gets an email when staff book for them. The owner can switch the confirmation off in
/// Studio Settings, which an artist can't read; the form must not promise an email that isn't sent. The same question
/// SendAppointmentConfirmationCommand asks before it sends.
/// </summary>
public record GetBookingConfirmationQuery : IRequest<BookingConfirmationResponse>;

public class GetBookingConfirmationHandler(ICurrentTenant tenant, INotificationPreferenceService preferences)
    : IRequestHandler<GetBookingConfirmationQuery, BookingConfirmationResponse>
{
    public async Task<BookingConfirmationResponse> Handle(GetBookingConfirmationQuery query, CancellationToken ct)
    {
        bool emailsClient = await preferences.IsEnabledAsync(
            tenant.StudioId, NotificationType.AppointmentConfirmed, NotificationChannel.Email, ct);
        return new BookingConfirmationResponse(emailsClient);
    }
}
