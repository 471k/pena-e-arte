using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// Deliberately uses two separate IAmazonS3 clients on two separate credentials — sourceS3
/// (the app's primary token, read-only here) and backupS3 (a dedicated token scoped only to
/// the backup bucket, injected via the "r2-backup" DI key) — rather than R2's server-side
/// CopyObject, which would need one credential with access to both buckets. See R2Options.
/// </summary>
public class R2ExportService(
    IAmazonS3 sourceS3,
    [FromKeyedServices("r2-backup")] IAmazonS3 backupS3,
    IOptions<R2Options> options,
    ILogger<R2ExportService> logger) : IR2ExportService
{
    private readonly R2Options _opts = options.Value;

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
                total.Copied + priv.Copied, total.Skipped + priv.Skipped, total.Failed + priv.Failed);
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

        do
        {
            ListObjectsV2Response page = await sourceS3.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = bucketName,
                ContinuationToken = continuationToken,
            }, ct);

            foreach (S3Object obj in page.S3Objects ?? [])
            {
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

        // Before the all-failed check below, so a bucket that fails entirely still leaves its line.
        logger.LogInformation(
            "R2ExportService {ExportBucket} bucket: {Copied} copied, {Skipped} already up to date, {Failed} failed",
            label, copied, skipped, failed);

        // Per-object failures are swallowed above so one bad object never aborts the run — but
        // that means a systemic problem (backup bucket deleted, API token lost access) would
        // otherwise degrade to "every object fails, every night, forever" with nothing but
        // WARNING-level logs nobody watches. Throwing here when literally everything failed (as
        // opposed to occasional flakiness) surfaces it as a real Hangfire Failed job, which
        // HangfireJobOutcomeLogFilter logs and the alerting-runbook's Hangfire rule can page on.
        if (failed > 0 && copied == 0 && skipped == 0)
        {
            throw new InvalidOperationException(
                $"R2ExportService: all {failed} object(s) failed to copy — likely a systemic issue (backup bucket missing, credentials lost access), not per-object flakiness. See warning logs above for the exception types.");
        }

        return new R2ExportResult(copied, skipped, failed);
    }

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
