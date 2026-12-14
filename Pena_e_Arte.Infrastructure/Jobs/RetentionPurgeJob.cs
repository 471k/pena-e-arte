using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Persistence;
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
/// appointments/payments FK-reference it), deleting its Identity login too. Same cross-tenant,
/// IgnoreQueryFilters, two-pass shape as PaymentReconciliationJob — the soft-delete query filter
/// would otherwise hide exactly the rows this job must find.
/// </summary>
public class RetentionPurgeJob(
    IAppDbContext db,
    IR2Service r2,
    IIdentityService identity,
    IOptions<RetentionOptions> options,
    ILogger<RetentionPurgeJob> logger)
{
    private readonly RetentionOptions _opts = options.Value;

    public async Task RunAsync(CancellationToken ct = default)
    {
        (int formsSoft, int profilesSoft) = await SoftPurgeExpiredAsync(ct);
        (int formsHard, int formsDeferred) = await HardPurgeConsentFormsAsync(ct);
        int profilesHard = await HardPurgeClientProfilesAsync(ct);
        int anonymized = await AnonymizeErasedClientsAsync(ct);

        // One line per run, zeros included (architecture.md "Jobs: one line per run"). Each pass used to
        // log only when it did something, so a quiet day and a job that never ran looked the same — and
        // the anonymized count is the only evidence the system produces that erasure requests are carried out.
        logger.LogInformation(
            "RetentionPurgeJob finished: soft-deleted {FormsSoftDeleted} consent forms and {ProfilesSoftDeleted} client profiles past retention; " +
            "hard-purged {FormsHardPurged} consent forms ({FormsDeferred} deferred after a storage error) and {ProfilesHardPurged} client profiles " +
            "past the {GraceDays}-day grace window; anonymized {ClientsAnonymized} erased client(s)",
            formsSoft, profilesSoft, formsHard, formsDeferred, profilesHard, _opts.GracePeriodBeforeHardPurge, anonymized);
    }

    // ── Pass 1: soft-delete rows past their retention window ──────────────────────

    private async Task<(int Forms, int Profiles)> SoftPurgeExpiredAsync(CancellationToken ct)
    {
        DateTime now = DateTime.UtcNow;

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

        if (expiredForms.Count > 0 || profilesExpired > 0)
            await db.SaveChangesAsync(ct);

        return (expiredForms.Count, profilesExpired);
    }

    // ── Pass 2a: hard-purge soft-deleted consent forms (delete R2 file first) ─────

    private async Task<(int Purged, int Deferred)> HardPurgeConsentFormsAsync(CancellationToken ct)
    {
        DateTime cutoff = DateTime.UtcNow.AddDays(-_opts.GracePeriodBeforeHardPurge);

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

    private async Task<int> HardPurgeClientProfilesAsync(CancellationToken ct)
    {
        DateTime cutoff = DateTime.UtcNow.AddDays(-_opts.GracePeriodBeforeHardPurge);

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

    // ── Pass 2c: anonymize the PII of erased Clients past the grace window ─────────

    private async Task<int> AnonymizeErasedClientsAsync(CancellationToken ct)
    {
        DateTime cutoff = DateTime.UtcNow.AddDays(-_opts.GracePeriodBeforeHardPurge);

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
