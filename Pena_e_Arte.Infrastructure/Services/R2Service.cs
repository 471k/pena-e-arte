using System.Security.Cryptography;
using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services;

public class R2Service(IAmazonS3 s3, IOptions<R2Options> options) : IR2Service
{
    private readonly R2Options _opts = options.Value;

    private static readonly TimeSpan DefaultReadTtl = TimeSpan.FromMinutes(15);

    /// <summary>What a row stores for a private file. ".invalid" is reserved (RFC 2606): it never resolves.</summary>
    internal const string PrivateReferencePrefix = "https://private.invalid/";

    public StorageBucket BucketFor(string objectKey) =>
        StorageFolders.IsPublic(objectKey) || IsStillPublic(objectKey) ? StorageBucket.Public : StorageBucket.Private;

    private bool IsStillPublic(string objectKey)
    {
        string folder = StorageFolders.KindFolder(objectKey);
        return folder.Length > 0 && _opts.StillPublicFolders
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Contains(folder, StringComparer.Ordinal);
    }

    private string BucketName(StorageBucket bucket)
    {
        if (bucket == StorageBucket.Public) return _opts.BucketName;
        // Loud, never a fallback to the public bucket: that would publish a private file.
        return string.IsNullOrWhiteSpace(_opts.PrivateBucketName)
            ? throw new InvalidOperationException("CloudflareR2:PrivateBucketName is not configured.")
            : _opts.PrivateBucketName;
    }

    /// <summary>An environment with one bucket has nothing private to list.</summary>
    private bool NothingToList(StorageBucket bucket) =>
        bucket == StorageBucket.Private && string.IsNullOrWhiteSpace(_opts.PrivateBucketName);

    public Task<(string UploadUrl, string Reference)> GeneratePresignedUploadUrlAsync(
        string objectKey, string contentType, long? sizeBytes, CancellationToken ct)
    {
        StorageBucket bucket = BucketFor(objectKey);
        GetPreSignedUrlRequest request = new()
        {
            BucketName = BucketName(bucket),
            Key = objectKey,
            Verb = HttpVerb.PUT,
            ContentType = contentType,
            Expires = DateTime.UtcNow.AddMinutes(15)
        };

        // A header set here becomes part of the signature (X-Amz-SignedHeaders), exactly as Content-Type above
        // already is. The browser sends the body's real length itself, so a body of any other size no longer
        // matches the signature and storage refuses it (403). R2 has no POST policy (content-length-range), so
        // this is its way to make the declared size binding.
        if (_opts.BindUploadSize)
        {
            // No size, no URL: an unsigned length would let any size through. Only a browser tab still running the
            // app from before sizes were sent gets here, so the message tells the person to reload, and the answer
            // carries the code that makes a newer app show its "TattooOS has been updated" bar (REL1).
            if (sizeBytes is not long declaredSize)
                throw new ClientReloadRequiredException(UploadLimits.SizeRequiredMessage);
            request.Headers.ContentLength = declaredSize;
        }

        return Task.FromResult((s3.GetPreSignedURL(request), ToReference(bucket, objectKey)));
    }

    /// <summary>
    /// Each address the public bucket is or was served from, as "https://host/" (trailing slash, so
    /// "https://host.evil.com/..." can't pass for "https://host/..."). Current address first.
    /// </summary>
    private IEnumerable<string> KnownPublicPrefixes() =>
        new[] { _opts.PublicUrl }
            .Concat(_opts.LegacyPublicUrls)
            .Where(u => !string.IsNullOrWhiteSpace(u))
            .Select(u => u.Trim().TrimEnd('/') + "/")
            .Distinct(StringComparer.OrdinalIgnoreCase);

    public string ToReference(StorageBucket bucket, string objectKey) =>
        bucket == StorageBucket.Private
            ? PrivateReferencePrefix + objectKey
            : $"{_opts.PublicUrl.TrimEnd('/')}/{objectKey}";

