using Amazon.S3;
using Amazon.S3.Model;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.Tests.Shared;

/// <summary>
/// RUN10: storage for tests. A substitute (so a test can stub listings and check calls) whose questions about
/// references are answered by the REAL R2Service: what is ours, which bucket, what a browser gets. A test that stubbed
/// those answers itself would keep passing while the rules changed underneath it.
/// </summary>
public static class FakeStorage
{
    public const string PublicUrl = "https://cdn.test";
    public const string PrivateUrl = "https://private.invalid";
    public const string PublicBucket = "public-bucket";
    public const string PrivateBucket = "private-bucket";

    public static IR2Service Create(string stillPublicFolders = "", params string[] legacyPublicUrls)
    {
        IR2Service r2 = Substitute.For<IR2Service>();
        R2Service real = Real(stillPublicFolders, legacyPublicUrls);
        r2.BucketFor(Arg.Any<string>()).Returns(c => real.BucketFor(c.Arg<string>()));
        r2.ToReference(Arg.Any<StorageBucket>(), Arg.Any<string>()).Returns(c => real.ToReference(c.Arg<StorageBucket>(), c.Arg<string>()));
        r2.TryParse(Arg.Any<string?>()).Returns(c => real.TryParse(c.Arg<string?>()));
        r2.GetReadUrl(Arg.Any<string>(), Arg.Any<TimeSpan?>()).Returns(c => real.GetReadUrl(c.Arg<string>(), c.Arg<TimeSpan?>()));
        r2.UploadAsync(Arg.Any<string>(), Arg.Any<byte[]>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(c => real.ToReference(real.BucketFor(c.ArgAt<string>(0)), c.ArgAt<string>(0)));
        r2.GeneratePresignedUploadUrlAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long?>(), Arg.Any<CancellationToken>())
            .Returns(c => ($"https://upload.test/{c.ArgAt<string>(0)}",
                real.ToReference(real.BucketFor(c.ArgAt<string>(0)), c.ArgAt<string>(0))));
        r2.ListByPrefixAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns([]);
        r2.ListAllExceptAsync(Arg.Any<StorageBucket>(), Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns([]);
        return r2;
    }

    /// <summary>The same, holding these files (by key, whichever bucket): looking, copying and deleting work on them.</summary>
    public static IR2Service CreateHolding(IDictionary<string, byte[]> files)
    {
        IR2Service r2 = Create();
        r2.HeadAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(c => files.TryGetValue(c.ArgAt<string>(1), out byte[]? file) ? new R2ObjectStat(file.Length, "etag") : null);
        r2.ReadStartAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(c => files.TryGetValue(c.ArgAt<string>(1), out byte[]? file) ? file[..Math.Min(file.Length, c.ArgAt<int>(2))] : null);
        r2.CopyAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask).AndDoes(c => files[c.ArgAt<string>(2)] = files[c.ArgAt<string>(1)]);
        r2.DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask).AndDoes(c => files.Remove(c.ArgAt<string>(1)));
        return r2;
    }

    /// <summary>The real service over a fake S3, whose signed link names its bucket, key and lifetime.</summary>
    public static R2Service Real(string stillPublicFolders = "", params string[] legacyPublicUrls)
    {
        IAmazonS3 s3 = Substitute.For<IAmazonS3>();
        s3.GetPreSignedURL(Arg.Any<GetPreSignedUrlRequest>()).Returns(c => Sign(c.Arg<GetPreSignedUrlRequest>()));
        return new R2Service(s3, Options.Create(new R2Options
        {
            BucketName = PublicBucket,
            PrivateBucketName = PrivateBucket,
            PublicUrl = PublicUrl,
            LegacyPublicUrls = legacyPublicUrls,
            StillPublicFolders = stillPublicFolders,
        }));
    }

    /// <summary>The stored value of a public file.</summary>
    public static string PublicRef(string key) => $"{PublicUrl}/{key}";

    /// <summary>The stored value of a private file.</summary>
    public static string PrivateRef(string key) => $"{PrivateUrl}/{key}";

    /// <summary>The start of the link a browser gets for a file that must be signed (the lifetime follows it).</summary>
    public static string SignedLink(StorageBucket bucket, string key) =>
        $"https://signed.test/{(bucket == StorageBucket.Public ? PublicBucket : PrivateBucket)}/{key}?X-Amz-Expires=";

    private static string Sign(GetPreSignedUrlRequest request) =>
        $"https://signed.test/{request.BucketName}/{request.Key}?X-Amz-Expires="
        + $"{Math.Round((request.Expires!.Value - DateTime.UtcNow).TotalMinutes) * 60:0}";
}
