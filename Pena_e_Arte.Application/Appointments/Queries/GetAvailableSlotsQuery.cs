using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Payments;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Appointments.Queries;

/// <summary>
/// C03 (slice 7): the bookable starts for a duration over a range of studio-local days, for the signed-in booking
/// form and the reschedule dialog. A preview, not a reservation: the create and reschedule commands decide.
/// </summary>
/// <param name="ArtistId">Null means any artist, as for check-slot.</param>
/// <param name="ExcludeAppointmentId">The appointment being rescheduled, so its own slot isn't a conflict; only one
/// the caller may move (the reschedule path's own rule). Also marks the request as a reschedule, whose earliest start
/// is now rather than booking's 30-minute lead.</param>
/// <param name="CardDepositExpected">The booking form expects a deposit (its estimate before codes, the figure the
/// booking itself is judged on). A client's own booking that expects one, at a studio that can take card deposits,
/// lists no start more than 50 days ahead (CardRefundWindow). A reschedule ignores it: its limit comes from the
/// appointment's own payment.</param>
public record GetAvailableSlotsQuery(
    Guid? ArtistId,
    DateOnly From,
    DateOnly To,
    int DurationMinutes,
    Guid? ExcludeAppointmentId = null,
    bool CardDepositExpected = false)
    : IRequest<AvailableSlotsResult>;

public class GetAvailableSlotsHandler(
    IAppDbContext db, ICurrentTenant tenant, ICurrentUser currentUser, TimeProvider clock, IPaymentProvider paymentProvider)
    : IRequestHandler<GetAvailableSlotsQuery, AvailableSlotsResult>
{
    public async Task<AvailableSlotsResult> Handle(GetAvailableSlotsQuery query, CancellationToken ct)
    {
        if (query.ExcludeAppointmentId is Guid excludeId)
            await db.EnsureCallerMayMoveAsync(currentUser, excludeId, ct);

        // The earliest start each command's own validator accepts: booking needs the 30-minute lead
        // (CreateAppointmentValidator), a reschedule only a future time (RescheduleAppointmentValidator).
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime earliest = query.ExcludeAppointmentId is null
            ? now.AddMinutes(BookingContentValidationRules.MinimumLeadMinutes)
            : now;

        AvailableSlotsResult result = await db.FindAvailableSlotsAsync(
            tenant.StudioId, query.ArtistId, query.From, query.To, query.DurationMinutes,
            earliest, query.ExcludeAppointmentId, ct);

        return result.CutAt(await LatestStartAsync(query, now, ct));
    }

    // The same limits the create and reschedule commands apply (CardRefundWindow), so the list never offers a start
    // the save refuses: a move of a booking holding a charged card deposit, for any caller; a client's own booking
    // that expects a deposit, only when the studio can take card deposits. Staff bookings aren't limited.
    private async Task<DateTime?> LatestStartAsync(GetAvailableSlotsQuery query, DateTime nowUtc, CancellationToken ct)
    {
        if (query.ExcludeAppointmentId is Guid appointmentId)
        {
            Payment? payment = await db.Payments
                .AsNoTracking()
                .FirstOrDefaultAsync(p => p.AppointmentId == appointmentId, ct);
            return RescheduleEligibility.LatestNewStart(payment);
        }

        if (!query.CardDepositExpected || currentUser.Role != "client")
            return null;
        return await CardDepositAvailability.IsPossibleAsync(db, paymentProvider, tenant.StudioId, ct)
            ? CardRefundWindow.LatestCardDepositStart(nowUtc)
            : null;
    }
}
