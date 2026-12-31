using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Appointments;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Application.Clients;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Designs.Commands;

/// <summary>Books an appointment from a flash/catalog design: clones the catalog Design +
/// its latest DesignRevision into an independent client-owned design thread (exactly as if the
/// artist had created it manually for this client), then attaches the flash image to the new
/// appointment as a Reference attachment — the booking-visible link. The two rows deliberately
/// don't point at each other any more than a non-catalog booking's Design and Appointment do
/// today (Design has no AppointmentId at all) — see the P1 backlog Group 4 Decisions Log entry.
/// Authenticated-client path only; guest catalog booking is an explicitly flagged open gap
/// (see that same Decisions Log entry) pending confirmation it's actually in scope.</summary>
/// <remarks>W4 (R6): a client's request is never refused for the plan's monthly appointment cap; over it, the owner
/// is told (R8). Staff booking a flash design for a client are held to the cap like any staff booking (R7; E9 gap 4,
/// 9 Dec 2026: this route used to skip it), and to its other rules: one of the studio's clients, an artist only for
/// themselves, confirmed at once (STAFF-BOOKING).</remarks>
public record RequestCatalogDesignCommand(Guid CatalogDesignId, CreateAppointmentRequest BookingRequest)
    : IRequest<AppointmentResponse>;

public class RequestCatalogDesignHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    ICurrentUser currentUser,
    ISlotLocker slotLocker,
    IJobScheduler jobs,
    IRealtimeNotifier realtime,
    ISender sender,
    IPlanLimitService planLimits,
    IPaymentProvider paymentProvider,
    TimeProvider time,
    IBookingCapNotifier capNotifier)
    : IRequestHandler<RequestCatalogDesignCommand, AppointmentResponse>
{
    public async Task<AppointmentResponse> Handle(RequestCatalogDesignCommand command, CancellationToken ct)
    {
        Design catalogDesign = await db.Designs
            .Include(d => d.Revisions)
            .FirstOrDefaultAsync(d =>
                d.Id == command.CatalogDesignId && d.IsCatalogItem && d.ClientId == null, ct)
            ?? throw new NotFoundException(nameof(Design), command.CatalogDesignId);

        DesignRevision? latestRevision = catalogDesign.Revisions
            .OrderByDescending(r => r.VersionNumber)
            .FirstOrDefault();

        Guid clientId;
        Guid? artistId = command.BookingRequest.ArtistId;
        if (currentUser.Role == "client")
        {
            Client client = await db.RequireClientForUserAsync(currentUser, ct);
            clientId = client.Id;
        }
        else
        {
            // R7 (E9 gap 4): staff stay refused at the plan's monthly cap, with the same check and message as
            // CreateAppointmentHandler, before anything is written.
            await planLimits.EnsureWithinLimitAsync(QuotaType.AppointmentsPerMonth, ct);
            clientId = (await db.RequireBookableClientAsync(command.BookingRequest.ClientId, ct)).Id;
            artistId = await StaffBookingArtist.ResolveAsync(db, currentUser, artistId, ct);
        }

        // Seeds an independent design-approval thread for the artist, exactly as if they'd
        // created it manually for this client — no new schema, no link back to the catalog
        // original (matches how every other Design already works).
        Design clonedDesign = new()
        {
            StudioId = tenant.StudioId,
            ClientId = clientId,
            // The thread belongs to whoever tattoos it. A client asks the artist who drew it; staff may book somebody else.
            ArtistId = currentUser.Role == "client" ? catalogDesign.ArtistId : artistId ?? catalogDesign.ArtistId,
            Title = $"{catalogDesign.Title} (flash booking)",
            Description = catalogDesign.Description,
        };
        db.Designs.Add(clonedDesign);

        if (latestRevision is not null)
        {
            db.DesignRevisions.Add(new DesignRevision
            {
                StudioId = tenant.StudioId,
                DesignId = clonedDesign.Id,
                VersionNumber = 1,
                FileUrl = latestRevision.FileUrl,
                Notes = "Cloned from flash catalog booking.",
            });
        }

        // The booking-visible link: attach the flash image as a Reference attachment on the
        // new appointment, unless the client's own request already includes it.
        CreateAppointmentRequest bookingRequest = command.BookingRequest with { ClientId = clientId, ArtistId = artistId };
        if (latestRevision is not null &&
            !(bookingRequest.Images ?? []).Any(i => i.Url == latestRevision.FileUrl))
        {
            List<AppointmentImageRequest> images = [.. bookingRequest.Images ?? []];
            images.Add(new AppointmentImageRequest(latestRevision.FileUrl, nameof(AppointmentAttachmentCategory.Reference)));
            bookingRequest = bookingRequest with { Images = images };
        }

        // CreateAppointmentCoreAsync's own SaveChangesAsync calls persist the clonedDesign +
        // DesignRevision added above in the same transaction as the Appointment — no separate
        // save needed here.
        AppointmentResponse response = await CreateAppointmentHandler.CreateAppointmentCoreAsync(
            db, tenant.StudioId, clientId, bookingRequest, slotLocker, jobs, realtime, sender, planLimits,
            paymentProvider, selfBooking: currentUser.Role == "client", time.GetUtcNow().UtcDateTime, ct);

        // R8: over the cap the request was kept; tell the owner (once a month). Never throws.
        await capNotifier.NotifyIfOverCapAsync(tenant.StudioId, ct);
        return response;
    }
}
