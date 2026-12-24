namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>RUN10: the two buckets files live in. Public is served on a public address; private only by signed link.</summary>
public enum StorageBucket
{
    Public,
    Private,
}

/// <summary>An object our own storage issued: which bucket, and its key there.</summary>
public readonly record struct StorageObjectRef(StorageBucket Bucket, string Key);

/// <param name="ETag">As listed (S3 quotes it); null when the listing gave none.</param>
public record R2ObjectInfo(string Key, DateTime LastModified, long SizeBytes, string? ETag = null);

/// <summary>What a HEAD request says about an object: its size and ETag.</summary>
public record R2ObjectStat(long SizeBytes, string? ETag);

/// <summary>An object's size and the SHA-256 of its bytes, both from reading it in full.</summary>
public record R2ObjectChecksum(long SizeBytes, string Sha256);

/// <summary>
/// File storage in two buckets (RUN10). A row stores a <b>reference</b>: the public address for a public file,
/// <c>https://private.invalid/{key}</c> for a private one (a reserved name that resolves nowhere, so a reference
/// that leaks opens nothing). What a person's browser gets is never the reference but <see cref="GetReadUrl"/>.
/// </summary>
public interface IR2Service
{
    /// <summary>Where a NEW object with this key goes: public only for the folders on the allowlist
    /// (StorageFolders), private for everything else, known or not.</summary>
    StorageBucket BucketFor(string objectKey);

    /// <param name="sizeBytes">The size the caller declared, already checked against the upload limit; null when
    /// it declared none. When <c>CloudflareR2:BindUploadSize</c> is on it is signed into the URL, so storage accepts
    /// exactly that many bytes, and a missing size is refused with a <c>BusinessRuleViolationException</c>.</param>
    /// <returns>The URL to PUT the file to, in the bucket <see cref="BucketFor"/> names, and the reference the row
    /// will store.</returns>
    Task<(string UploadUrl, string Reference)> GeneratePresignedUploadUrlAsync(
        string objectKey, string contentType, long? sizeBytes, CancellationToken ct);

    /// <summary>Stores a file the server made, in the bucket <see cref="BucketFor"/> names. Returns its reference.</summary>
    Task<string> UploadAsync(string objectKey, byte[] data, string contentType, CancellationToken ct);

    /// <summary>The value a row stores for an object.</summary>
    string ToReference(StorageBucket bucket, string objectKey);

    /// <summary>The object behind a stored value, on the current or an older public address or the private form.
    /// Null for anything else (an external link, a signed URL, a bare key, garbage): an unknown value is never
    /// passed through as if it were a key.</summary>
    StorageObjectRef? TryParse(string? storedValue);

    /// <summary>
    /// The address a browser may open. A public portfolio file gets its public address; every other object of ours a
    /// signed link on its own bucket, valid for <paramref name="ttl"/> (15 minutes when null). A value that is not
    /// ours (an external link in an old row) comes back unchanged, as it did before.
    /// <para>This gives access to whatever the value names, so only pass a value read from a row the caller may see,
    /// and only let a value into a row after checking it names that studio's file (StorageReferenceRules).</para>
    /// </summary>
    string GetReadUrl(string storedValue, TimeSpan? ttl = null);

    /// <summary>Permanently deletes an object. Deleting a key that isn't there succeeds.</summary>
    Task DeleteAsync(StorageBucket bucket, string objectKey, CancellationToken ct);

    /// <summary>Every object under the prefix ("" lists the whole bucket), across all result pages. Empty for the
    /// private bucket when none is configured.</summary>
    Task<IReadOnlyList<R2ObjectInfo>> ListByPrefixAsync(StorageBucket bucket, string prefix, CancellationToken ct);

    /// <summary>
    /// Every object in the bucket except those under the named TOP-LEVEL folders (each "name/"), which are
    /// never fetched at all: the exclusion happens at the list call, so their objects cost no listing memory.
    /// For OrphanedObjectSweepJob, whose quarantine folder holds objects for 30 days.
    /// </summary>
    Task<IReadOnlyList<R2ObjectInfo>> ListAllExceptAsync(
        StorageBucket bucket, IReadOnlyCollection<string> skippedTopLevelFolders, CancellationToken ct);

    /// <summary>Server-side copy inside one bucket (no download). Content type and metadata are copied too.</summary>
    Task CopyAsync(StorageBucket bucket, string sourceKey, string destinationKey, CancellationToken ct);

    /// <summary>Server-side copy of one key to the same key in the other bucket.</summary>
    Task CopyBetweenBucketsAsync(string objectKey, StorageBucket from, StorageBucket to, CancellationToken ct);

    /// <summary>The object's size and ETag from a HEAD request, or null when no object has that key.</summary>
    Task<R2ObjectStat?> HeadAsync(StorageBucket bucket, string objectKey, CancellationToken ct);

    /// <summary>Downloads the object and measures it, or null when no object has that key. For proving a copy is
    /// the original before the original is deleted.</summary>
    Task<R2ObjectChecksum?> GetChecksumAsync(StorageBucket bucket, string objectKey, CancellationToken ct);

    /// <summary>The object's first bytes, at most <paramref name="maxBytes"/> of them, or null when no object has that key.
    /// For looking at what a browser uploaded.</summary>
    Task<byte[]?> ReadStartAsync(StorageBucket bucket, string objectKey, int maxBytes, CancellationToken ct);
}
