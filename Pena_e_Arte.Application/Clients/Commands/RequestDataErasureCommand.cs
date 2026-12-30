using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Storage;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Clients.Commands;

/// <summary>
/// Shared right-to-erasure logic (GDPR Art. 17). A person's "account" is not scoped to one
/// studio — Client is per-tenant but Identity login is shared across every studio they
/// belong to (see docs/claude/architecture.md's Decisions Log, "Client identity model",
/// 2026-09-18) — so erasure must act on every Client row for this UserId, not just the one
/// the caller happened to resolve from their active tenant. Immediately: soft-deletes the
/// consent forms, profile, (RUN13) intake forms, booking photos and tattoo records, and (MESSAGES-REST) the team's
/// notes about them and the conversations they took part in as the client, both sides of each, for EVERY
/// studio Client row sharing this UserId, all stamped with the same instant so a cancel restores
/// exactly these rows; marks each row for anonymization (ErasureRequestedAt); deletes the saved
/// booking drafts and their photo files; and disables the shared login once. The two-stage
/// RetentionPurgeJob then, after the grace window, physically removes those rows (each file
/// first) and anonymizes every marked Client's PII + deletes the Identity user — its
/// existing cross-tenant sweep needs no changes to pick up more than one row.
/// </summary>
internal static class ClientDataErasure
{
    /// <summary>The conversations this login takes part in AS THE CLIENT at these studios (MESSAGES-REST P1). The role is
    /// read on their own side: the same login can be an artist or an owner elsewhere, and those conversations belong to
    /// that work, not to the client account being erased. Deleted ones included; the caller filters.</summary>
    // IgnoreQueryFilters approved: usage #57, erasure fan-out across studios for one login. See architecture.md.
    internal static IQueryable<Conversation> ConversationsAsClient(IAppDbContext db, Guid userId, List<Guid> studioIds) =>
        db.Conversations.IgnoreQueryFilters()
            .Where(c => studioIds.Contains(c.StudioId)
                && ((c.ParticipantAUserId == userId && c.ParticipantARole == ClientRole)
                    || (c.ParticipantBUserId == userId && c.ParticipantBRole == ClientRole)));

    private const string ClientRole = "client";

