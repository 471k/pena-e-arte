using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Platform.Storage;

/// <summary>What happened to the files of rows being erased or purged. Counts only, for the log line.</summary>
public sealed class FileDeletionCounts
{
    /// <summary>Files deleted from storage.</summary>
    public int Deleted { get; set; }

    /// <summary>Files left in place because a row outside the ones being removed still names them (RUN13).</summary>
    public int KeptShared { get; set; }

    /// <summary>Files whose delete threw. The caller decides what that means for the row.</summary>
    public int Failed { get; set; }
}

/// <summary>
/// Deletes the stored files of rows that are being erased or purged (RUN13: client erasure and RetentionPurgeJob),
/// without deleting a file another row still needs.
///
/// A file can be named by more than one row: the booking form uploads its photos before the booking exists, so a
/// saved draft and the booking made from it name the same object; and until RUN10 any validated column could name
/// any object (StoredObjectReferenceReader, "every key is checked against every column"). Deleting such a file
/// would break the other row, for instance a booking photo an owner restores by cancelling the erasure. So the
/// caller first asks <see cref="KeysNamedElsewhereAsync"/> with the ids of the rows it is removing, and a file in
/// that set stays. When the last row naming it goes, the file goes with it.
/// </summary>
public static class PersonalFileDeletion
{
    /// <summary>
    /// Every object key named by a row whose id is NOT in <paramref name="rowsBeingRemoved"/>, over every column
    /// that can name a file (the 13 sources of StoredObjectReferenceReader: StoredFileRows' eight columns plus the
    /// public-page values). Soft-deleted rows count: they can be restored. Row ids are GUIDs, unique across tables,
    /// so the id alone says which row a value belongs to.
    /// </summary>
    public static async Task<IReadOnlySet<string>> KeysNamedElsewhereAsync(
        IAppDbContext db, IR2Service r2, IReadOnlySet<Guid> rowsBeingRemoved, CancellationToken ct)
    {
        StoredFileRows rows = new(db);
        HashSet<string> keys = new(StringComparer.Ordinal);
        foreach (StoredFileValue value in await rows.ReadAsync(ct))
        {
            if (rowsBeingRemoved.Contains(value.RowId)) continue;
            foreach (string key in StorageKeyCandidates.From(value.Value, r2)) keys.Add(key);
        }
        foreach (string value in await rows.ReadPublicPageValuesAsync(ct))
        {
            foreach (string key in StorageKeyCandidates.From(value, r2)) keys.Add(key);
        }
        return keys;
    }

    /// <summary>
    /// Deletes the files the stored values name, unless another row still names them. A value that is not one of
    /// our own files (an external link, garbage) names nothing to delete. Never throws for a storage error: it is
    /// counted in <see cref="FileDeletionCounts.Failed"/> and the method returns false, so the caller keeps the row
    /// (retention) or carries on (erasure). Never logs: a key is a storage address.
    /// </summary>
    /// <returns>True when every file is deleted or kept on purpose; false when at least one delete failed.</returns>
    public static async Task<bool> TryDeleteAsync(
        IR2Service r2, IEnumerable<string?> storedValues, IReadOnlySet<string> keysNamedElsewhere,
        FileDeletionCounts counts, CancellationToken ct)
    {
        bool allDone = true;
        foreach (string? value in storedValues)
        {
            if (r2.TryParse(value) is not { } file) continue;
            if (keysNamedElsewhere.Contains(file.Key))
            {
                counts.KeptShared++;
                continue;
            }

            try
            {
                // The bucket the value names and, if different, the bucket the key routes to today: while files move
                // to private storage a copy can exist in both (the same reason Pass 2a deletes a consent PDF from
                // both). Deleting a key that isn't there succeeds.
                await r2.DeleteAsync(file.Bucket, file.Key, ct);
                StorageBucket routed = r2.BucketFor(file.Key);
                if (routed != file.Bucket) await r2.DeleteAsync(routed, file.Key, ct);
                counts.Deleted++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                counts.Failed++;
                allDone = false;
            }
        }
        return allDone;
    }
}
