using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Storage;
using Pena_e_Arte.Domain.Entities;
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
/// photos (AppointmentAttachment) and tattoo records with their files, each file first. Same cross-tenant,
/// IgnoreQueryFilters, two-pass shape as PaymentReconciliationJob — the soft-delete query filter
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

        (int formsSoft, int profilesSoft, int intakeSoft) = await SoftPurgeExpiredAsync(now, ct);
        (int formsHard, int formsDeferred) = await HardPurgeConsentFormsAsync(graceCutoff, ct);
        int profilesHard = await HardPurgeClientProfilesAsync(graceCutoff, ct);
        ClientFilePurge files = await HardPurgeClientFilesAsync(graceCutoff, ct);
        int anonymized = await AnonymizeErasedClientsAsync(graceCutoff, ct);

        // One line per run, zeros included (architecture.md "Jobs: one line per run"). Each pass used to
        // log only when it did something, so a quiet day and a job that never ran looked the same — and
        // the anonymized count is the only evidence the system produces that erasure requests are carried out.
        logger.LogInformation(
            "RetentionPurgeJob finished: soft-deleted {FormsSoftDeleted} consent forms and {ProfilesSoftDeleted} client profiles past retention; " +
            "hard-purged {FormsHardPurged} consent forms ({FormsDeferred} deferred after a storage error) and {ProfilesHardPurged} client profiles " +
            "past the {GraceDays}-day grace window; anonymized {ClientsAnonymized} erased client(s); " +
            "intake forms: soft-deleted {IntakeSoftDeleted}, hard-purged {IntakeHardPurged} ({IntakeDeferred} deferred); " +
            "booking photos: hard-purged {PhotosHardPurged} ({PhotosDeferred} deferred); " +
            "tattoo records: hard-purged {TattooHardPurged} ({TattooDeferred} deferred); " +
            "files: deleted {FilesDeleted}, kept {FilesKeptShared} another row still names, {FilesFailed} failed",
            formsSoft, profilesSoft, formsHard, formsDeferred, profilesHard, _opts.GracePeriodBeforeHardPurge, anonymized,
            intakeSoft, files.Intake.Purged, files.Intake.Deferred,
            files.Photos.Purged, files.Photos.Deferred,
            files.Tattoos.Purged, files.Tattoos.Deferred,
            files.Files.Deleted, files.Files.KeptShared, files.Files.Failed);
    }

    private readonly record struct PurgeCount(int Purged, int Deferred);

    private sealed record ClientFilePurge(PurgeCount Intake, PurgeCount Photos, PurgeCount Tattoos, FileDeletionCounts Files);

    // ── Pass 1: soft-delete rows past their retention window ──────────────────────

    private async Task<(int Forms, int Profiles, int IntakeForms)> SoftPurgeExpiredAsync(DateTime now, CancellationToken ct)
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

        // Intake forms (RUN13, D3): health answers, kept for the consent-form period from submission (or creation, for
        // a form never submitted). Interim until Legal answers L25; see RetentionOptions.IntakeForms.
        DateTime intakeCutoff = now.AddDays(-_opts.IntakeForms);
        List<IntakeForm> expiredIntake = await db.IntakeForms
            .IgnoreQueryFilters()
            .Where(i => i.DeletedAt == null && (i.SubmittedAt ?? i.CreatedAt) < intakeCutoff)
            .ToListAsync(ct);
        foreach (IntakeForm intake in expiredIntake)
            intake.DeletedAt = now;

        if (expiredForms.Count > 0 || profilesExpired > 0 || expiredIntake.Count > 0)
            await db.SaveChangesAsync(ct);

        return (expiredForms.Count, profilesExpired, expiredIntake.Count);
    }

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

    // ── Pass 2c: anonymize the PII of erased Clients past the grace window ─────────

    private async Task<int> AnonymizeErasedClientsAsync(DateTime cutoff, CancellationToken ct)
    {
        List<Client> toAnonymize = await db.Clients
            .IgnoreQueryFilters()
            .Where(c => c.ErasureRequestedAt != null && c.ErasureRequestedAt < cutoff)
            .ToListAsync(ct);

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

        foreach (Guid uid in userIdsToDelete)
            await identity.DeleteUserAsync(uid, ct);

        return toAnonymize.Count;
    }
}
