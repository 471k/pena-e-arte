using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services;

internal sealed class NullR2Service : IR2Service
{
    private static InvalidOperationException NotConfigured() => new("Cloudflare R2 is not configured.");

    public StorageBucket BucketFor(string objectKey) => StorageBucket.Private;

    public Task<(string UploadUrl, string Reference)> GeneratePresignedUploadUrlAsync(
        string objectKey, string contentType, long? sizeBytes, CancellationToken ct) => throw NotConfigured();

    public Task<string> UploadAsync(string objectKey, byte[] data, string contentType, CancellationToken ct)
        => throw NotConfigured();

    public string ToReference(StorageBucket bucket, string objectKey) => throw NotConfigured();

    public StorageObjectRef? TryParse(string? storedValue) => null;

    // Nothing is ours without storage, so every value is "not ours" and comes back as it is (seeded dev rows).
    public string GetReadUrl(string storedValue, TimeSpan? ttl = null) => storedValue;

    // No-op: with no R2 configured there is no object to delete, and the retention job must
    // still be able to hard-purge the DB rows without crashing in an R2-less environment.
    public Task DeleteAsync(StorageBucket bucket, string objectKey, CancellationToken ct) => Task.CompletedTask;

    public Task<IReadOnlyList<R2ObjectInfo>> ListByPrefixAsync(StorageBucket bucket, string prefix, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<R2ObjectInfo>>(Array.Empty<R2ObjectInfo>());

    public Task<IReadOnlyList<R2ObjectInfo>> ListAllExceptAsync(
        StorageBucket bucket, IReadOnlyCollection<string> skippedTopLevelFolders, CancellationToken ct)
        => Task.FromResult<IReadOnlyList<R2ObjectInfo>>(Array.Empty<R2ObjectInfo>());

    // Unreachable in practice: the listings above are empty, so no job ever has anything to copy.
    public Task CopyAsync(StorageBucket bucket, string sourceKey, string destinationKey, CancellationToken ct)
        => throw NotConfigured();

    public Task CopyBetweenBucketsAsync(string objectKey, StorageBucket from, StorageBucket to, CancellationToken ct)
        => throw NotConfigured();

    public Task<R2ObjectStat?> HeadAsync(StorageBucket bucket, string objectKey, CancellationToken ct)
        => throw NotConfigured();

    public Task<R2ObjectChecksum?> GetChecksumAsync(StorageBucket bucket, string objectKey, CancellationToken ct)
        => throw NotConfigured();

    public Task<byte[]?> ReadStartAsync(StorageBucket bucket, string objectKey, int maxBytes, CancellationToken ct)
        => throw NotConfigured();
}
