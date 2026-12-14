namespace Pena_e_Arte.Infrastructure.Services;

public class R2Options
{
    public const string Section = "CloudflareR2";

    public string AccountId { get; init; } = string.Empty;
    public string AccessKeyId { get; init; } = string.Empty;
    public string SecretAccessKey { get; init; } = string.Empty;
    public string BucketName { get; init; } = string.Empty;
    public string PublicUrl { get; init; } = string.Empty;

    /// <summary>
    /// RUN10: the bucket for every file that isn't a portfolio image. No public address and no custom domain; a file
    /// in it opens only through a signed link. Same account and same token as BucketName. Config, not a secret: set
    /// in each k8s overlay. Blank means there is none, and storing a private file then FAILS rather than falling
    /// back to the public bucket.
    /// </summary>
    public string PrivateBucketName { get; init; } = string.Empty;

    /// <summary>
    /// RUN10, temporary: kinds of file (StorageFolders.KindFolder, comma-separated, e.g. "designs,feedback") whose NEW
    /// uploads still go to the public bucket while private storage is switched on kind by kind. Only new files: an
    /// existing one is read from whichever bucket its reference names, so shortening this list is always safe.
    /// Empty, the default, is the end state: the portfolio is public and everything else private.
    /// </summary>
    public string StillPublicFolders { get; init; } = string.Empty;

    /// <summary>
    /// Addresses this bucket was served from before PublicUrl. The database stores full file
    /// URLs, so files uploaded before a move to a new address keep the old one; R2Service still
    /// recognises them (validation, signed read links, the guest-upload cleanup). New uploads
    /// always get PublicUrl. Blank entries are ignored, so an unset secret changes nothing.
    /// Moved from the workers.dev Worker to media.tattooos.co on 12 Nov 2026.
    /// </summary>
    public string[] LegacyPublicUrls { get; init; } = [];

    /// <summary>
    /// Sign the declared file size into every upload URL, so storage accepts a body of exactly that length and
    /// the per-file limit (<c>UploadLimits.MaxFileBytes</c>, checked when the URL is asked for) cannot be passed
    /// by declaring a small size and sending a large file.
    /// <para>With it on, a request that states no size is refused (only a browser tab from before sizes were sent
    /// does that). Off by default: with it off the limit is still validated when a size is stated, but the URL
    /// does not hold the caller to what it declared, and a missing size passes. On for staging first (7 Dec 2026), so one real upload there proves R2 and the browser
    /// agree before production depends on it; production is switched on in its own overlay afterwards.</para>
    /// </summary>
    public bool BindUploadSize { get; init; }

    /// <summary>
    /// Destination bucket for R2ExportJob's daily backup copy (same Cloudflare account as
    /// BucketName, different bucket). Left unset until a dedicated backup bucket exists —
    /// R2ExportService degrades to a no-op when empty, same pattern as GeoIp:* being unset.
    /// See docs/infra/backup-dr-runbook.md.
    /// </summary>
    public string BackupBucketName { get; init; } = string.Empty;

    /// <summary>
    /// A SEPARATE R2 API token scoped only to BackupBucketName — deliberately not the same
    /// AccessKeyId/SecretAccessKey as the primary bucket above. R2's server-side CopyObject
    /// needs one credential with access to both source and destination bucket in the same
    /// request; rather than widen the app's live primary-bucket token (or grant it access to
    /// the backup bucket, expanding its blast radius), R2ExportService instead downloads via
    /// the primary credentials and uploads via these, so a misconfigured/compromised backup
    /// token can never touch the app's actual production storage path. See
    /// docs/infra/backup-dr-runbook.md.
    /// </summary>
    public string BackupAccessKeyId { get; init; } = string.Empty;
    public string BackupSecretAccessKey { get; init; } = string.Empty;
}