    /// <summary>Returns the number of Client rows (across studios) this erasure touched.</summary>
    public static async Task<int> ExecuteAsync(
        IAppDbContext db, IIdentityService identity, IR2Service r2, ILogger logger, Client client, CancellationToken ct)
    {
        DateTime now = DateTime.UtcNow;

        // Fan out across every studio this person is a client at — not just `client` itself.
        // `client` (the caller's active-tenant row, or the specific row an owner targeted) is
        // always included: a Client with no UserId (never linked to a login, e.g. a walk-in the
        // studio pre-created) has nothing to fan out to, and the list will just contain itself.
        List<Client> allClients = client.UserId is Guid uid
            ? await db.FindAllClientRecordsForUserAsync(uid, ct)
            : [client];
        if (allClients.All(c => c.Id != client.Id))
            allClients.Add(client); // defensive — should be unreachable, `client` is always live

        List<Guid> clientIds = allClients.Select(c => c.Id).ToList();

        List<ConsentForm> forms = await db.ConsentForms
            .IgnoreQueryFilters()
            .Where(f => clientIds.Contains(f.ClientId) && f.DeletedAt == null)
            .ToListAsync(ct);
        foreach (ConsentForm form in forms)
            form.DeletedAt = now;

        // RUN14 (D5): live profiles only, like every other kind here, so a profile deleted earlier (e.g. by retention)
        // keeps its own date and a cancel leaves it deleted.
        List<ClientProfile> profiles = await db.ClientProfiles
            .IgnoreQueryFilters()
            .Where(p => clientIds.Contains(p.ClientId) && p.DeletedAt == null)
            .ToListAsync(ct);
        foreach (ClientProfile profile in profiles)
            profile.DeletedAt = now;

        // RUN13 (Phi, 16 Dec, D1/D2): intake forms, booking photos and tattoo records join the erasure, the same
        // two-stage shape as consent forms. Only live rows are stamped, so a row deleted earlier for another reason
        // keeps its own DeletedAt and a cancel (which restores DeletedAt == ErasureRequestedAt) leaves it deleted.
        // Their files stay until RetentionPurgeJob purges the rows after the grace window: a cancel must find them.
        // IgnoreQueryFilters approved: usage #57, erasure fan-out across studios for one login. See architecture.md.
        List<IntakeForm> intakeForms = await db.IntakeForms
            .IgnoreQueryFilters()
            .Where(f => clientIds.Contains(f.ClientId) && f.DeletedAt == null)
            .ToListAsync(ct);
        foreach (IntakeForm intakeForm in intakeForms)
            intakeForm.DeletedAt = now;

        List<AppointmentAttachment> bookingPhotos = await db.AppointmentAttachments
            .IgnoreQueryFilters()
            .Where(a => clientIds.Contains(a.Appointment.ClientId) && a.DeletedAt == null)
            .ToListAsync(ct);
        foreach (AppointmentAttachment photo in bookingPhotos)
            photo.DeletedAt = now;

        List<TattooRecord> tattooRecords = await db.TattooRecords
            .IgnoreQueryFilters()
            .Where(t => clientIds.Contains(t.ClientId) && t.DeletedAt == null)
            .ToListAsync(ct);
        foreach (TattooRecord record in tattooRecords)
            record.DeletedAt = now;

        // MESSAGES-REST (P4): what the team wrote about them. By client row, so a client without a login is covered too.
        List<ClientNote> notes = await db.ClientNotes
            .IgnoreQueryFilters()
            .Where(n => clientIds.Contains(n.ClientId) && n.DeletedAt == null)
            .ToListAsync(ct);
        foreach (ClientNote note in notes)
            note.DeletedAt = now;

        // MESSAGES-REST (Phi, 22 Dec 2026, P1): the whole conversation goes, both sides, at the same instant as the rest,
        // and leaves the other person's list on their next load. A cancel brings it back; the purge removes it for good.
        if (client.UserId is Guid sender)
        {
            List<Conversation> conversations = await ConversationsAsClient(db, sender, allClients.Select(c => c.StudioId).ToList())
                .Where(c => c.DeletedAt == null)
                .ToListAsync(ct);
            List<Guid> conversationIds = conversations.Select(c => c.Id).ToList();
            List<ChatMessage> messages = await db.ChatMessages
                .IgnoreQueryFilters()
                .Where(m => conversationIds.Contains(m.ConversationId) && m.DeletedAt == null)
                .ToListAsync(ct);
            foreach (Conversation conversation in conversations)
                conversation.DeletedAt = now;
            foreach (ChatMessage message in messages)
                message.DeletedAt = now;
            // Their files stay until the purge, like the booking photos': a cancel must find them.
            List<ChatMessagePhoto> photos = await db.ChatMessagePhotos
                .IgnoreQueryFilters()
                .Where(p => conversationIds.Contains(p.ConversationId) && p.DeletedAt == null)
                .ToListAsync(ct);
            foreach (ChatMessagePhoto photo in photos)
                photo.DeletedAt = now;
        }

        foreach (Client c in allClients)
            c.ErasureRequestedAt = now;

        // Saved booking drafts are deleted at once, not after the grace window (Phi's decision). A draft is an
        // unsent request that may hold photos and placement, and nobody needs it to undo an erasure. Every studio,
        // like the fan-out above.
        // IgnoreQueryFilters approved: usage #57, erasure fan-out across studios for one login. See architecture.md.
        if (client.UserId is Guid draftOwner)
        {
            List<BookingDraft> drafts = await db.BookingDrafts
                .IgnoreQueryFilters()
                .Include(d => d.Attachments)
                .Where(d => d.UserId == draftOwner)
                .ToListAsync(ct);
            List<BookingDraftAttachment> draftPhotos = drafts.SelectMany(d => d.Attachments).ToList();
            if (draftPhotos.Count > 0)
            {
                // RUN13 (D1): the photo FILES go at once too, before their rows. A file a booking (or any other row)
                // still names stays: the booking form uploads before the booking exists, so a draft and its booking
                // share files, and the booking photo is only soft-deleted above. A failed delete doesn't stop the
                // erasure; the orphaned-object sweep's private report counts what is left.
                IReadOnlySet<string> namedElsewhere = await PersonalFileDeletion.KeysNamedElsewhereAsync(
                    db, r2, draftPhotos.Select(p => p.Id).ToHashSet(), ct);
                FileDeletionCounts files = new();
                await PersonalFileDeletion.TryDeleteAsync(
                    r2, draftPhotos.Select(p => (string?)p.ImageUrl), namedElsewhere, files, ct);
                // Counts only: never a key, an address or a name.
                logger.LogInformation(
                    "Data erasure deleted {DraftFilesDeleted} booking-draft file(s), kept {DraftFilesKept} another row still names, {DraftFilesFailed} failed",
                    files.Deleted, files.KeptShared, files.Failed);
            }

            foreach (BookingDraft draft in drafts)
            {
                db.BookingDraftAttachments.RemoveRange(draft.Attachments);
                db.BookingDrafts.Remove(draft);
            }
        }

        // Chats with the assistant go at once too: they live seven days at most and nobody needs one to undo an erasure. No
        // tenant filter on them; a person's chats are theirs in every studio (SUPPORT-ASSISTANT, 24 Dec 2026).
        if (client.UserId is Guid chatOwner)
        {
            db.SupportConversations.RemoveRange(
                await db.SupportConversations.Include(c => c.Messages).Where(c => c.UserId == chatOwner).ToListAsync(ct));
            // And the pictures they added there. One whose file can't be deleted now goes with SupportChatCleanupJob, within the week.
            await SupportScreenshots.RemoveAsync(
                db, r2, await db.SupportScreenshots.Where(s => s.UserId == chatOwner).ToListAsync(ct), ct);
        }

        await db.SaveChangesAsync(ct);

        // Disable login immediately — the user asked to delete their account and must not keep
        // signing in during the grace window.
        if (client.UserId is Guid userId)
            await identity.DisableLoginAsync(userId, ct);

        return allClients.Count;
    }
}

