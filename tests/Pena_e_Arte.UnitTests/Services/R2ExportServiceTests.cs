using System.Net;
using Amazon.S3;
using Amazon.S3.Model;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Services;

public class R2ExportServiceTests
{
    private readonly IAmazonS3 _sourceS3 = Substitute.For<IAmazonS3>();
    private readonly IAmazonS3 _backupS3 = Substitute.For<IAmazonS3>();
    private const string SourceBucket = "pena-e-arte-prod";
    private const string BackupBucket = "pena-e-arte-prod-backup";
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly MutableTimeProvider _time = new(new DateTimeOffset(2026, 12, 16, 6, 0, 0, TimeSpan.Zero));

    public R2ExportServiceTests()
    {
        // RUN16: the backup listing the expiry step reads. Empty unless a test says otherwise.
        _backupS3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .Returns(_ => new ListObjectsV2Response { S3Objects = [], IsTruncated = false });
    }

    private R2ExportService CreateSut(string backupBucketName = BackupBucket) =>
        Sut(new R2Options { BucketName = SourceBucket, BackupBucketName = backupBucketName });

    private R2ExportService Sut(R2Options options, ILogger<R2ExportService>? logger = null) =>
        new(_sourceS3, _backupS3, Options.Create(options), _db, Options.Create(new RetentionOptions()), _time,
            logger ?? NullLogger<R2ExportService>.Instance);

    private static AmazonS3Exception NotFound() =>
        new("not found") { StatusCode = HttpStatusCode.NotFound };

    private static GetObjectResponse FakeGetObjectResponse(string content = "data")
    {
        MemoryStream stream = new(System.Text.Encoding.UTF8.GetBytes(content));
        GetObjectResponse response = new() { ResponseStream = stream };
        response.Headers.ContentType = "image/png";
        return response;
    }

