using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Daily sweep of R2 objects under "appointments/guest-pending/" — the anonymous presign
/// endpoint (GetPresignedGuestUploadUrlHandler) lets any visitor generate a write URL with zero
/// account cost, so an abandoned booking form leaves orphaned images with nothing else to clean
/// them up. Deletes anything older than 48h whose key is not referenced by any
/// AppointmentAttachment.ImageUrl or BookingDraftAttachment.ImageUrl, in both buckets (RUN10). The pre-existing authenticated "appointments/pending/" prefix
/// has the identical latent gap (no cleanup job for it either) — deliberately NOT fixed here,
/// since that gap predates this feature and isn't made worse by it; only the new anonymous
/// prefix — new attack surface this prompt introduces — gets a job. See architecture.md's
/// 2026-08-31 log entry.
/// </summary>
public class GuestPendingUploadCleanupJob(
    IAppDbContext db,
    IR2Service r2,
    ILogger<GuestPendingUploadCleanupJob> logger)
{
    private const string Prefix = StorageFolders.GuestPendingPrefix;
    private static readonly TimeSpan MinAge = TimeSpan.FromHours(48);

    public async Task RunAsync(CancellationToken ct = default)
    {
        List<(StorageBucket Bucket, R2ObjectInfo Object)> objects = [];
        foreach (StorageBucket bucket in (StorageBucket[])[StorageBucket.Public, StorageBucket.Private])
            objects.AddRange((await r2.ListByPrefixAsync(bucket, Prefix, ct)).Select(o => (bucket, o)));

        DateTime cutoff = DateTime.UtcNow - MinAge;
        List<(StorageBucket Bucket, R2ObjectInfo Object)> candidates =
            objects.Where(o => o.Object.LastModified < cutoff).ToList();
        if (candidates.Count == 0)
        {
            logger.LogInformation(
                "GuestPendingUploadCleanupJob listed {Listed} objects, none older than 48h; deleted 0",
                objects.Count);
            return;
        }

        HashSet<string> referencedKeys = await ReferencedKeysAsync(ct);

        int deleted = 0, failed = 0;
        foreach ((StorageBucket bucket, R2ObjectInfo obj) in candidates)
        {
            if (referencedKeys.Contains(obj.Key)) continue;

            try
            {
                await r2.DeleteAsync(bucket, obj.Key, ct);
                deleted++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One storage failure must not block the rest of the sweep; the object is retried on the next run.
                // The type only: a storage exception's message can quote the key, and keys are never logged.
                failed++;
                logger.LogWarning(
                    "GuestPendingUploadCleanupJob could not delete one orphaned object ({ExceptionType}); will retry next run",
                    ex.GetType().Name);
            }
        }

        logger.LogInformation(
            "GuestPendingUploadCleanupJob listed {Listed} objects, {Scanned} older than 48h, deleted {Deleted} orphaned guest-pending uploads, {Failed} failed",
            objects.Count, candidates.Count, deleted, failed);
    }

    /// <summary>
    /// The guest-pending keys any booking or saved draft still points at, matched by KEY and never by address: a row
    /// may hold the current public address, an older one, or the private form, and during the move to private storage
    /// (RUN10) the object and the row's address disagree for a moment. Matching addresses would then delete a file in
    /// use. The read is the same size as the listing: both grow with the number of guest photos.
    /// </summary>
    private async Task<HashSet<string>> ReferencedKeysAsync(CancellationToken ct)
    {
        const string marker = "/" + Prefix;

        // Cross-tenant, IgnoreQueryFilters: this Hangfire job runs with no request/tenant scope
        // at all, and a guest-pending upload isn't attached to any studio's tenant yet at the
        // time this check needs to run — same class as AppointmentReminderJob/etc. (approved
        // exception #36). Soft-deleted rows count: they still point at their photos.
        List<string> values = await db.AppointmentAttachments
            .IgnoreQueryFilters()
            .Where(a => a.ImageUrl.Contains(marker))
            .Select(a => a.ImageUrl)
            .ToListAsync(ct);
        // A guest whose email already has an account gets their booking kept as a draft for seven days (C05), longer
        // than this job's 48 hours, with these same photos.
        values.AddRange(await db.BookingDraftAttachments
            .IgnoreQueryFilters()
            .Where(a => a.ImageUrl.Contains(marker))
            .Select(a => a.ImageUrl)
            .ToListAsync(ct));

        return values.Select(KeyOf).ToHashSet(StringComparer.Ordinal);

        static string KeyOf(string value)
        {
            string key = value[(value.IndexOf(marker, StringComparison.OrdinalIgnoreCase) + 1)..];
            int end = key.IndexOfAny(['?', '#']);
            return end < 0 ? key : key[..end];
        }
    }
}
