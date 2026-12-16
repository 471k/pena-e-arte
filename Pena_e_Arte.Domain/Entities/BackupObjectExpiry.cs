namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// RUN16 (counsel's signed answer 5.11 (3), 16 Dec 2026): file backups are kept for 30 days. The nightly backup
/// (R2ExportService) only adds and overwrites, so a file deleted, erased or purged from a live bucket would stay in the
/// backup bucket for ever. One row per backup copy whose live file is gone: the night it is first seen missing starts
/// its clock, and RetentionOptions.FileBackups days later the copy is deleted from the backup bucket. A file that comes
/// back (restored) clears its row, so it is never purged.
/// <para>Holds no key: <see cref="KeyHash"/> is the SHA-256 of the backup key, matched against the backup bucket's own
/// listing each night. Platform-wide row: no tenant query filter, like <see cref="PokSubscriptionEvent"/>.</para>
/// </summary>
public class BackupObjectExpiry
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>"public" or "private": which live bucket the copy was made from (the label the backup's log lines
    /// use, never a bucket name).</summary>
    public string Bucket { get; set; } = string.Empty;

    /// <summary>Lowercase hex SHA-256 of the backup key (UTF-8).</summary>
    public string KeyHash { get; set; } = string.Empty;

    /// <summary>The backup run that first found the live file missing.</summary>
    public DateTime FirstSeenMissingAt { get; set; }
}
