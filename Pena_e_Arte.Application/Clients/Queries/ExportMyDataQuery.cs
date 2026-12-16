using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Clients.Queries;

/// <summary>Client-initiated self-service "export my data" (§Phase C).</summary>
public record ExportMyDataQuery : IRequest<ClientDataExportResponse>;

public class ExportMyDataHandler(IAppDbContext db, ICurrentUser currentUser, IR2Service r2)
    : IRequestHandler<ExportMyDataQuery, ClientDataExportResponse>
{
    internal const string LinksNote =
        "The links to your files in this export open for 15 minutes after the download. To get new links, export your data again.";

    public async Task<ClientDataExportResponse> Handle(ExportMyDataQuery query, CancellationToken ct)
    {
        // Same cross-tenant fan-out as Phase A/D (§3.3) — "my data" means every studio
        // relationship, not just the active one. Approved usage #29.
        List<Client> clients = await db.FindAllClientRecordsForUserAsync(currentUser.UserId, ct);
        if (clients.Count == 0)
            throw new NotFoundException(nameof(Client), currentUser.UserId);

        List<Guid> clientIds = clients.Select(c => c.Id).ToList();
        List<Guid> studioIds = clients.Select(c => c.StudioId).Distinct().ToList();

        // Studio has no tenant query filter (it IS the tenant) — no IgnoreQueryFilters needed.
        List<Studio> studios = await db.Studios
            .Where(s => studioIds.Contains(s.Id))
            .ToListAsync(ct);

        List<ClientProfile> profiles = await db.ClientProfiles
            .IgnoreQueryFilters().Where(p => clientIds.Contains(p.ClientId)).ToListAsync(ct);
        List<Appointment> appointments = await db.Appointments
            .IgnoreQueryFilters().Where(a => clientIds.Contains(a.ClientId)).ToListAsync(ct);
        List<ConsentForm> forms = await db.ConsentForms
            .IgnoreQueryFilters().Where(f => clientIds.Contains(f.ClientId)).ToListAsync(ct);
        // DeletedAt == null (RUN13): a tattoo record deleted by the artist or by an erasure request is on its way out
        // and must not come back in an export. (The IgnoreQueryFilters is for the tenant filter, not this one.)
        List<TattooRecord> tattoos = await db.TattooRecords
            .IgnoreQueryFilters().Where(t => clientIds.Contains(t.ClientId) && t.DeletedAt == null).ToListAsync(ct);
        List<Payment> payments = await db.Payments
            .IgnoreQueryFilters().Where(p => clientIds.Contains(p.ClientId)).ToListAsync(ct);
        // RUN14: intake (health) forms and booking photos, same rules as the tattoo records above: the caller's own
        // rows only (by client id, or by the caller's own appointments), and nothing already on its way out
        // (DeletedAt == null). Two queries in all, grouped in memory below.
        List<IntakeForm> intakeForms = await db.IntakeForms
            .IgnoreQueryFilters().Where(f => clientIds.Contains(f.ClientId) && f.DeletedAt == null).ToListAsync(ct);
        List<Guid> appointmentIds = appointments.Select(a => a.Id).ToList();
        List<AppointmentAttachment> photos = await db.AppointmentAttachments
            .IgnoreQueryFilters().Where(x => appointmentIds.Contains(x.AppointmentId) && x.DeletedAt == null).ToListAsync(ct);
        ILookup<Guid, AppointmentAttachment> photosByAppointment = photos.ToLookup(x => x.AppointmentId);

        List<ClientDataExportStudioSection> sections = [];
        foreach (Client client in clients)
        {
            Studio? studio = studios.FirstOrDefault(s => s.Id == client.StudioId);
            ClientProfile? profile = profiles.FirstOrDefault(p => p.ClientId == client.Id);

            List<ClientDataExportAppointment> clientAppointments = appointments
                .Where(a => a.ClientId == client.Id)
                .Select(a =>
                {
                    Payment? payment = payments.FirstOrDefault(p => p.AppointmentId == a.Id);
                    List<ClientDataExportBookingPhoto> appointmentPhotos = photosByAppointment[a.Id]
                        .OrderBy(x => x.UploadedAt)
                        .Select(x => new ClientDataExportBookingPhoto(
                            x.Category.ToString(), x.UploadedAt, r2.GetReadUrlOrNull(x.ImageUrl)))
                        .ToList();
                    return new ClientDataExportAppointment(
                        a.Id, a.Date, a.EndDate, a.Status.ToString(),
                        payment?.Amount, payment?.Status.ToString(), appointmentPhotos);
                })
                .ToList();

            List<ClientDataExportConsentForm> clientForms = [];
            foreach (ConsentForm form in forms.Where(f => f.ClientId == client.Id))
            {
                clientForms.Add(new ClientDataExportConsentForm(
                    form.Id, form.AppointmentId, form.SignedAt, r2.GetReadUrlOrNull(form.FileUrl)));
            }

            List<ClientDataExportIntakeForm> clientIntakeForms = intakeForms
                .Where(f => f.ClientId == client.Id)
                .OrderByDescending(f => f.SubmittedAt ?? f.CreatedAt)
                .Select(f => new ClientDataExportIntakeForm(
                    f.Id, f.AppointmentId, f.SubmittedAt, f.FormData,
                    f.ConsentTextSnapshot, f.ConsentedAt, r2.GetReadUrlOrNull(f.FileUrl)))
                .ToList();

            List<ClientDataExportTattooRecord> clientTattoos = tattoos
                .Where(t => t.ClientId == client.Id)
                .Select(t => new ClientDataExportTattooRecord(
                    t.Id, t.Description, t.BodyLocation, t.CompletedAt, r2.GetReadUrls(t.PhotoUrls)))
                .ToList();

            sections.Add(new ClientDataExportStudioSection(
                client.StudioId,
                studio?.Name ?? "Unknown studio",
                new ClientDataExportProfile(
                    client.FirstName, client.LastName, client.Email, client.Phone, client.CreatedAt,
                    profile?.DateOfBirth, profile?.Allergies, profile?.MedicalNotes,
                    profile?.BodyMap.Locations.ToList() ?? []),
                clientAppointments,
                clientForms,
                clientIntakeForms,
                clientTattoos));
        }

        return new ClientDataExportResponse(LinksNote, sections);
    }
}
