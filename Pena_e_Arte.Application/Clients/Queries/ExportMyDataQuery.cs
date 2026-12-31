using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Messaging.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Clients.Queries;

/// <summary>Client-initiated self-service "export my data" (§Phase C).</summary>
public record ExportMyDataQuery : IRequest<ClientDataExportResponse>;

public class ExportMyDataHandler(
    IAppDbContext db, ICurrentUser currentUser, IR2Service r2, IIdentityService identity, ITwoStepService twoStep)
    : IRequestHandler<ExportMyDataQuery, ClientDataExportResponse>
{
    internal const string LinksNote =
        "The links to your files in this export open for 15 minutes after the download. To get new links, export your data again.";
    internal const string FileNote = LinksNote + " " +
        // MESSAGES-REST (P4): the client is told that they exist and whom to ask; the notes themselves are never read here.
        "Notes your studio's team wrote about you are not in this file. Ask the studio if you want them.";

    public async Task<ClientDataExportResponse> Handle(ExportMyDataQuery query, CancellationToken ct)
    {
        // Same cross-tenant fan-out as Phase A/D (§3.3) — "my data" means every studio
        // relationship, not just the active one. Approved usage #29.
        List<Client> clients = await db.FindAllClientRecordsForUserAsync(currentUser.UserId, ct);
        // A client who belongs to no studio yet has no row and still has an account, chats and requests of their own
        // (EXPORT-WITHOUT-STUDIO). An owner or an artist without a client row has nothing here.
        if (clients.Count == 0 && currentUser.Role != "client")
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

        ILookup<Guid, ClientDataExportConversation> conversationsByStudio = await ReadConversationsAsync(studioIds, ct);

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
                clientTattoos,
                conversationsByStudio[client.StudioId].ToList()));
        }

        ClientDataExportAccount account = new(
            await identity.GetUserEmailAsync(currentUser.UserId, ct), (await twoStep.GetStatusAsync(currentUser.UserId, ct)).Since);
        return new ClientDataExportResponse(
            clients.Count == 0 ? LinksNote : FileNote, account, sections, await ReadAssistantChatsAsync(ct), await ReadAssistantPicturesAsync(ct), await ReadSupportRequestsAsync(ct));
    }

    /// <summary>The caller's support requests as a client (SUPPORT-ASSISTANT 17.1), newest first: by their own user id, in every
    /// studio and without one. What they wrote as an artist or an owner belongs to that work. AdminNote is never read.</summary>
    private async Task<List<ClientDataExportSupportRequest>> ReadSupportRequestsAsync(CancellationToken ct)
    {
        Guid me = currentUser.UserId;
        List<FeedbackReport> requests = await db.FeedbackReports.AsNoTracking()
            .Include(r => r.Messages)
            .Include(r => r.ChatReads)
            .Where(r => r.SubmitterUserId == me && r.SubmitterRole == "client" && r.Type == FeedbackType.SupportRequest)
            .OrderByDescending(r => r.CreatedAt)
            .ToListAsync(ct);
        return requests
            .Select(r => new ClientDataExportSupportRequest(
                SupportReference.For(r.Id), r.CreatedAt, r.RoutedTo == SupportRoute.StudioOwner ? r.StudioName : Team,
                r.Status.ToString(), r.Body, r2.GetReadUrls(r.AttachmentUrls), RemovedPictures(r.RemovedPictureCount),
                r.Messages.OrderBy(m => m.CreatedAt)
                    .Select(m => new ClientDataExportSupportReply(
                        m.CreatedAt, m.AuthorUserId == me ? "you" : m.AuthorRole == "admin" ? Team : "studio", m.Body))
                    .ToList(),
                r.ChatReads.Select(l => l.ReadAt).Order().ToList()))
            .ToList();
    }

    private const string Team = "TattooOS team";

    // The app says the same under the request (SupportTicketThread.tsx).
    private static string? RemovedPictures(int count) => count switch
    {
        0 => null,
        1 => "1 picture is no longer kept.",
        _ => $"{count} pictures are no longer kept.",
    };

    /// <summary>The caller's chats with the assistant (SUPPORT-ASSISTANT): by their own user id, no studio involved.</summary>
    private async Task<List<ClientDataExportAssistantChat>> ReadAssistantChatsAsync(CancellationToken ct)
    {
        Guid me = currentUser.UserId;
        List<SupportConversation> chats = await db.SupportConversations.AsNoTracking()
            .Include(c => c.Messages)
            .Where(c => c.UserId == me)
            .OrderBy(c => c.CreatedAt)
            .ToListAsync(ct);
        return chats
            .Select(c => new ClientDataExportAssistantChat(c.CreatedAt, c.Messages.OrderBy(m => m.Number)
                .Select(m => new ClientDataExportAssistantMessage(
                    m.CreatedAt, m.Sender == SupportMessage.FromPerson ? "you" : "assistant", m.Text))
                .ToList()))
            .ToList();
    }

    /// <summary>Every picture the caller added in the Help window that hasn't been deleted yet, sent or not.</summary>
    private async Task<List<ClientDataExportAssistantPicture>> ReadAssistantPicturesAsync(CancellationToken ct)
    {
        Guid me = currentUser.UserId;
        List<SupportScreenshot> pictures = await db.SupportScreenshots.AsNoTracking()
            .Where(s => s.UserId == me).OrderBy(s => s.CreatedAt).ToListAsync(ct);
        return pictures.Select(s => new ClientDataExportAssistantPicture(s.CreatedAt, r2.GetReadUrl(s.ImageUrl))).ToList();
    }

    /// <summary>The caller's conversations as a client, by studio (MESSAGES-REST P1): live rows only, messages oldest first.
    /// One query for the conversations, one for the messages, one for their photos and one for the artists' names, however many studios.</summary>
    private async Task<ILookup<Guid, ClientDataExportConversation>> ReadConversationsAsync(List<Guid> studioIds, CancellationToken ct)
    {
        Guid me = currentUser.UserId;
        // Same usage #29 as the reads above: the caller's own rows, in every studio they are a client at.
        List<Conversation> conversations = await ClientDataErasure.ConversationsAsClient(db, me, studioIds)
            .Where(c => c.DeletedAt == null && c.LastMessageAt != null)
            .OrderByDescending(c => c.LastMessageAt)
            .ToListAsync(ct);
        List<Guid> conversationIds = conversations.Select(c => c.Id).ToList();
        ILookup<Guid, ChatMessage> messages = (await db.ChatMessages
            .IgnoreQueryFilters()
            .Where(m => conversationIds.Contains(m.ConversationId) && m.DeletedAt == null)
            .OrderBy(m => m.CreatedAt)
            .ToListAsync(ct)).ToLookup(m => m.ConversationId);

        ILookup<Guid, ChatMessagePhoto> photos = (await db.ChatMessagePhotos
            .IgnoreQueryFilters()
            .Where(p => conversationIds.Contains(p.ConversationId) && p.DeletedAt == null)
            .OrderBy(p => p.Position)
            .ToListAsync(ct)).ToLookup(p => p.ChatMessageId);

        Dictionary<(Guid StudioId, Guid UserId), string> names = await ReadOtherNamesAsync(conversations, me, ct);

        return conversations.ToLookup(c => c.StudioId, c =>
        {
            (Guid otherId, string otherRole) = c.OtherParticipant(me);
            string name = names.GetValueOrDefault((c.StudioId, otherId), CreateConversationHandler.DefaultDisplayName(otherRole));
            return new ClientDataExportConversation(otherRole, name,
                messages[c.Id].Select(m => new ClientDataExportMessage(
                    m.CreatedAt, m.SenderUserId == me ? "you" : name, m.Body, r2.GetReadUrls(photos[m.Id].Select(p => p.ImageUrl)))).ToList());
        });
    }

    private async Task<Dictionary<(Guid StudioId, Guid UserId), string>> ReadOtherNamesAsync(
        List<Conversation> conversations, Guid me, CancellationToken ct)
    {
        Dictionary<(Guid, Guid), string> names = [];
        List<(Guid StudioId, Guid UserId, string Role)> others = conversations
            .Select(c => (c.StudioId, c.OtherParticipant(me).UserId, c.OtherParticipant(me).Role)).ToList();

        List<Guid> artistUserIds = others.Where(o => o.Role == "artist").Select(o => o.UserId).Distinct().ToList();
        List<Guid> artistStudioIds = others.Where(o => o.Role == "artist").Select(o => o.StudioId).Distinct().ToList();
        List<Artist> artists = await db.Artists
            .IgnoreQueryFilters()
            .Where(a => a.UserId != null && artistUserIds.Contains(a.UserId.Value) && artistStudioIds.Contains(a.StudioId))
            .ToListAsync(ct);
        foreach (Artist artist in artists)
            names[(artist.StudioId, artist.UserId!.Value)] = $"{artist.FirstName} {artist.LastName}".Trim();

        // One owner per studio; the identity service has no bulk lookup (GetConversationsHandler does the same).
        foreach ((Guid studioId, Guid userId, _) in others.Where(o => o.Role == "owner").Distinct())
        {
            string? email = await identity.GetUserEmailAsync(userId, ct);
            string? name = email is null ? null : await identity.GetUserDisplayNameAsync(email, ct);
            if (!string.IsNullOrWhiteSpace(name)) names[(studioId, userId)] = name;
        }
        return names;
    }
}
