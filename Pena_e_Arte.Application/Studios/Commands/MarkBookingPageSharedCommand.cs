using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Studios.Commands;

/// <summary>
/// POST /studios/me/booking-page-shared (OwnerOnly): the owner copied the booking page's link, downloaded its QR
/// code or pressed "Done" on the setup checklist's "Share your booking page" step (OWNER-DASHBOARD, 21 Dec 2026).
/// Modelled on <see cref="ConfirmStudioHoursCommand"/>: the studio is the caller's tenant, and the first time
/// is kept.
/// </summary>
public record MarkBookingPageSharedCommand : IRequest;

public class MarkBookingPageSharedValidator : AbstractValidator<MarkBookingPageSharedCommand>
{
    // No input: the studio comes from the caller's tenant.
}

public class MarkBookingPageSharedHandler(IAppDbContext db, ICurrentTenant tenant, TimeProvider time)
    : IRequestHandler<MarkBookingPageSharedCommand>
{
    public async Task Handle(MarkBookingPageSharedCommand command, CancellationToken ct)
    {
        Domain.Entities.Studio studio = await db.Studios
            .FirstOrDefaultAsync(s => s.Id == tenant.StudioId, ct)
            ?? throw new NotFoundException(nameof(Domain.Entities.Studio), tenant.StudioId);

        // Idempotent: sharing again keeps the first time rather than moving it.
        studio.BookingPageSharedAt ??= time.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }
}