/// <summary>
/// Owner/support-initiated erasure of a specific client (OwnerOnly endpoint). Tenant query
/// filters scope it to the caller's own studio. Audited; the actor role recorded by
/// AuditLogBehavior ("owner"/"admin") distinguishes this from a client's own self-service
/// request (actor role "client") below.
/// </summary>
public record RequestDataErasureCommand(Guid ClientId) : IRequest<Unit>, IAuditableCommand
{
    // Set by the handler after ClientDataErasure.ExecuteAsync completes; AuditMetadataBuilder
    // reads it after the handler returns (§5.4 — how many studios' Client rows were touched,
    // never the ids themselves, never PII).
    public int AffectedClientCount { get; set; }

    public string AuditAction => AuditActions.ClientDataErasureRequested;
    public string AuditTargetType => AuditTargetTypes.Client;
    public Guid AuditTargetId => ClientId;
}

public class RequestDataErasureHandler(
    IAppDbContext db, IIdentityService identity, IR2Service r2, ILogger<RequestDataErasureHandler> logger)
    : IRequestHandler<RequestDataErasureCommand, Unit>
{
    public async Task<Unit> Handle(RequestDataErasureCommand command, CancellationToken ct)
    {
        Client client = await db.Clients
            .FirstOrDefaultAsync(c => c.Id == command.ClientId, ct)
            ?? throw new NotFoundException(nameof(Client), command.ClientId);

        command.AffectedClientCount = await ClientDataErasure.ExecuteAsync(db, identity, r2, logger, client, ct);
        return Unit.Value;
    }
}

public class RequestDataErasureValidator : AbstractValidator<RequestDataErasureCommand>
{
    public RequestDataErasureValidator()
    {
        RuleFor(x => x.ClientId).NotEmpty();
    }
}

/// <summary>
/// Client-initiated self-service "delete my account" (GDPR Art. 17). The target client is
/// resolved from <see cref="ICurrentUser"/> — the command carries NO id, so a client can only
/// ever erase their own data (IDOR-proof: there is no id from the request to tamper with).
/// Audited with the same action as the owner command; AuditLogBehavior records actor role
/// "client", which distinguishes a self-service erasure from an owner/support-initiated one.
/// <para>A client who belongs to no studio has no Client row. Their account goes at once, and the audit entry names the
/// account instead (<see cref="AccountWithoutStudioErasure"/>).</para>
/// </summary>
public record RequestMyDataErasureCommand() : IRequest<Unit>, IAuditableCommand
{
    // Resolved by the handler from ICurrentUser before it returns; AuditLogBehavior reads
    // AuditTargetId after the handler completes.
    public Guid ResolvedClientId { get; set; }

    // Set by the handler instead of the client when there was none: the account that is gone.
    public Guid? DeletedUserId { get; set; }

    // Set by the handler after ClientDataErasure.ExecuteAsync completes (§5.4).
    public int AffectedClientCount { get; set; }

    public string AuditAction => AuditActions.ClientDataErasureRequested;
    public string AuditTargetType => DeletedUserId is null ? AuditTargetTypes.Client : AuditTargetTypes.User;
    public Guid AuditTargetId => DeletedUserId ?? ResolvedClientId;
}

public class RequestMyDataErasureHandler(
    IAppDbContext db, ICurrentUser currentUser, IIdentityService identity, IR2Service r2,
    ILogger<RequestMyDataErasureHandler> logger)
    : IRequestHandler<RequestMyDataErasureCommand, Unit>
{
    public async Task<Unit> Handle(RequestMyDataErasureCommand command, CancellationToken ct)
    {
        // Resolve the caller's OWN client record — never an id from the request.
        Client? client = await db.Clients.FirstOrDefaultAsync(c => c.UserId == currentUser.UserId, ct);
        if (client is null && await IsOnlyAClientAsync(ct))
        {
            if (await AccountWithoutStudioErasure.TryExecuteAsync(db, identity, r2, logger, currentUser.UserId, ct))
            {
                command.DeletedUserId = currentUser.UserId;
                return Unit.Value;
            }
            // A client somewhere after all: at a studio they aren't signed in to, or one they booked at just now.
            client = await db.FindAnyClientRecordForUserAsync(currentUser.UserId, ct);
        }
        if (client is null) throw new NotFoundException(nameof(Client), currentUser.UserId);

        command.ResolvedClientId = client.Id;
        command.AffectedClientCount = await ClientDataErasure.ExecuteAsync(db, identity, r2, logger, client, ct);
        return Unit.Value;
    }

    /// <summary>The account as it is now, not only as the token has it: somebody who has just registered a studio still
    /// holds a client's token for a few minutes, and an owner's account never goes this way.</summary>
    private async Task<bool> IsOnlyAClientAsync(CancellationToken ct) =>
        currentUser.Role == "client" && !currentUser.IsImpersonating
        && await identity.GetUserRolesAsync(currentUser.UserId, ct) is ["client"];
}