    public StorageObjectRef? TryParse(string? storedValue)
    {
        if (string.IsNullOrEmpty(storedValue)) return null;

        if (storedValue.StartsWith(PrivateReferencePrefix, StringComparison.OrdinalIgnoreCase))
            return ToRef(StorageBucket.Private, storedValue[PrivateReferencePrefix.Length..]);

        string? prefix = KnownPublicPrefixes()
            .FirstOrDefault(p => storedValue.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        return prefix is null ? null : ToRef(StorageBucket.Public, storedValue[prefix.Length..]);
    }

    /// <summary>Keys we make hold no query, fragment, backslash or ".." step; a value that does is not a reference.</summary>
    private static StorageObjectRef? ToRef(StorageBucket bucket, string key) =>
        key.Length == 0 || key[0] == '/' || key.IndexOfAny(['?', '#', '\\']) >= 0 || key.Split('/').Contains("..")
            ? null
            : new StorageObjectRef(bucket, key);

    public string GetReadUrl(string storedValue, TimeSpan? ttl = null)
    {
        if (TryParse(storedValue) is not { } stored) return storedValue;
        if (this.IsPubliclyServable(storedValue))
            return ToReference(StorageBucket.Public, stored.Key);

        return s3.GetPreSignedURL(new GetPreSignedUrlRequest
        {
            BucketName = BucketName(stored.Bucket),
            Key = stored.Key,
            Verb = HttpVerb.GET,
            Expires = DateTime.UtcNow.Add(ttl ?? DefaultReadTtl)
        });
    }

    public async Task DeleteAsync(StorageBucket bucket, string objectKey, CancellationToken ct)
    {
        await s3.DeleteObjectAsync(new DeleteObjectRequest
        {
            BucketName = BucketName(bucket),
            Key = objectKey,
        }, ct);
    }

    public async Task<string> UploadAsync(string objectKey, byte[] data, string contentType, CancellationToken ct)
    {
        StorageBucket bucket = BucketFor(objectKey);
        using MemoryStream stream = new(data);
        PutObjectRequest request = new()
        {
            BucketName = BucketName(bucket),
            Key = objectKey,
            InputStream = stream,
            ContentType = contentType,
            // R2 rejects aws-chunked streaming signatures ("STREAMING-AWS4-HMAC-SHA256-PAYLOAD not implemented");
            // UNSIGNED-PAYLOAD is allowed because the endpoint is HTTPS.
            DisablePayloadSigning = true,
        };
        await s3.PutObjectAsync(request, ct);
        return ToReference(bucket, objectKey);
    }

    public async Task<IReadOnlyList<R2ObjectInfo>> ListByPrefixAsync(StorageBucket bucket, string prefix, CancellationToken ct)
    {
        if (NothingToList(bucket)) return [];
        // ListObjectsV2 returns at most 1,000 keys per call. Until 17 Nov 2026 only the first page was read,
        // so a studio with more than 1,000 objects was under-counted by StorageReconciliationJob, and a
        // whole-bucket listing (OrphanedObjectSweepJob) would have stopped at 1,000. Follow the token.
        List<R2ObjectInfo> objects = [];
        string? continuationToken = null;
        do
        {
            ListObjectsV2Request request = new()
            {
                BucketName = BucketName(bucket),
                Prefix = prefix,
                ContinuationToken = continuationToken,
            };

            ListObjectsV2Response response = await s3.ListObjectsV2Async(request, ct);

            objects.AddRange((response.S3Objects ?? [])
                .Select(o => new R2ObjectInfo(
                    o.Key,
                    ToUtc(o.LastModified),
                    o.Size ?? 0L,
                    o.ETag)));

            continuationToken = response.IsTruncated == true ? response.NextContinuationToken : null;
        }
        while (!string.IsNullOrEmpty(continuationToken));

        return objects;
    }

    /// <summary>
    /// S3 has no "list everything except" call, so this lists the top level with Delimiter "/" (loose root
    /// objects plus one CommonPrefix per top-level folder) and then lists each folder that is not skipped.
    /// A skipped folder's objects are never requested. Only top-level folders can be skipped: a deeper prefix
    /// would need its parent listed, which is the cost this method exists to avoid.
    /// </summary>
    public async Task<IReadOnlyList<R2ObjectInfo>> ListAllExceptAsync(
        StorageBucket bucket, IReadOnlyCollection<string> skippedTopLevelFolders, CancellationToken ct)
    {
        foreach (string folder in skippedTopLevelFolders)
        {
            if (folder.Length < 2 || folder.IndexOf('/') != folder.Length - 1)
                throw new ArgumentException($"'{folder}' is not a top-level folder (expected 'name/').", nameof(skippedTopLevelFolders));
        }

        if (NothingToList(bucket)) return [];
        List<R2ObjectInfo> objects = [];
        List<string> folders = [];
        string? continuationToken = null;
        do
        {
            ListObjectsV2Response response = await s3.ListObjectsV2Async(new ListObjectsV2Request
            {
                BucketName = BucketName(bucket),
                Delimiter = "/",
                ContinuationToken = continuationToken,
            }, ct);

            objects.AddRange((response.S3Objects ?? [])
                .Select(o => new R2ObjectInfo(o.Key, ToUtc(o.LastModified), o.Size ?? 0L, o.ETag)));
            folders.AddRange(response.CommonPrefixes ?? []);

            continuationToken = response.IsTruncated == true ? response.NextContinuationToken : null;
        }
        while (!string.IsNullOrEmpty(continuationToken));

        foreach (string folder in folders.Where(f => !skippedTopLevelFolders.Contains(f, StringComparer.Ordinal)))
            objects.AddRange(await ListByPrefixAsync(bucket, folder, ct));

        return objects;
    }

    public Task CopyAsync(StorageBucket bucket, string sourceKey, string destinationKey, CancellationToken ct) =>
        CopyObjectAsync(bucket, sourceKey, bucket, destinationKey, ct);

    public Task CopyBetweenBucketsAsync(string objectKey, StorageBucket from, StorageBucket to, CancellationToken ct) =>
        CopyObjectAsync(from, objectKey, to, objectKey, ct);

    private async Task CopyObjectAsync(
        StorageBucket from, string sourceKey, StorageBucket to, string destinationKey, CancellationToken ct)
    {
        await s3.CopyObjectAsync(new CopyObjectRequest
        {
            SourceBucket = BucketName(from),
            SourceKey = sourceKey,
            DestinationBucket = BucketName(to),
            DestinationKey = destinationKey,
        }, ct);
    }

    public async Task<R2ObjectStat?> HeadAsync(StorageBucket bucket, string objectKey, CancellationToken ct)
    {
        try
        {
            GetObjectMetadataResponse response = await s3.GetObjectMetadataAsync(new GetObjectMetadataRequest
            {
                BucketName = BucketName(bucket),
                Key = objectKey,
            }, ct);
            return new R2ObjectStat(response.ContentLength, response.ETag);
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<R2ObjectChecksum?> GetChecksumAsync(StorageBucket bucket, string objectKey, CancellationToken ct)
    {
        try
        {
            using GetObjectResponse response = await s3.GetObjectAsync(new GetObjectRequest
            {
                BucketName = BucketName(bucket),
                Key = objectKey,
            }, ct);
            using IncrementalHash hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            byte[] buffer = new byte[81920];
            long size = 0;
            int read;
            while ((read = await response.ResponseStream.ReadAsync(buffer, ct)) > 0)
            {
                hash.AppendData(buffer, 0, read);
                size += read;
            }
            return new R2ObjectChecksum(size, Convert.ToHexString(hash.GetHashAndReset()));
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    public async Task<byte[]?> ReadStartAsync(StorageBucket bucket, string objectKey, int maxBytes, CancellationToken ct)
    {
        try
        {
            using GetObjectResponse response = await s3.GetObjectAsync(new GetObjectRequest
            {
                BucketName = BucketName(bucket),
                Key = objectKey,
                ByteRange = new ByteRange(0, maxBytes - 1),
            }, ct);
            byte[] bytes = new byte[maxBytes];
            int read = await response.ResponseStream.ReadAtLeastAsync(bytes, maxBytes, throwOnEndOfStream: false, ct);
            return bytes[..read];
        }
        catch (AmazonS3Exception ex) when (ex.StatusCode == System.Net.HttpStatusCode.NotFound)
        {
            return null;
        }
    }

    /// <summary>
    /// Every LastModified leaves here as DateTimeKind.Utc. Callers compare it with a UTC cutoff, and DateTime
    /// comparison ignores Kind, so a Local or Unspecified value would be correct only while the pod's clock
    /// happens to be UTC. OrphanedObjectSweepJob's minimum age depends on it, and the unsafe direction (an
    /// object looking older than it is) moves live files into the delete set. S3 sends UTC on the wire, so an
    /// Unspecified value is LABELLED Utc, not converted; a Local one is converted. A missing timestamp reads
    /// as "now": brand new, so never old enough to sweep.
    /// </summary>
    internal static DateTime ToUtc(DateTime? lastModified) => lastModified switch
    {
        null => DateTime.UtcNow,
        { Kind: DateTimeKind.Unspecified } lm => DateTime.SpecifyKind(lm, DateTimeKind.Utc),
        { } lm => lm.ToUniversalTime(),
    };
}
