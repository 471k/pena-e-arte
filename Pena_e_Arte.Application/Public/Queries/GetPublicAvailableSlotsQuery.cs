using MediatR;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.Application.Payments;

namespace Pena_e_Arte.Application.Public.Queries;

// IHoldsOneConnection: up to twelve read-only queries and no external call (IPaymentProvider is read only for its
// in-memory Capabilities, never called),
// so they share one open connection. See docs/claude/architecture.md, "One database connection per marked handler".
/// <summary>
/// C03 (slice 7): the guest booking page's slot list, the anonymous sibling of GetAvailableSlotsQuery, resolved by
/// published studio slug exactly as CheckPublicSlotAvailabilityQuery is. A preview, not a reservation.
/// </summary>
/// <param name="CardDepositExpected">The guest form expects a deposit (its estimate before codes). When it does and the
/// studio can take card deposits, no start more than 50 days ahead is listed, as the guest booking refuses one
/// (CardRefundWindow).</param>
public record GetPublicAvailableSlotsQuery(
    string StudioSlug,
    Guid? ArtistId,
    DateOnly From,
    DateOnly To,
    int DurationMinutes,
    bool CardDepositExpected = false)
    : IRequest<AvailableSlotsResult>, IHoldsOneConnection;

public class GetPublicAvailableSlotsHandler(
    IAppDbContext db, TimeProvider clock, ICurrentTenant tenant, IPaymentProvider paymentProvider)
    : IRequestHandler<GetPublicAvailableSlotsQuery, AvailableSlotsResult>
{
    public async Task<AvailableSlotsResult> Handle(GetPublicAvailableSlotsQuery query, CancellationToken ct)
    {
        // Approved: public/anonymous studio-slug resolution — shared via PublicStudioLookupExtensions.
        Studio studio = await db.GetPublishedStudioBySlugAsync(query.StudioSlug, ct)
            ?? throw new NotFoundException(nameof(Studio), query.StudioSlug);

        // A guest booking needs the same 30-minute lead as any booking (CreateGuestAppointmentValidator).
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime earliest = now.AddMinutes(BookingContentValidationRules.MinimumLeadMinutes);

        AvailableSlotsResult result = await db.FindAvailableSlotsAsync(
            studio.Id, query.ArtistId, query.From, query.To, query.DurationMinutes,
            earliest, excludeAppointmentId: null, ct);

        if (!query.CardDepositExpected)
            return result;

        // The studio's POK connection is tenant-scoped data and this request has no tenant JWT: scope it to the
        // studio being booked, exactly as CreateGuestAppointmentHandler does before its own card-deposit check.
        tenant.SetTenant(studio.Id);
        return await CardDepositAvailability.IsPossibleAsync(db, paymentProvider, studio.Id, ct)
            ? result.CutAt(CardRefundWindow.LatestCardDepositStart(now))
            : result;
    }
}