    [Fact]
    public async Task RunAsync_BackupBucketNotConfigured_SkipsWithoutCallingS3()
    {
        var result = await CreateSut(backupBucketName: "").RunAsync(default);

        result.Should().Be(new R2ExportResult(0, 0, 0));
        await _sourceS3.DidNotReceive().ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_ObjectMissingInBackup_DownloadsFromSourceAndUploadsToBackup()
    {
        S3Object obj = new() { Key = "s1/portfolio/a1/img.png", ETag = "\"etag-1\"" };
        _sourceS3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [obj], IsTruncated = false });
        _backupS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Arg.Any<CancellationToken>())
            .Returns<GetObjectMetadataResponse>(_ => throw NotFound());
        _sourceS3.GetObjectAsync(Arg.Any<GetObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns(FakeGetObjectResponse());

        var result = await CreateSut().RunAsync(default);

        result.Copied.Should().Be(1);
        result.Skipped.Should().Be(0);
        result.Failed.Should().Be(0);
        await _sourceS3.Received(1).GetObjectAsync(
            Arg.Is<GetObjectRequest>(r => r.BucketName == SourceBucket && r.Key == obj.Key),
            Arg.Any<CancellationToken>());
        await _backupS3.Received(1).PutObjectAsync(
            Arg.Is<PutObjectRequest>(r => r.BucketName == BackupBucket && r.Key == obj.Key && r.DisablePayloadSigning == true),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_ObjectExistsWithMatchingETag_SkipsCopy()
    {
        S3Object obj = new() { Key = "s1/portfolio/a1/img.png", ETag = "\"same-etag\"" };
        _sourceS3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [obj], IsTruncated = false });
        _backupS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Arg.Any<CancellationToken>())
            .Returns(new GetObjectMetadataResponse { ETag = "\"same-etag\"" });

        var result = await CreateSut().RunAsync(default);

        result.Copied.Should().Be(0);
        result.Skipped.Should().Be(1);
        await _sourceS3.DidNotReceive().GetObjectAsync(Arg.Any<GetObjectRequest>(), Arg.Any<CancellationToken>());
        await _backupS3.DidNotReceive().PutObjectAsync(Arg.Any<PutObjectRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_ObjectExistsWithDifferentETag_ReCopiesIt()
    {
        S3Object obj = new() { Key = "s1/portfolio/a1/img.png", ETag = "\"new-etag\"" };
        _sourceS3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [obj], IsTruncated = false });
        _backupS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Arg.Any<CancellationToken>())
            .Returns(new GetObjectMetadataResponse { ETag = "\"old-etag\"" });
        _sourceS3.GetObjectAsync(Arg.Any<GetObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns(FakeGetObjectResponse());

        var result = await CreateSut().RunAsync(default);

        result.Copied.Should().Be(1);
        result.Skipped.Should().Be(0);
    }

    [Fact]
    public async Task RunAsync_MultiplePages_ProcessesAllObjects()
    {
        S3Object first = new() { Key = "a.png", ETag = "\"1\"" };
        S3Object second = new() { Key = "b.png", ETag = "\"2\"" };
        _sourceS3.ListObjectsV2Async(Arg.Is<ListObjectsV2Request>(r => r.ContinuationToken == null), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [first], IsTruncated = true, NextContinuationToken = "page2" });
        _sourceS3.ListObjectsV2Async(Arg.Is<ListObjectsV2Request>(r => r.ContinuationToken == "page2"), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [second], IsTruncated = false });
        _backupS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Arg.Any<CancellationToken>())
            .Returns<GetObjectMetadataResponse>(_ => throw NotFound());
        _sourceS3.GetObjectAsync(Arg.Any<GetObjectRequest>(), Arg.Any<CancellationToken>())
            .Returns(_ => FakeGetObjectResponse());

        var result = await CreateSut().RunAsync(default);

        result.Copied.Should().Be(2);
    }

    [Fact]
    public async Task RunAsync_OneObjectCopyFails_StillProcessesRemainingAndReportsPartialFailure()
    {
        S3Object failing = new() { Key = "failing.png", ETag = "\"1\"" };
        S3Object succeeding = new() { Key = "succeeding.png", ETag = "\"2\"" };
        _sourceS3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [failing, succeeding], IsTruncated = false });
        _backupS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Arg.Any<CancellationToken>())
            .Returns<GetObjectMetadataResponse>(_ => throw NotFound());
        _sourceS3.GetObjectAsync(Arg.Is<GetObjectRequest>(r => r.Key == failing.Key), Arg.Any<CancellationToken>())
            .Returns<GetObjectResponse>(_ => throw new AmazonS3Exception("storage unavailable"));
        _sourceS3.GetObjectAsync(Arg.Is<GetObjectRequest>(r => r.Key == succeeding.Key), Arg.Any<CancellationToken>())
            .Returns(FakeGetObjectResponse());

        var result = await CreateSut().RunAsync(default);

        result.Copied.Should().Be(1);
        result.Failed.Should().Be(1);
        await _backupS3.Received(1).PutObjectAsync(
            Arg.Is<PutObjectRequest>(r => r.Key == succeeding.Key), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task RunAsync_EveryObjectFails_ThrowsInsteadOfSwallowing()
    {
        S3Object obj = new() { Key = "a.png", ETag = "\"1\"" };
        _sourceS3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [obj], IsTruncated = false });
        _backupS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Arg.Any<CancellationToken>())
            .Returns<GetObjectMetadataResponse>(_ => throw new AmazonS3Exception("forbidden") { StatusCode = HttpStatusCode.Forbidden });

        Func<Task> act = () => CreateSut().RunAsync(default);

        await act.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task RunAsync_NoObjectsInSourceBucket_ReturnsZeroResult()
    {
        _sourceS3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [], IsTruncated = false });

        var result = await CreateSut().RunAsync(default);

        result.Should().Be(new R2ExportResult(0, 0, 0));
    }

    [Fact]
    public async Task RunAsync_BacksUpThePrivateBucket_UnderItsOwnFolder()
    {
        _sourceS3.ListObjectsV2Async(Arg.Is<ListObjectsV2Request>(r => r.BucketName == SourceBucket), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [], IsTruncated = false });
        _sourceS3.ListObjectsV2Async(Arg.Is<ListObjectsV2Request>(r => r.BucketName == "prod-private"), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [new S3Object { Key = "consent/s1/f.pdf", ETag = "\"e\"" }], IsTruncated = false });
        _backupS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Arg.Any<CancellationToken>())
            .Returns<GetObjectMetadataResponse>(_ => throw NotFound());
        _sourceS3.GetObjectAsync(Arg.Any<GetObjectRequest>(), Arg.Any<CancellationToken>()).Returns(FakeGetObjectResponse());
        R2ExportService sut = Sut(new R2Options { BucketName = SourceBucket, PrivateBucketName = "prod-private", BackupBucketName = BackupBucket });

        R2ExportResult result = await sut.RunAsync(default);

        result.Should().Be(new R2ExportResult(1, 0, 0));
        await _sourceS3.Received(1).GetObjectAsync(
            Arg.Is<GetObjectRequest>(r => r.BucketName == "prod-private" && r.Key == "consent/s1/f.pdf"), Arg.Any<CancellationToken>());
        await _backupS3.Received(1).PutObjectAsync(
            Arg.Is<PutObjectRequest>(r => r.BucketName == BackupBucket && r.Key == "private/consent/s1/f.pdf"), Arg.Any<CancellationToken>());
    }

    // RUN12: R2ExportJob's summary adds both buckets together; each bucket's own line shows the private copy ran.
    [Fact]
    public async Task RunAsync_LogsEachBucketOnItsOwnLine_AndTheTotalIsUnchanged()
    {
        _sourceS3.ListObjectsV2Async(Arg.Is<ListObjectsV2Request>(r => r.BucketName == SourceBucket), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [new S3Object { Key = "s1/portfolio/a.png", ETag = "\"p\"" }], IsTruncated = false });
        _sourceS3.ListObjectsV2Async(Arg.Is<ListObjectsV2Request>(r => r.BucketName == "prod-private"), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response
            {
                S3Objects = [new S3Object { Key = "reports/industry/r.json", ETag = "\"same\"" }, new S3Object { Key = "consent/s1/f.pdf", ETag = "\"new\"" }],
                IsTruncated = false,
            });
        _backupS3.GetObjectMetadataAsync(Arg.Is<GetObjectMetadataRequest>(r => r.Key == "private/reports/industry/r.json"), Arg.Any<CancellationToken>())
            .Returns(new GetObjectMetadataResponse { ETag = "\"same\"" });
        _backupS3.GetObjectMetadataAsync(Arg.Is<GetObjectMetadataRequest>(r => r.Key != "private/reports/industry/r.json"), Arg.Any<CancellationToken>())
            .Returns<GetObjectMetadataResponse>(_ => throw NotFound());
        _sourceS3.GetObjectAsync(Arg.Any<GetObjectRequest>(), Arg.Any<CancellationToken>()).Returns(_ => FakeGetObjectResponse());
        ListLogger<R2ExportService> logger = new();
        R2ExportService sut = Sut(new R2Options { BucketName = SourceBucket, PrivateBucketName = "prod-private", BackupBucketName = BackupBucket }, logger);

        R2ExportResult result = await sut.RunAsync(default);

        result.Should().Be(new R2ExportResult(2, 1, 0));
        logger.Messages(LogLevel.Information).Should().Equal(
            "R2ExportService public bucket: 1 copied, 0 already up to date, 0 failed, expired: 0 (0 backup(s) of removed files waiting, 0 failed to delete)",
            "R2ExportService private bucket: 1 copied, 1 already up to date, 0 failed, expired: 0 (0 backup(s) of removed files waiting, 0 failed to delete)");
        logger.Entries.Should().NotContain(e =>
            e.Message.Contains(SourceBucket) || e.Message.Contains("prod-private") || e.Message.Contains(BackupBucket)
            || e.Message.Contains(".png") || e.Message.Contains(".json") || e.Message.Contains(".pdf"));
    }

    [Fact]
    public async Task RunAsync_NoPrivateBucketConfigured_LogsThePublicLineOnly()
    {
        _sourceS3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [], IsTruncated = false });
        ListLogger<R2ExportService> logger = new();
        R2ExportService sut = Sut(new R2Options { BucketName = SourceBucket, BackupBucketName = BackupBucket }, logger);

        await sut.RunAsync(default);

        logger.Messages(LogLevel.Information).Should().Equal("R2ExportService public bucket: 0 copied, 0 already up to date, 0 failed, expired: 0 (0 backup(s) of removed files waiting, 0 failed to delete)");
    }

    [Fact]
    public async Task RunAsync_EveryObjectFails_LogsTheBucketLineThenStillThrows()
    {
        _sourceS3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .Returns(new ListObjectsV2Response { S3Objects = [new S3Object { Key = "a.png", ETag = "\"1\"" }], IsTruncated = false });
        _backupS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Arg.Any<CancellationToken>())
            .Returns<GetObjectMetadataResponse>(_ => throw new AmazonS3Exception("forbidden") { StatusCode = HttpStatusCode.Forbidden });
        ListLogger<R2ExportService> logger = new();
        R2ExportService sut = Sut(new R2Options { BucketName = SourceBucket, BackupBucketName = BackupBucket }, logger);

        Func<Task> act = () => sut.RunAsync(default);

        await act.Should().ThrowAsync<InvalidOperationException>();
        logger.Messages(LogLevel.Information).Should().Equal(
            "R2ExportService public bucket: 0 copied, 0 already up to date, 1 failed, expired: 0 (0 backup(s) of removed files waiting, 0 failed to delete, expiry skipped)");
        await _backupS3.DidNotReceive().ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>());
    }

    // ── RUN16 (counsel 5.11 (3)): file backups are kept for 30 days ─────────────────────────────

    private void LivePublic(params string[] keys) =>
        _sourceS3.ListObjectsV2Async(Arg.Is<ListObjectsV2Request>(r => r.BucketName == SourceBucket), Arg.Any<CancellationToken>())
            .Returns(_ => new ListObjectsV2Response
            {
                S3Objects = keys.Select(k => new S3Object { Key = k, ETag = "\"same\"" }).ToList(),
                IsTruncated = false,
            });

    private void LivePrivate(params string[] keys) =>
        _sourceS3.ListObjectsV2Async(Arg.Is<ListObjectsV2Request>(r => r.BucketName == "prod-private"), Arg.Any<CancellationToken>())
            .Returns(_ => new ListObjectsV2Response
            {
                S3Objects = keys.Select(k => new S3Object { Key = k, ETag = "\"same\"" }).ToList(),
                IsTruncated = false,
            });

    /// <summary>The whole backup bucket; the service asks for "private/" or for everything.</summary>
    private void Backup(params string[] keys)
    {
        _backupS3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                string? prefix = call.Arg<ListObjectsV2Request>().Prefix;
                return new ListObjectsV2Response
                {
                    S3Objects = keys.Where(k => prefix is null || k.StartsWith(prefix, StringComparison.Ordinal))
                        .Select(k => new S3Object { Key = k }).ToList(),
                    IsTruncated = false,
                };
            });
        // Every live copy is up to date, so nothing is copied and only the expiry step acts.
        _backupS3.GetObjectMetadataAsync(Arg.Any<GetObjectMetadataRequest>(), Arg.Any<CancellationToken>())
            .Returns(new GetObjectMetadataResponse { ETag = "\"same\"" });
    }

    private Task DeletedFromBackup(string key, int times) =>
        _backupS3.Received(times).DeleteObjectAsync(
            Arg.Is<DeleteObjectRequest>(r => r.BucketName == BackupBucket && r.Key == key), Arg.Any<CancellationToken>());

    [Fact]
    public async Task Expiry_ACopyWhoseFileIsGone_IsKeptOn_Day29_AndDeletedOn_Day30()
    {
        LivePublic("s1/portfolio/kept.png");
        Backup("s1/portfolio/kept.png", "s1/pending/gone.jpg");
        R2ExportService sut = CreateSut();

        R2ExportResult first = await sut.RunAsync(default);
        first.Expired.Should().Be(0);
        BackupObjectExpiry row = _db.BackupObjectExpiries.Should().ContainSingle().Subject;
        row.Bucket.Should().Be("public");
        row.FirstSeenMissingAt.Should().Be(_time.GetUtcNow().UtcDateTime);

        _time.Advance(TimeSpan.FromDays(29));
        (await sut.RunAsync(default)).Expired.Should().Be(0);
        await DeletedFromBackup("s1/pending/gone.jpg", 0);

        _time.Advance(TimeSpan.FromDays(1));
        (await sut.RunAsync(default)).Expired.Should().Be(1);
        await DeletedFromBackup("s1/pending/gone.jpg", 1);
        await DeletedFromBackup("s1/portfolio/kept.png", 0);
        _db.BackupObjectExpiries.Should().BeEmpty();
    }

    [Fact]
    public async Task Expiry_AFileThatComesBack_StopsItsClock_AndIsNeverPurged()
    {
        Backup("s1/a.png");
        LivePublic("s1/other.png");
        R2ExportService sut = CreateSut();
        await sut.RunAsync(default);
        _db.BackupObjectExpiries.Should().ContainSingle();

        // Restored on day 10: live again, the clock goes.
        _time.Advance(TimeSpan.FromDays(10));
        LivePublic("s1/other.png", "s1/a.png");
        await sut.RunAsync(default);
        _db.BackupObjectExpiries.Should().BeEmpty();

        // Gone again on day 31: a new clock starts; nothing is deleted on the old one.
        _time.Advance(TimeSpan.FromDays(21));
        LivePublic("s1/other.png");
        (await sut.RunAsync(default)).Expired.Should().Be(0);
        await DeletedFromBackup("s1/a.png", 0);
        _db.BackupObjectExpiries.Should().ContainSingle().Which.FirstSeenMissingAt.Should().Be(_time.GetUtcNow().UtcDateTime);
    }

    [Fact]
    public async Task Expiry_AnErrorListingTheLiveBucket_ExpiresNothingThatNight()
    {
        _db.BackupObjectExpiries.Add(new BackupObjectExpiry
        {
            Bucket = "public",
            KeyHash = R2ExportService.Hash("s1/gone.png"),
            FirstSeenMissingAt = _time.GetUtcNow().UtcDateTime.AddDays(-40),
        });
        await _db.SaveChangesAsync();
        Backup("s1/gone.png");
        _sourceS3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new AmazonS3Exception("listing failed") { StatusCode = HttpStatusCode.InternalServerError });

        Func<Task> act = () => CreateSut().RunAsync(default);

        await act.Should().ThrowAsync<AmazonS3Exception>();
        await _backupS3.DidNotReceive().DeleteObjectAsync(Arg.Any<DeleteObjectRequest>(), Arg.Any<CancellationToken>());
        _db.BackupObjectExpiries.Should().ContainSingle();
    }

    [Fact]
    public async Task Expiry_AnEmptyLiveListing_WithCopiesInTheBackup_StartsNoClockAndDeletesNothing()
    {
        LivePublic();
        Backup("s1/a.png", "s1/b.png");
        ListLogger<R2ExportService> logger = new();

        R2ExportResult result = await Sut(new R2Options { BucketName = SourceBucket, BackupBucketName = BackupBucket }, logger).RunAsync(default);

        result.Expired.Should().Be(0);
        _db.BackupObjectExpiries.Should().BeEmpty();
        logger.Messages(LogLevel.Warning).Should().ContainSingle().Which.Should().Contain("backup expiry skipped tonight");
        logger.Messages(LogLevel.Information).Should().ContainSingle().Which.Should().EndWith("expiry skipped)");
    }

    [Fact]
    public async Task Expiry_AnErrorListingTheBackup_SkipsExpiry_AndTheBackupStillSucceeds()
    {
        LivePublic("s1/a.png");
        Backup("s1/a.png");
        _backupS3.ListObjectsV2Async(Arg.Any<ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new AmazonS3Exception("denied") { StatusCode = HttpStatusCode.Forbidden });
        ListLogger<R2ExportService> logger = new();

        R2ExportResult result = await Sut(new R2Options { BucketName = SourceBucket, BackupBucketName = BackupBucket }, logger).RunAsync(default);

        result.Should().Be(new R2ExportResult(0, 1, 0, 0));
        logger.Messages(LogLevel.Warning).Should().ContainSingle().Which.Should().Be(
            "R2ExportService public bucket: backup expiry skipped tonight (AmazonS3Exception)");
    }

    [Fact]
    public async Task Expiry_PrivateCopies_HaveTheirOwnClock_AndThePublicPassNeverTouchesThem()
    {
        LivePublic("s1/portfolio/p.png");
        LivePrivate("consent/s1/live.pdf");
        Backup("s1/portfolio/p.png", "private/consent/s1/live.pdf", "private/consent/s1/erased.pdf");
        R2ExportService sut = Sut(new R2Options { BucketName = SourceBucket, PrivateBucketName = "prod-private", BackupBucketName = BackupBucket });

        await sut.RunAsync(default);
        _db.BackupObjectExpiries.Should().ContainSingle().Which.Should().Match<BackupObjectExpiry>(e =>
            e.Bucket == "private" && e.KeyHash == R2ExportService.Hash("private/consent/s1/erased.pdf"));

        _time.Advance(TimeSpan.FromDays(30));
        R2ExportResult result = await sut.RunAsync(default);

        result.Expired.Should().Be(1);
        await DeletedFromBackup("private/consent/s1/erased.pdf", 1);
        await _backupS3.Received(1).DeleteObjectAsync(Arg.Any<DeleteObjectRequest>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Expiry_AFailedDelete_KeepsTheClock_ForTheNextNight()
    {
        LivePublic("s1/x.png");
        Backup("s1/x.png", "s1/gone.png");
        _backupS3.DeleteObjectAsync(Arg.Any<DeleteObjectRequest>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new AmazonS3Exception("denied") { StatusCode = HttpStatusCode.Forbidden });
        ListLogger<R2ExportService> logger = new();
        R2ExportService sut = Sut(new R2Options { BucketName = SourceBucket, BackupBucketName = BackupBucket }, logger);
        await sut.RunAsync(default);
        _time.Advance(TimeSpan.FromDays(30));

        R2ExportResult result = await sut.RunAsync(default);

        result.Expired.Should().Be(0);
        _db.BackupObjectExpiries.Should().ContainSingle();
        logger.Messages(LogLevel.Information).Last().Should().EndWith("expired: 0 (0 backup(s) of removed files waiting, 1 failed to delete)");
    }

    [Fact]
    public async Task Expiry_StoresAHashNotTheKey_AndLogsNoKeyOrBucketName()
    {
        LivePublic("s1/x.png");
        Backup("s1/x.png", "s1/clients/secret-name.png");
        ListLogger<R2ExportService> logger = new();

        await Sut(new R2Options { BucketName = SourceBucket, BackupBucketName = BackupBucket }, logger).RunAsync(default);

        BackupObjectExpiry row = _db.BackupObjectExpiries.Should().ContainSingle().Subject;
        row.KeyHash.Should().MatchRegex("^[0-9a-f]{64}$").And.Be(R2ExportService.Hash("s1/clients/secret-name.png"));
        logger.Entries.Should().NotContain(e =>
            e.Message.Contains("secret-name") || e.Message.Contains(SourceBucket) || e.Message.Contains(BackupBucket));
    }
}
