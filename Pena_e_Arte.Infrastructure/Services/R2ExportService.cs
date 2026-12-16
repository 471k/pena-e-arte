using System.Security.Cryptography;
using System.Text;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// Deliberately uses two separate IAmazonS3 clients on two separate credentials — sourceS3
/// (the app's primary token, read-only here) and backupS3 (a dedicated token scoped only to
/// the backup bucket, injected via the "r2-backup" DI key) — rather than R2's server-side
/// CopyObject, which would need one credential with access to both buckets. See R2Options.
/// <para>RUN16 (counsel 5.11 (3)): file backups are kept for 30 days. After a bucket is copied, every backup copy whose
/// live file is gone gets a <see cref="BackupObjectExpiry"/> row the first night it is seen missing, and is deleted from
/// the backup bucket <see cref="RetentionOptions.FileBackups"/> days later; a file that comes back clears its row. Fail
/// safe: expiry for a bucket runs only after its live listing finished (an error listing it throws before expiry, as
/// before), never when every copy failed, never when the live listing came back empty, and an error in the expiry step
/// itself is logged and skipped for that night without failing the backup.</para>
/// </summary>
public class R2ExportService(
    IAmazonS3 sourceS3,
    [FromKeyedServices("r2-backup")] IAmazonS3 backupS3,
    IOptions<R2Options> options,
    IAppDbContext db,
    IOptions<RetentionOptions> retention,
    TimeProvider time,
    ILogger<R2ExportService> logger) : IR2ExportService
{
    private readonly R2Options _opts = options.Value;
    private readonly int _backupDays = retention.Value.FileBackups;

    public async Task<R2ExportResult> RunAsync(CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(_opts.BackupBucketName))
        {
            logger.LogWarning(
                "CloudflareR2:BackupBucketName not configured — skipping R2 export run. See docs/infra/backup-dr-runbook.md.");
            return new R2ExportResult(0, 0, 0);
        }

        R2ExportResult total = await ExportBucketAsync(_opts.BucketName, backupPrefix: string.Empty, "public", ct);
        if (!string.IsNullOrWhiteSpace(_opts.PrivateBucketName))
        {
            R2ExportResult priv = await ExportBucketAsync(_opts.PrivateBucketName, PrivateBackupPrefix, "private", ct);
            total = new R2ExportResult(
                total.Copied + priv.Copied, total.Skipped + priv.Skipped, total.Failed + priv.Failed,
                total.Expired + priv.Expired);
        }

        return total;
    }

    /// <summary>RUN10: private files are backed up under this folder of the same backup bucket, so a restore knows which
    /// bucket each came from. No public key starts with it: those start with a studio id or a fixed folder.</summary>
    internal const string PrivateBackupPrefix = "private/";

    /// <param name="label">"public" or "private", for the per-bucket log line (RUN12): R2ExportJob's summary adds both
    /// buckets together, so it alone can't show that the private copy ran. The label, never the bucket's name.</param>
    private async Task<R2ExportResult> ExportBucketAsync(string bucketName, string backupPrefix, string label, CancellationToken ct)
    {
        int copied = 0, skipped = 0, failed = 0;
        string? continuationToken = null;
        // RUN16: every live file's backup key, for the expiry step after the copy.
        HashSet<string> liveBackupKeys = new(StringComparer.Ordinal);

        do
        {
            ListObjectsV2Response page = await sourceS3.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = bucketName,
                ContinuationToken = continuationToken,
            }, ct);

            foreach (S3Object obj in page.S3Objects ?? [])
            {
                liveBackupKeys.Add(backupPrefix + obj.Key);
                try
                {
                    if (await NeedsCopyAsync(obj, backupPrefix + obj.Key, ct))
                    {
                        await DownloadThenUploadAsync(bucketName, obj.Key, backupPrefix + obj.Key, ct);
                        copied++;
                    }
                    else
                    {
                        skipped++;
                    }
                }
                catch (Exception ex)
                {
                    // One object's copy failure must not abort the run — same reasoning as
                    // GuestPendingUploadCleanupJob's per-object try/catch. Retried next run
                    // since NeedsCopyAsync will still see it as missing/stale.
                    failed++;
                    // The type only: a storage exception's message can quote the key, and keys are never logged.
                    logger.LogWarning(
                        "R2ExportService failed to copy one object ({ExceptionType}); will retry next run", ex.GetType().Name);
                }
            }

            continuationToken = page.IsTruncated == true ? page.NextContinuationToken : null;
        } while (continuationToken is not null);

        bool allFailed = failed > 0 && copied == 0 && skipped == 0;
        BackupExpiry expiry = allFailed ? BackupExpiry.Skipped : await ExpireBackupsAsync(backupPrefix, label, liveBackupKeys, ct);

        // Before the all-failed check below, so a bucket that fails entirely still leaves its line.
        logger.LogInformation(
            "R2ExportService {ExportBucket} bucket: {Copied} copied, {Skipped} already up to date, {Failed} failed, " +
            "expired: {Expired} ({BackupsWaiting} backup(s) of removed files waiting, {ExpiryFailed} failed to delete{ExpirySkipped})",
            label, copied, skipped, failed, expiry.Expired, expiry.Waiting, expiry.Failed, expiry.Ran ? "" : ", expiry skipped");

        // Per-object failures are swallowed above so one bad object never aborts the run — but
        // that means a systemic problem (backup bucket deleted, API token lost access) would
        // otherwise degrade to "every object fails, every night, forever" with nothing but
        // WARNING-level logs nobody watches. Throwing here when literally everything failed (as
        // opposed to occasional flakiness) surfaces it as a real Hangfire Failed job, which
        // HangfireJobOutcomeLogFilter logs and the alerting-runbook's Hangfire rule can page on.
        if (allFailed)
        {
            throw new InvalidOperationException(
                $"R2ExportService: all {failed} object(s) failed to copy — likely a systemic issue (backup bucket missing, credentials lost access), not per-object flakiness. See warning logs above for the exception types.");
        }

        return new R2ExportResult(copied, skipped, failed, expiry.Expired);
    }

    private readonly record struct BackupExpiry(bool Ran, int Expired, int Waiting, int Failed)
    {
        public static BackupExpiry Skipped => new(false, 0, 0, 0);
    }

    /// <summary>
    /// RUN16: the backup copies of this bucket (the private ones live under <see cref="PrivateBackupPrefix"/>, the public
    /// ones are every other key) whose live file is gone. First seen missing: a row starts the clock. Missing for
    /// <see cref="RetentionOptions.FileBackups"/> days or more: the copy is deleted and its row removed. A row whose copy
    /// is live again (restored) or no longer in the backup is removed, so a restored file is never purged.
    /// Counts only in logs: never a key or a bucket name.
    /// </summary>
    private async Task<BackupExpiry> ExpireBackupsAsync(
        string backupPrefix, string label, HashSet<string> liveBackupKeys, CancellationToken ct)
    {
        try
        {
            List<string> backupKeys = await ListBackupKeysAsync(backupPrefix, ct);
            List<string> missing = backupKeys.Where(k => !liveBackupKeys.Contains(k)).ToList();

            // An empty live listing with copies in the backup is far more likely a listing that returned nothing than a
            // bucket really emptied overnight: start no clock and delete nothing.
            if (liveBackupKeys.Count == 0 && missing.Count > 0)
            {
                logger.LogWarning(
                    "R2ExportService {ExportBucket} bucket: the live listing was empty while the backup holds {BackupCount} copies; backup expiry skipped tonight",
                    label, missing.Count);
                return BackupExpiry.Skipped;
            }

            DateTime now = time.GetUtcNow().UtcDateTime;
            DateTime expiresBefore = now.AddDays(-_backupDays);
            Dictionary<string, string> missingByHash = missing.ToDictionary(Hash, k => k, StringComparer.Ordinal);
            List<BackupObjectExpiry> rows = await db.BackupObjectExpiries.Where(e => e.Bucket == label).ToListAsync(ct);
            Dictionary<string, BackupObjectExpiry> rowByHash = rows.ToDictionary(e => e.KeyHash, StringComparer.Ordinal);

            // Live again (restored) or gone from the backup: the clock stops.
            foreach (BackupObjectExpiry stale in rows.Where(r => !missingByHash.ContainsKey(r.KeyHash)))
                db.BackupObjectExpiries.Remove(stale);

            int expired = 0, waiting = 0, failedDeletes = 0;
            foreach ((string hash, string backupKey) in missingByHash)
            {
                if (!rowByHash.TryGetValue(hash, out BackupObjectExpiry? row))
                {
                    db.BackupObjectExpiries.Add(new BackupObjectExpiry { Bucket = label, KeyHash = hash, FirstSeenMissingAt = now });
                    waiting++;
                    continue;
                }
                if (row.FirstSeenMissingAt > expiresBefore)
                {
                    waiting++;
                    continue;
                }
                try
                {
                    await backupS3.DeleteObjectAsync(new DeleteObjectRequest { BucketName = _opts.BackupBucketName, Key = backupKey }, ct);
                    db.BackupObjectExpiries.Remove(row);
                    expired++;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // The type only, as above. The row stays; the next night tries again.
                    failedDeletes++;
                    logger.LogWarning(
                        "R2ExportService could not delete one expired backup copy ({ExceptionType}); will retry next run", ex.GetType().Name);
                }
            }

            await db.SaveChangesAsync(ct);
            return new BackupExpiry(true, expired, waiting, failedDeletes);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Listing the backup or saving the clocks failed: nothing is deleted on a half-known state; tomorrow retries.
            logger.LogWarning(
                "R2ExportService {ExportBucket} bucket: backup expiry skipped tonight ({ExceptionType})", label, ex.GetType().Name);
            return BackupExpiry.Skipped;
        }
    }

    /// <summary>The backup bucket's keys for one live bucket: under <see cref="PrivateBackupPrefix"/> for the private
    /// bucket, every other key for the public one.</summary>
    private async Task<List<string>> ListBackupKeysAsync(string backupPrefix, CancellationToken ct)
    {
        List<string> keys = [];
        string? continuationToken = null;
        do
        {
            ListObjectsV2Response page = await backupS3.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = _opts.BackupBucketName,
                Prefix = backupPrefix.Length == 0 ? null : backupPrefix,
                ContinuationToken = continuationToken,
            }, ct);
            foreach (S3Object obj in page.S3Objects ?? [])
            {
                if (backupPrefix.Length == 0 && obj.Key.StartsWith(PrivateBackupPrefix, StringComparison.Ordinal))
                    continue;
                keys.Add(obj.Key);
            }
            continuationToken = page.IsTruncated == true ? page.NextContinuationToken : null;
        } while (continuationToken is not null);
        return keys;
    }

    /// <summary>Lowercase hex SHA-256 of a backup key: what <see cref="BackupObjectExpiry"/> stores instead of the key.</summary>
    internal static string Hash(string backupKey) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(backupKey)));

    private async Task<bool> NeedsCopyAsync(S3Object sourceObject, string backupKey, CancellationToken ct)
    {
        try
        {
            GetObjectMetadataResponse dest = await backupS3.GetObjectMetadataAsync(new GetObjectMetadataRequest
            {
                BucketName = _opts.BackupBucketName,
                Key = backupKey,
            }, ct);

            // ETag differing means the source object was overwritten since the last backup —
            // re-copy so the backup reflects the latest content, not just the latest key list.
            return dest.ETag != sourceObject.ETag;
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return true;
        }
    }

    private async Task DownloadThenUploadAsync(
        string sourceBucket, string sourceKey, string backupKey, CancellationToken ct)
    {
        using GetObjectResponse getResponse = await sourceS3.GetObjectAsync(new GetObjectRequest
        {
            BucketName = sourceBucket,
            Key = sourceKey,
        }, ct);

        using MemoryStream buffer = new();
        await getResponse.ResponseStream.CopyToAsync(buffer, ct);
        buffer.Position = 0;

        await backupS3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _opts.BackupBucketName,
            Key = backupKey,
            InputStream = buffer,
            ContentType = getResponse.Headers.ContentType,
            // R2 rejects aws-chunked streaming signatures ("STREAMING-AWS4-HMAC-SHA256-PAYLOAD not implemented");
            // UNSIGNED-PAYLOAD is allowed because the endpoint is HTTPS.
            DisablePayloadSigning = true,
        }, ct);
    }
}
