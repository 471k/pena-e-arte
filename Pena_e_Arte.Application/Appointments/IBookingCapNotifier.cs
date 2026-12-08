namespace Pena_e_Arte.Application.Appointments;

/// <summary>
/// W4 (D8, E3; R6, R8): a client's or guest's booking request is never refused for the plan's monthly appointment
/// cap. Instead, after such a booking is saved, this tells the studio's owner, once per UTC month, that the studio
/// has passed its cap and can upgrade. Staff-created appointments are still refused at the cap (R7, in
/// CreateAppointmentHandler), so they never reach here over it.
/// </summary>
public interface IBookingCapNotifier
{
    /// <summary>If the studio's plan caps appointments and this month's count (PlanLimitService's rule) is now over
    /// the cap, emails the owner, unless that email already went out this UTC month. Never throws into the booking:
    /// a failure is logged (ids only) and swallowed. Two simultaneous over-cap bookings may both email (R9, accepted).</summary>
    Task NotifyIfOverCapAsync(Guid studioId, CancellationToken ct = default);
}
