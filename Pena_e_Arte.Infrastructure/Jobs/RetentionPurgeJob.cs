using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Storage;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Two-stage data-retention job (GDPR Art. 5(1)(e) storage limitation + Art. 17 erasure).
/// Pass 1 (soft): marks consent forms past their retention window, and client profiles past the
/// body-map retention window, for deletion. Pass 2 (hard): permanently removes rows soft-deleted
/// longer than the grace window — consent forms (deleting their R2 file first) and client profiles
/// (health data: medical notes/allergies/DOB/body map) — and anonymizes the PII of any Client that
/// requested erasure past the grace window (the Client row itself can't be removed because
/// appointments/payments FK-reference it), deleting its Identity login too. RUN13: Pass 1 also expires
/// intake forms (RetentionOptions.IntakeForms), and Pass 2d removes soft-deleted intake forms, booking
/// photos (AppointmentAttachment) and tattoo records with their files, each file first. RUN16 (counsel's signed
/// answer 5.12, 16 Dec 2026): Pass 1 keeps intake forms and tattoo records for RetentionOptions.IntakeForms /
/// TattooRecords days after the client's last appointment (or the row's own date, if later), and booking photos for
/// RetentionOptions.BookingPhotos days after their appointment, or CancelledBookingPhotos days after it was cancelled.
/// MESSAGES-REST (22 Dec 2026): Pass 1 also puts away the conversations of clients whose account this job deleted before
/// conversations were part of an erasure, and photos in messages after RetentionOptions.MessagePhotos days; Pass 2 removes
/// put-away conversations with their messages, photos (each file first), and deleted team notes.
/// SUPPORT-ASSISTANT 17.1 (24 Dec 2026): Pass 2 removes support requests, with their messages and pictures, 24 months after
/// they were closed. SUPPORT-REQUEST-RETENTION (25 Dec 2026): those of an erased client go before the rest of their data, 7
/// days after the erasure request if a studio got them and 25 if TattooOS did, and pictures 12 months after the closing.
/// Same cross-tenant, IgnoreQueryFilters, two-pass shape as PaymentReconciliationJob — the soft-delete query filter
/// would otherwise hide exactly the rows this job must find.
/// </summary>
public class RetentionPurgeJob(
    IAppDbContext db,
    IR2Service r2,
    IIdentityService identity,
    IOptions<RetentionOptions> options,
    ILogger<RetentionPurgeJob> logger,
    TimeProvider time)
{
    private readonly RetentionOptions _opts = options.Value;

    public async Task RunAsync(CancellationToken ct = default)
    {
        // One instant for the whole run (RUN13: TimeProvider, so the boundary tests are exact).
        DateTime now = time.GetUtcNow().UtcDateTime;
        DateTime graceCutoff = now.AddDays(-_opts.GracePeriodBeforeHardPurge);

        SoftPurgeCounts soft = await SoftPurgeExpiredAsync(now, ct);
        (int formsHard, int formsDeferred) = await HardPurgeConsentFormsAsync(graceCutoff, ct);
        int profilesHard = await HardPurgeClientProfilesAsync(graceCutoff, ct);
        ClientFilePurge files = await HardPurgeClientFilesAsync(graceCutoff, ct);
        ConversationPurge talk = await HardPurgeConversationsAsync(graceCutoff, ct);
        int notesHard = await HardPurgeClientNotesAsync(graceCutoff, ct);
        SupportRequestPurge support = await HardPurgeSupportRequestsAsync(now, ct);
        int anonymized = await AnonymizeErasedClientsAsync(graceCutoff, support.StillHolding, ct);

        // One line per run, zeros included (architecture.md "Jobs: one line per run"). Each pass used to
        // log only when it did something, so a quiet day and a job that never ran looked the same — and
        // the anonymized count is the only evidence the system produces that erasure requests are carried out.
        logger.LogInformation(
            "RetentionPurgeJob finished: soft-deleted {FormsSoftDeleted} consent forms and {ProfilesSoftDeleted} client profiles past retention; " +
            "hard-purged {FormsHardPurged} consent forms ({FormsDeferred} deferred after a storage error) and {ProfilesHardPurged} client profiles " +
            "past the {GraceDays}-day grace window; anonymized {ClientsAnonymized} erased client(s); " +
            "intake forms: soft-deleted {IntakeSoftDeleted}, hard-purged {IntakeHardPurged} ({IntakeDeferred} deferred); " +
            "booking photos: soft-deleted {PhotosSoftDeleted}, hard-purged {PhotosHardPurged} ({PhotosDeferred} deferred); " +
            "tattoo records: soft-deleted {TattooSoftDeleted}, hard-purged {TattooHardPurged} ({TattooDeferred} deferred); " +
            "conversations: soft-deleted {ConversationsSoftDeleted} of clients deleted earlier, hard-purged {ConversationsHardPurged} with {MessagesHardPurged} message(s) ({ConversationsDeferred} deferred); " +
            "message photos: soft-deleted {MessagePhotosSoftDeleted}, hard-purged {MessagePhotosHardPurged} ({MessagePhotosDeferred} deferred); " +
            "team notes: hard-purged {NotesHardPurged}; " +
            "support requests: hard-purged {SupportRequestsClosed} closed longer than {SupportRequestDays} days, " +
            "{SupportRequestsErasedToStudio} to a studio and {SupportRequestsErasedToUs} to TattooOS of erased clients ({SupportRequestsDeferred} deferred); " +
            "pictures in support requests: deleted {RequestPicturesPurged} of requests closed longer than {RequestPictureDays} days ({RequestPicturesDeferred} deferred); " +
            "files: deleted {FilesDeleted}, kept {FilesKeptShared} another row still names, {FilesFailed} failed",
            soft.ConsentForms, soft.Profiles, formsHard, formsDeferred, profilesHard, _opts.GracePeriodBeforeHardPurge, anonymized,
            soft.IntakeForms, files.Intake.Purged, files.Intake.Deferred,
            soft.BookingPhotos, files.Photos.Purged, files.Photos.Deferred,
            soft.TattooRecords, files.Tattoos.Purged, files.Tattoos.Deferred,
            soft.Conversations, talk.Conversations.Purged, talk.Messages, talk.Conversations.Deferred,
            soft.MessagePhotos, talk.Photos.Purged, talk.Photos.Deferred,
            notesHard,
            support.Closed, _opts.ClosedSupportRequests, support.ErasedToStudio, support.ErasedToUs, support.Deferred,
            support.Pictures.Purged, _opts.SupportRequestPictures, support.Pictures.Deferred,
            files.Files.Deleted + talk.Files.Deleted + support.Files.Deleted,
            files.Files.KeptShared + talk.Files.KeptShared + support.Files.KeptShared,
            files.Files.Failed + talk.Files.Failed + support.Files.Failed);
    }

    private readonly record struct PurgeCount(int Purged, int Deferred);

    private readonly record struct SoftPurgeCounts(
        int ConsentForms, int Profiles, int IntakeForms, int TattooRecords, int BookingPhotos, int Conversations, int MessagePhotos);

    private sealed record ClientFilePurge(PurgeCount Intake, PurgeCount Photos, PurgeCount Tattoos, FileDeletionCounts Files);

    /// <param name="StillHolding">Erased people with a request that couldn't go yet. They wait with everything else.</param>
    /// <param name="Pictures">Pictures, not requests: those deleted on time from requests that stay.</param>
    private sealed record SupportRequestPurge(
        int Closed, int ErasedToStudio, int ErasedToUs, int Deferred, IReadOnlySet<Guid> StillHolding, PurgeCount Pictures, FileDeletionCounts Files);

    private sealed record ConversationPurge(PurgeCount Conversations, int Messages, PurgeCount Photos, FileDeletionCounts Files);

    // ── Pass 1: soft-delete rows past their retention window ──────────────────────

    private async Task<SoftPurgeCounts> SoftPurgeExpiredAsync(DateTime now, CancellationToken ct)
    {
        // IgnoreQueryFilters: retention runs platform-wide across every tenant, and the
        // soft-delete filter (DeletedAt == null) would otherwise hide the rows to expire.
        // Same justified cross-tenant sweep precedent as PaymentReconciliationJob.
        DateTime consentCutoff = now.AddDays(-_opts.ConsentForms);
        List<ConsentForm> expiredForms = await db.ConsentForms
            .IgnoreQueryFilters()
            .Where(c => c.DeletedAt == null && (c.SignedAt ?? c.CreatedAt) < consentCutoff)
            .ToListAsync(ct);

        foreach (ConsentForm form in expiredForms)
            form.DeletedAt = now;

        // Client profiles (body map + medical notes/allergies/DOB) are retained relative to the
        // client's LAST appointment (or the profile's creation, if they never booked). One grouped
        // query for the last-appointment date per client, then filter in memory — no N+1.
        // DeletedAt == null: a deleted appointment is not activity. Without it, a client whose appointments
        // were all deleted would look active forever and their health data would never expire. Latent on
        // 17 Nov 2026: nothing in the code soft-deletes an appointment yet. It holds the moment something does.
        DateTime bodyMapCutoff = now.AddDays(-_opts.BodyMaps);
        Dictionary<Guid, DateTime> lastApptByClient = await db.Appointments
            .IgnoreQueryFilters()
            .Where(a => a.DeletedAt == null)
            .GroupBy(a => a.ClientId)
            .Select(g => new { ClientId = g.Key, Last = g.Max(a => a.Date) })
            .ToDictionaryAsync(x => x.ClientId, x => x.Last, ct);

        List<ClientProfile> liveProfiles = await db.ClientProfiles
            .IgnoreQueryFilters()
            .Where(p => p.DeletedAt == null)
            .ToListAsync(ct);

        int profilesExpired = 0;
        foreach (ClientProfile profile in liveProfiles)
        {
            DateTime lastActivity = lastApptByClient.TryGetValue(profile.ClientId, out DateTime last)
                ? last
                : profile.CreatedAt;
            if (lastActivity < bodyMapCutoff)
            {
                profile.DeletedAt = now;
                profilesExpired++;
            }
        }

        // Intake forms and tattoo records (RUN16, counsel 5.12): 7 years after the client's last appointment or account
        // closure. Closure here is the erasure request (Client.ErasureRequestedAt), which already soft-deletes both at
        // once (ClientDataErasure, RUN13), so the clock only needs the last appointment. Archiving a client
        // (Client.ArchivedAt) is a reversible list tidy-up with no retention meaning, so it doesn't start the clock.
        // The row's own date counts too, when it is later: a form filled in, or a record written, after the last
        // appointment is kept the full period from that date (never shorter than RUN13's interim basis).
        // The SQL keeps only rows whose own date is already past the cutoff; the last appointment is checked in memory.
        DateTime intakeCutoff = now.AddDays(-_opts.IntakeForms);
        List<IntakeForm> oldIntake = await db.IntakeForms
            .IgnoreQueryFilters()
            .Where(i => i.DeletedAt == null && (i.SubmittedAt ?? i.CreatedAt) < intakeCutoff)
            .ToListAsync(ct);
        int intakeExpired = 0;
        foreach (IntakeForm intake in oldIntake.Where(i => !HasAppointmentSince(lastApptByClient, i.ClientId, intakeCutoff)))
        {
            intake.DeletedAt = now;
            intakeExpired++;
        }

        DateTime tattooCutoff = now.AddDays(-_opts.TattooRecords);
        List<TattooRecord> oldTattoos = await db.TattooRecords
            .IgnoreQueryFilters()
            .Where(t => t.DeletedAt == null && t.CompletedAt < tattooCutoff)
            .ToListAsync(ct);
        int tattoosExpired = 0;
        foreach (TattooRecord record in oldTattoos.Where(t => !HasAppointmentSince(lastApptByClient, t.ClientId, tattooCutoff)))
        {
            record.DeletedAt = now;
            tattoosExpired++;
        }

        // Booking photos (RUN16, counsel 5.12): 12 months after the appointment; 30 days after a booking that was
        // cancelled and never took place. CancelAppointmentCommand is the only writer of Cancelled and stamps UpdatedAt
        // with it, so UpdatedAt is the cancellation date; a later edit can only move it forward (kept longer, never
        // shorter). A no-show did take a slot and can be disputed, so it follows the 12 months.
        DateTime photoCutoff = now.AddDays(-_opts.BookingPhotos);
        DateTime cancelledPhotoCutoff = now.AddDays(-_opts.CancelledBookingPhotos);
        List<AppointmentAttachment> expiredPhotos = await db.AppointmentAttachments
            .IgnoreQueryFilters()
            .Where(a => a.DeletedAt == null
                && (a.Appointment.Status == AppointmentStatus.Cancelled
                    ? a.Appointment.UpdatedAt < cancelledPhotoCutoff
                    : a.Appointment.Date < photoCutoff))
            .ToListAsync(ct);
        foreach (AppointmentAttachment photo in expiredPhotos)
            photo.DeletedAt = now;

        // Photos in messages (MESSAGES-REST, P2): 12 months after they were sent, whatever became of the message.
        DateTime messagePhotoCutoff = now.AddDays(-_opts.MessagePhotos);
        List<ChatMessagePhoto> expiredMessagePhotos = await db.ChatMessagePhotos
            .IgnoreQueryFilters()
            .Where(p => p.DeletedAt == null && p.CreatedAt < messagePhotoCutoff)
            .ToListAsync(ct);
        foreach (ChatMessagePhoto photo in expiredMessagePhotos)
            photo.DeletedAt = now;

        int conversationsPutAway = await SoftDeleteConversationsOfDeletedClientsAsync(now, ct);

        if (expiredForms.Count > 0 || profilesExpired > 0 || intakeExpired > 0 || tattoosExpired > 0 || expiredPhotos.Count > 0
            || conversationsPutAway > 0 || expiredMessagePhotos.Count > 0)
            await db.SaveChangesAsync(ct);

        return new SoftPurgeCounts(
            expiredForms.Count, profilesExpired, intakeExpired, tattoosExpired, expiredPhotos.Count, conversationsPutAway,
            expiredMessagePhotos.Count);
    }

    /// <summary>
    /// Clients whose account was deleted before 22 Dec 2026 left their conversations behind: the erasure didn't know them,
    /// and this job then emptied <c>Client.UserId</c>, so nothing links the two any more. That gap is how they are found: a
    /// conversation whose client side has no Client row with that login in that studio, soft-deleted rows included. This job
    /// is the only code that empties the column, and a client can't write without a row. Marks them; the caller saves.
    /// </summary>
    // IgnoreQueryFilters: usage #68, the cross-tenant sweep of this job. See architecture.md.
    private async Task<int> SoftDeleteConversationsOfDeletedClientsAsync(DateTime now, CancellationToken ct)
    {
        List<Conversation> leftBehind = await db.Conversations
            .IgnoreQueryFilters()
            .Where(c => c.DeletedAt == null
                && ((c.ParticipantARole == "client"
                        && !db.Clients.Any(x => x.StudioId == c.StudioId && x.UserId == c.ParticipantAUserId))
                    || (c.ParticipantBRole == "client"
                        && !db.Clients.Any(x => x.StudioId == c.StudioId && x.UserId == c.ParticipantBUserId))))
            .ToListAsync(ct);
        if (leftBehind.Count == 0) return 0;

        List<Guid> ids = leftBehind.Select(c => c.Id).ToList();
        List<ChatMessage> messages = await db.ChatMessages
            .IgnoreQueryFilters()
            .Where(m => ids.Contains(m.ConversationId) && m.DeletedAt == null)
            .ToListAsync(ct);
        foreach (Conversation conversation in leftBehind)
            conversation.DeletedAt = now;
        foreach (ChatMessage message in messages)
            message.DeletedAt = now;
        return leftBehind.Count;
    }

    /// <summary>True when the client has a (not deleted) appointment on or after <paramref name="cutoff"/>: its intake
    /// forms and tattoo records are still inside their period, counted from that appointment.</summary>
    private static bool HasAppointmentSince(Dictionary<Guid, DateTime> lastApptByClient, Guid clientId, DateTime cutoff) =>
        lastApptByClient.TryGetValue(clientId, out DateTime last) && last >= cutoff;

    // ── Pass 2a: hard-purge soft-deleted consent forms (delete R2 file first) ─────

    private async Task<(int Purged, int Deferred)> HardPurgeConsentFormsAsync(DateTime cutoff, CancellationToken ct)
    {
        List<ConsentForm> purgeable = await db.ConsentForms
            .IgnoreQueryFilters()
            .Where(c => c.DeletedAt != null && c.DeletedAt < cutoff)
            .ToListAsync(ct);

        int purged = 0;
        int deferred = 0;
        foreach (ConsentForm form in purgeable)
        {
            if (!string.IsNullOrEmpty(form.FileUrl))
            {
                try
                {
                    // Object key is deterministic from the form (see SignConsentFormHandler).
                    // From both buckets (RUN10): the row names one, but a copy may exist in the other while files move
                    // to private storage, and an erased form must not survive there. Deleting a missing key succeeds.
                    string key = $"consent/{form.StudioId}/{form.Id}.pdf";
                    await r2.DeleteAsync(StorageBucket.Public, key, ct);
                    if (r2.TryParse(form.FileUrl) is { Bucket: StorageBucket.Private } || r2.BucketFor(key) == StorageBucket.Private)
                        await r2.DeleteAsync(StorageBucket.Private, key, ct);
                }
                catch (Exception ex)
                {
                    // One storage failure must not block the whole run. Log the id only
                    // (never PII); the row stays and the next run retries it.
                    logger.LogWarning(ex,
                        "RetentionPurgeJob could not delete the R2 object for consent form {FormId}; will retry next run",
                        form.Id);
                    deferred++;
                    continue;
                }
            }

            db.ConsentForms.Remove(form);
            purged++;
        }

        if (purged > 0)
            await db.SaveChangesAsync(ct);

        return (purged, deferred);
    }

    // ── Pass 2b: hard-purge soft-deleted client profiles (the actual health data) ─

    private async Task<int> HardPurgeClientProfilesAsync(DateTime cutoff, CancellationToken ct)
    {
        // BodyMap is a value object of plain location strings (no R2 images), so there is no
        // storage object to delete before removing the row — physically removing the ClientProfile
        // takes MedicalNotes/Allergies/DateOfBirth/BodyMap with it.
        List<ClientProfile> purgeable = await db.ClientProfiles
            .IgnoreQueryFilters()
            .Where(p => p.DeletedAt != null && p.DeletedAt < cutoff)
            .ToListAsync(ct);

        if (purgeable.Count == 0) return 0;

        db.ClientProfiles.RemoveRange(purgeable);
        await db.SaveChangesAsync(ct);
        return purgeable.Count;
    }

    // ── Pass 2d: hard-purge intake forms, booking photos and tattoo records (files first) ─
    // RUN13 (D1/D2). Rows soft-deleted by an erasure request, by Pass 1 (intake forms), or by
    // DeleteTattooRecordCommand, past the grace window. Exactly like Pass 2a: every file of a row is
    // deleted before the row, and a row whose file delete fails stays for the next run. A file another
    // row still names (a draft and its booking share photos; any column could name any object before
    // RUN10) is left in place: PersonalFileDeletion.

    private async Task<ClientFilePurge> HardPurgeClientFilesAsync(DateTime cutoff, CancellationToken ct)
    {
        List<IntakeForm> intake = await db.IntakeForms
            .IgnoreQueryFilters()
            .Where(i => i.DeletedAt != null && i.DeletedAt < cutoff)
            .ToListAsync(ct);
        List<AppointmentAttachment> photos = await db.AppointmentAttachments
            .IgnoreQueryFilters()
            .Where(a => a.DeletedAt != null && a.DeletedAt < cutoff)
            .ToListAsync(ct);
        List<TattooRecord> tattoos = await db.TattooRecords
            .IgnoreQueryFilters()
            .Where(t => t.DeletedAt != null && t.DeletedAt < cutoff)
            .ToListAsync(ct);

        FileDeletionCounts files = new();
        if (intake.Count == 0 && photos.Count == 0 && tattoos.Count == 0)
            return new ClientFilePurge(default, default, default, files);

        HashSet<Guid> removing = [.. intake.Select(i => i.Id), .. photos.Select(p => p.Id), .. tattoos.Select(t => t.Id)];
        IReadOnlySet<string> namedElsewhere = await PersonalFileDeletion.KeysNamedElsewhereAsync(db, r2, removing, ct);

        PurgeCount intakeCount = await PurgeRowsAsync(intake, i => [i.FileUrl], i => db.IntakeForms.Remove(i),
            "intake form", namedElsewhere, files, ct);
        PurgeCount photoCount = await PurgeRowsAsync(photos, p => [p.ImageUrl], p => db.AppointmentAttachments.Remove(p),
            "booking photo", namedElsewhere, files, ct);
        PurgeCount tattooCount = await PurgeRowsAsync(tattoos, t => t.PhotoUrls.Select(u => (string?)u),
            t => db.TattooRecords.Remove(t), "tattoo record", namedElsewhere, files, ct);

        if (intakeCount.Purged + photoCount.Purged + tattooCount.Purged > 0)
            await db.SaveChangesAsync(ct);

        return new ClientFilePurge(intakeCount, photoCount, tattooCount, files);
    }

    private async Task<PurgeCount> PurgeRowsAsync<TRow>(
        List<TRow> rows, Func<TRow, IEnumerable<string?>> filesOf, Action<TRow> remove, string kind,
        IReadOnlySet<string> namedElsewhere, FileDeletionCounts files, CancellationToken ct)
        where TRow : TenantEntity
    {
        int purged = 0;
        int deferred = 0;
        foreach (TRow row in rows)
        {
            if (!await PersonalFileDeletion.TryDeleteAsync(r2, filesOf(row), namedElsewhere, files, ct))
            {
                // The id only (never PII, never the key): the row stays and the next run retries its files.
                logger.LogWarning(
                    "RetentionPurgeJob could not delete a file of {Kind} {RowId}; will retry next run", kind, row.Id);
                deferred++;
                continue;
            }
            remove(row);
            purged++;
        }
        return new PurgeCount(purged, deferred);
    }

    // ── Pass 2e: hard-purge photos in messages and soft-deleted conversations ──────
    // MESSAGES-REST. A photo's file goes before its row, as in Pass 2d. A conversation takes its messages and photo rows
    // with it (the foreign keys' cascade, whatever their own DeletedAt), so all its files have to be gone first: with one
    // that can't be deleted, the whole conversation waits for the next run. The messages are counted for the log line.

    private async Task<ConversationPurge> HardPurgeConversationsAsync(DateTime cutoff, CancellationToken ct)
    {
        List<Conversation> purgeable = await db.Conversations
            .IgnoreQueryFilters()
            .Where(c => c.DeletedAt != null && c.DeletedAt < cutoff)
            .ToListAsync(ct);
        List<Guid> conversationIds = purgeable.Select(c => c.Id).ToList();
        List<ChatMessagePhoto> photos = await db.ChatMessagePhotos
            .IgnoreQueryFilters()
            .Where(p => (p.DeletedAt != null && p.DeletedAt < cutoff) || conversationIds.Contains(p.ConversationId))
            .ToListAsync(ct);

        FileDeletionCounts files = new();
        PurgeCount photoCount = default;
        HashSet<Guid> gone = [];
        if (photos.Count > 0)
        {
            IReadOnlySet<string> namedElsewhere = await PersonalFileDeletion.KeysNamedElsewhereAsync(
                db, r2, photos.Select(p => p.Id).ToHashSet(), ct);
            photoCount = await PurgeRowsAsync(photos, p => [p.ImageUrl], p => { db.ChatMessagePhotos.Remove(p); gone.Add(p.Id); },
                "message photo", namedElsewhere, files, ct);
            if (photoCount.Purged > 0) await db.SaveChangesAsync(ct);
        }
        HashSet<Guid> waiting = photos.Where(p => !gone.Contains(p.Id)).Select(p => p.ConversationId).ToHashSet();
        int deferred = purgeable.RemoveAll(c => waiting.Contains(c.Id));
        if (purgeable.Count == 0) return new ConversationPurge(new PurgeCount(0, deferred), 0, photoCount, files);

        List<Guid> ids = purgeable.Select(c => c.Id).ToList();
        int messages = await db.ChatMessages
            .IgnoreQueryFilters()
            .CountAsync(m => ids.Contains(m.ConversationId), ct);

        db.Conversations.RemoveRange(purgeable);
        await db.SaveChangesAsync(ct);
        return new ConversationPurge(new PurgeCount(purgeable.Count, deferred), messages, photoCount, files);
    }

    // ── Pass 2f: hard-purge team notes ─────────────────────────────────────────────
    // MESSAGES-REST (P4). Deleted by the team or with the client's data. The second half of the condition is for a note
    // saved in the same moment as the erasure request, which nothing had marked: no note outlives the client's data.

    private async Task<int> HardPurgeClientNotesAsync(DateTime cutoff, CancellationToken ct)
    {
        List<ClientNote> purgeable = await db.ClientNotes
            .IgnoreQueryFilters()
            .Where(n => (n.DeletedAt != null && n.DeletedAt < cutoff)
                || (n.Client.ErasureRequestedAt != null && n.Client.ErasureRequestedAt < cutoff))
            .ToListAsync(ct);
        if (purgeable.Count == 0) return 0;

        db.ClientNotes.RemoveRange(purgeable);
        await db.SaveChangesAsync(ct);
        return purgeable.Count;
    }

    // ── Pass 2g: hard-purge support requests ───────────────────────────────────────
    // SUPPORT-ASSISTANT 17.1 (P12). Two reasons to go: closed longer than the period, or sent as a client by someone who
    // asked for erasure. What a person wrote as an artist or an owner belongs to that work and only follows the first.
    // The messages go with their request (cascade). A bug report or an idea is no support request and stays.
    // SUPPORT-REQUEST-RETENTION (25 Dec 2026): an erased client's requests have two periods of their own, by who got them,
    // and both end before the grace period does. That is on purpose: an owner can still cancel the erasure for 30 days, and
    // what has gone by then stays gone.
    // This runs BEFORE the anonymization: that empties Client.UserId, and nothing links a person to a request after it. So
    // someone with a request that couldn't go (a file that couldn't be deleted) isn't anonymized in this run either.

    private async Task<SupportRequestPurge> HardPurgeSupportRequestsAsync(DateTime now, CancellationToken ct)
    {
        DateTime closedCutoff = now.AddDays(-_opts.ClosedSupportRequests);
        HashSet<Guid> dueToStudio = await ErasedSinceAsync(_opts.ErasedClientRequestsToStudio);
        HashSet<Guid> dueToUs = await ErasedSinceAsync(_opts.ErasedClientRequestsToUs);
        // FeedbackReport has no query filter.
        List<FeedbackReport> purgeable = await db.FeedbackReports
            .Where(r => r.Type == FeedbackType.SupportRequest
                && (r.ResolvedAt < closedCutoff
                    || (r.SubmitterRole == ClientRole && r.SubmitterUserId != null
                        && ((r.RoutedTo == SupportRoute.StudioOwner && dueToStudio.Contains(r.SubmitterUserId.Value))
                            || (r.RoutedTo != SupportRoute.StudioOwner && dueToUs.Contains(r.SubmitterUserId.Value))))))
            .ToListAsync(ct);

        FileDeletionCounts files = new();
        IReadOnlySet<string> namedElsewhere = purgeable.Any(r => r.AttachmentUrls.Count > 0)
            ? await PersonalFileDeletion.KeysNamedElsewhereAsync(db, r2, purgeable.Select(r => r.Id).ToHashSet(), ct)
            : new HashSet<string>();
        int closed = 0;
        int erasedToStudio = 0;
        int erasedToUs = 0;
        int deferred = 0;
        HashSet<Guid> stillHolding = [];
        foreach (FeedbackReport request in purgeable)
        {
            bool wentToStudio = request.RoutedTo == SupportRoute.StudioOwner;
            bool isErased = request.SubmitterRole == ClientRole && request.SubmitterUserId is Guid sender
                && (wentToStudio ? dueToStudio : dueToUs).Contains(sender);
            if (!await PersonalFileDeletion.TryDeleteAsync(r2, request.AttachmentUrls, namedElsewhere, files, ct))
            {
                logger.LogWarning(
                    "RetentionPurgeJob could not delete a file of support request {RowId}; will retry next run", request.Id);
                deferred++;
                if (isErased) stillHolding.Add(request.SubmitterUserId!.Value);
                continue;
            }
            db.FeedbackReports.Remove(request);
            if (!isErased) closed++;
            else if (wentToStudio) erasedToStudio++;
            else erasedToUs++;
        }
        if (closed + erasedToStudio + erasedToUs > 0) await db.SaveChangesAsync(ct);

        PurgeCount pictures = await HardPurgeRequestPicturesAsync(now, purgeable.Select(r => r.Id).ToHashSet(), files, ct);
        return new SupportRequestPurge(closed, erasedToStudio, erasedToUs, deferred, stillHolding, pictures, files);

        // Whose erasure request is this many days old. Never later than the grace period, whatever the setting says: the
        // anonymization after it empties the link, and then nobody would find these requests any more.
        async Task<HashSet<Guid>> ErasedSinceAsync(int days)
        {
            DateTime cutoff = now.AddDays(-Math.Min(days, _opts.GracePeriodBeforeHardPurge));
            // IgnoreQueryFilters: usage #68, the cross-tenant sweep of this job. See architecture.md.
            return await db.Clients
                .IgnoreQueryFilters()
                .Where(c => c.UserId != null && c.ErasureRequestedAt != null && c.ErasureRequestedAt < cutoff)
                .Select(c => c.UserId!.Value)
                .ToHashSetAsync(ct);
        }
    }

    // The pictures go a year before their request does. The request says how many there were, so its text still makes sense.
    // A file that couldn't be deleted keeps the request as it is: the next run tries them all again.
    private async Task<PurgeCount> HardPurgeRequestPicturesAsync(
        DateTime now, IReadOnlySet<Guid> alreadyTried, FileDeletionCounts files, CancellationToken ct)
    {
        DateTime cutoff = now.AddDays(-_opts.SupportRequestPictures);
        // Whether there are files is in a JSON column, so that is asked here and not in the database.
        List<Guid> withPictures = (await db.FeedbackReports.AsNoTracking()
                .Where(r => r.Type == FeedbackType.SupportRequest && r.ResolvedAt < cutoff && r.RemovedPictureCount == 0)
                .Select(r => new { r.Id, r.AttachmentUrls })
                .ToListAsync(ct))
            .Where(r => r.AttachmentUrls.Count > 0 && !alreadyTried.Contains(r.Id))
            .Select(r => r.Id)
            .ToList();
        if (withPictures.Count == 0) return default;

        List<FeedbackReport> requests = await db.FeedbackReports.Where(r => withPictures.Contains(r.Id)).ToListAsync(ct);
        IReadOnlySet<string> namedElsewhere = await PersonalFileDeletion.KeysNamedElsewhereAsync(db, r2, withPictures.ToHashSet(), ct);
        int purged = 0;
        int deferred = 0;
        foreach (FeedbackReport request in requests)
        {
            int count = request.AttachmentUrls.Count;
            if (!await PersonalFileDeletion.TryDeleteAsync(r2, request.AttachmentUrls, namedElsewhere, files, ct))
            {
                logger.LogWarning(
                    "RetentionPurgeJob could not delete a picture of support request {RowId}; will retry next run", request.Id);
                deferred += count;
                continue;
            }
            request.ForgetPictures();
            purged += count;
        }
        if (purged > 0) await db.SaveChangesAsync(ct);
        return new PurgeCount(purged, deferred);
    }

    private const string ClientRole = "client";

    // ── Pass 2c: anonymize the PII of erased Clients past the grace window ─────────

    private async Task<int> AnonymizeErasedClientsAsync(DateTime cutoff, IReadOnlySet<Guid> waiting, CancellationToken ct)
    {
        List<Client> toAnonymize = await db.Clients
            .IgnoreQueryFilters()
            .Where(c => c.ErasureRequestedAt != null && c.ErasureRequestedAt < cutoff)
            .ToListAsync(ct);
        toAnonymize.RemoveAll(c => c.UserId is Guid id && waiting.Contains(id));

        if (toAnonymize.Count == 0) return 0;

        // The Client row can't be removed (appointments/payments FK-reference it with RESTRICT), so
        // scrub its PII in place. Capture the Identity user id before nulling it, to delete the login.
        List<Guid> userIdsToDelete = [];
        foreach (Client client in toAnonymize)
        {
            if (client.UserId is Guid uid) userIdsToDelete.Add(uid);

            client.FirstName = "Deleted";
            client.LastName = "User";
            client.Email = $"deleted-{client.Id:N}@erased.invalid"; // unique, non-routable
            client.Phone = null;
            client.UserId = null;
            client.ErasureRequestedAt = null; // anonymization complete — don't reprocess next run
        }

        await db.SaveChangesAsync(ct);

        // Their chats with the assistant went when they asked; this takes any that were still being written then.
        await db.SupportConversations
            .Where(c => c.UserId != null && userIdsToDelete.Contains(c.UserId.Value))
            .ExecuteDeleteAsync(ct);
        await SupportScreenshots.RemoveAsync(
            db, r2, await db.SupportScreenshots.Where(s => s.UserId != null && userIdsToDelete.Contains(s.UserId.Value)).ToListAsync(ct), ct);
        await db.SaveChangesAsync(ct);

        foreach (Guid uid in userIdsToDelete)
            await identity.DeleteUserAsync(uid, ct);

        return toAnonymize.Count;
    }
}
