using Amazon.S3;
using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Jobs;

public class OrphanedObjectSweepJobTests
{
    private const string Address = FakeStorage.PublicUrl;
    private static readonly DateTimeOffset Now = new(2026, 11, 17, 12, 0, 0, TimeSpan.Zero);
    private static readonly DateTime Old = Now.UtcDateTime.AddDays(-30);

    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IR2Service _r2 = FakeStorage.Create();
    private readonly ListLogger<OrphanedObjectSweepJob> _logger = new();
    private readonly Guid _studio = Guid.NewGuid();

    private Task Run(IAppDbContext? db = null, string? mode = null) =>
        new OrphanedObjectSweepJob(_r2, new StoredObjectReferenceReader(db ?? _db, _r2), new FixedTimeProvider(Now),
                Options.Create(new OrphanedObjectSweepOptions { Mode = mode }), _logger)
            .RunAsync();

    private void Bucket(params R2ObjectInfo[] objects) =>
        _r2.ListAllExceptAsync(StorageBucket.Public, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>()).Returns(objects);

    private string Summary => _logger.Messages(LogLevel.Information).Single(m => m.Contains("listed") && !m.Contains("private bucket"));

    [Fact]
    public async Task ReportsOnlyTheUnreferencedOldObjects_AndDeletesNothing()
    {
        string referenced = $"{_studio}/portfolio/a/1.jpg";
        _db.PortfolioImages.Add(new PortfolioImage { StudioId = _studio, ArtistId = Guid.NewGuid(), ImageUrl = $"{Address}/{referenced}" });
        await _db.SaveChangesAsync();
        Bucket(
            new R2ObjectInfo(referenced, Old, 10),
            new R2ObjectInfo($"{_studio}/portfolio/a/2.jpg", Old, 20),
            new R2ObjectInfo($"{_studio}/portfolio/a/3.jpg", Old, 30),
            new R2ObjectInfo($"{_studio}/designs/d/4.png", Old, 40));

        await Run();

        _logger.Messages(LogLevel.Information).Should().Contain(
            $"OrphanedObjectSweepJob (report-only) would delete 2 object(s), 50 bytes, owner {_studio}, area portfolio");
        _logger.Messages(LogLevel.Information).Should().Contain(
            $"OrphanedObjectSweepJob (report-only) would delete 1 object(s), 40 bytes, owner {_studio}, area designs");
        Summary.Should().Contain("listed 4 object(s)").And.Contain("1 referenced").And.Contain("3 unreferenced (90 bytes)").And.Contain("deleted 0");
        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _r2.DidNotReceive().CopyAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task ObjectsYoungerThanTheMinimumAge_AreNeverCandidates()
    {
        Bucket(new R2ObjectInfo($"{_studio}/appointments/pending/s/Reference/1.jpg", Now.UtcDateTime.AddDays(-6), 10));

        await Run();

        Summary.Should().Contain("1 younger than 7 days").And.Contain("0 unreferenced");
    }

    // The boundary: exactly at the cutoff is still too young (>=), one second past it is a candidate.
    [Fact]
    public async Task AnObjectExactlyAtTheCutoff_IsStillTooYoung_OneSecondOlderIsACandidate()
    {
        DateTime cutoff = Now.UtcDateTime - OrphanedObjectSweepJob.MinimumAge;
        Bucket(
            new R2ObjectInfo($"{_studio}/portfolio/a/at.jpg", cutoff, 10),
            new R2ObjectInfo($"{_studio}/portfolio/a/past.jpg", cutoff.AddSeconds(-1), 20));

        await Run();

        Summary.Should().Contain("1 younger than 7 days").And.Contain("1 unreferenced (20 bytes)");
    }

    // The G-1 shape: the same instant arriving with a non-UTC Kind must give the same verdict. Runs the real
    // R2Service listing (S3 faked). Both sides of the cutoff, because a zone ahead of UTC shifts a Local value
    // one way and a wrong ToUniversalTime() on an Unspecified value shifts it the other: on a non-UTC machine
    // (Paris here) one of the two cases flips if the normalization regresses. On a UTC runner they agree.
    [Theory]
    [InlineData(30, 3, 0)]   // 30 min younger than the cutoff: all three too young
    [InlineData(-30, 0, 3)]  // 30 min older: all three candidates
    public async Task TheSameInstantInAnyKind_GetsTheSameVerdict(int minutesFromCutoff, int young, int unreferenced)
    {
        DateTime justYoung = Now.UtcDateTime - OrphanedObjectSweepJob.MinimumAge + TimeSpan.FromMinutes(minutesFromCutoff);
        IAmazonS3 s3 = Substitute.For<IAmazonS3>();
        s3.ListObjectsV2Async(Arg.Any<Amazon.S3.Model.ListObjectsV2Request>(), Arg.Any<CancellationToken>())
            .Returns(new Amazon.S3.Model.ListObjectsV2Response
            {
                S3Objects =
                [
                    new Amazon.S3.Model.S3Object { Key = $"{_studio}/portfolio/a/utc.jpg", LastModified = justYoung, Size = 1 },
                    new Amazon.S3.Model.S3Object { Key = $"{_studio}/portfolio/a/local.jpg", LastModified = justYoung.ToLocalTime(), Size = 1 },
                    new Amazon.S3.Model.S3Object { Key = $"{_studio}/portfolio/a/unspec.jpg", LastModified = DateTime.SpecifyKind(justYoung, DateTimeKind.Unspecified), Size = 1 },
                ],
            });
        R2Service r2 = new(s3, Options.Create(new R2Options { BucketName = "b", PublicUrl = Address }));

        await new OrphanedObjectSweepJob(r2, new StoredObjectReferenceReader(_db, r2), new FixedTimeProvider(Now),
            Options.Create(new OrphanedObjectSweepOptions()), _logger).RunAsync();

        Summary.Should().Contain($"{young} younger than 7 days").And.Contain($"{unreferenced} unreferenced");
    }

    [Theory]
    [InlineData("consent/{0}/form.pdf")]
    [InlineData("reports/industry/2026-11.json")]
    public async Task ExcludedPrefixes_AreNeverCandidates(string keyFormat)
    {
        Bucket(new R2ObjectInfo(string.Format(keyFormat, _studio), Old, 10));

        await Run();

        Summary.Should().Contain("1 excluded").And.Contain("0 unreferenced");
    }

    [Fact]
    public async Task GuestPendingUploads_AreSwept_NotExcluded()
    {
        Bucket(new R2ObjectInfo($"appointments/guest-pending/{Guid.NewGuid()}/reference/1.jpg", Old, 10));

        await Run();

        _logger.Messages(LogLevel.Information).Should().Contain(
            "OrphanedObjectSweepJob (report-only) would delete 1 object(s), 10 bytes, owner platform, area appointments/guest-pending");
    }

    [Fact]
    public async Task AReferenceSourceThatFails_FailsTheRun_InsteadOfReportingEverythingAsOrphaned()
    {
        Bucket(new R2ObjectInfo($"{_studio}/portfolio/a/1.jpg", Old, 10));
        IAppDbContext broken = Substitute.For<IAppDbContext>();
        broken.PortfolioImages.Returns(_ => throw new InvalidOperationException("database unreachable"));

        Func<Task> act = () => Run(broken);

        await act.Should().ThrowAsync<InvalidOperationException>();
        _logger.Entries.Should().BeEmpty();
    }

    // RUN12: since RUN10 only {studioId}/portfolio/ belongs in the public bucket; anything else is counted, never acted on.
    [Fact]
    public async Task ThePublicSummary_CountsObjectsOutsideTheAllowlist_WhateverTheirAge()
    {
        Bucket(
            new R2ObjectInfo($"{_studio}/portfolio/a/1.jpg", Old, 10),
            new R2ObjectInfo($"{_studio}/portfolio/a/young.jpg", Now.UtcDateTime.AddDays(-1), 20),
            new R2ObjectInfo($"{_studio}/designs/d/4.png", Old, 40),
            new R2ObjectInfo($"{_studio}/appointments/a/young.png", Now.UtcDateTime.AddDays(-1), 1),
            new R2ObjectInfo("backup-test/probe.txt", Old, 5),
            new R2ObjectInfo($"consent/{_studio}/form.pdf", Old, 3));
        _r2.ListAllExceptAsync(StorageBucket.Private, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new R2ObjectInfo($"{_studio}/clients/c/photos/1.jpg", Old, 7)]);

        await Run();

        Summary.Should().Contain("deleted 0. Outside the public allowlist (reported only): 4 object(s), 49 bytes. References:")
            .And.EndWith("_quarantine/ not listed");
        _logger.Messages(LogLevel.Information).Single(m => m.StartsWith("OrphanedObjectSweepJob (private bucket, report-only) listed"))
            .Should().NotContain("allowlist").And.Contain("deleted 0. References:");
        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void OutsideAllowlist_IsEveryListedKeyThatIsNotUnderAStudiosPortfolio()
    {
        R2ObjectInfo[] listed =
        [
            new($"{_studio}/portfolio/a/1.jpg", Old, 1),
            new($"{_studio}/portfolio", Old, 2),
            new($"appointments/guest-pending/{_studio}/reference/1.jpg", Old, 4),
            new("portfolio/x.jpg", Old, 8),
            new($"{_studio}/designs/portfolio/1.jpg", Old, 16),
        ];

        OrphanedObjectSweepJob.OutsideAllowlist(listed).Should().Be((4, 30L));
        OrphanedObjectSweepJob.OutsideAllowlist([]).Should().Be((0, 0L));
    }

    // RUN10: the quarantine folder's lock and expiry rules exist on the public bucket only.
    [Fact]
    public async Task ThePrivateBucket_IsReported_AndNeverTouched_EvenInQuarantineMode()
    {
        await AnyReference();
        string referenced = $"{_studio}/clients/c/photos/1.jpg";
        _db.AppointmentAttachments.Add(new AppointmentAttachment { StudioId = _studio, AppointmentId = Guid.NewGuid(), ImageUrl = FakeStorage.PrivateRef(referenced) });
        await _db.SaveChangesAsync();
        _r2.ListAllExceptAsync(StorageBucket.Private, Arg.Any<IReadOnlyCollection<string>>(), Arg.Any<CancellationToken>())
            .Returns([new R2ObjectInfo(referenced, Old, 10), new R2ObjectInfo($"{_studio}/clients/c/photos/2.jpg", Old, 20)]);

        await Run(mode: "Quarantine");

        _logger.Messages(LogLevel.Information).Should().Contain(
            $"OrphanedObjectSweepJob (private bucket, report-only) would delete 1 object(s), 20 bytes, owner {_studio}, area clients");
        await _r2.DidNotReceive().CopyAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("11111111-1111-1111-1111-111111111111/portfolio/a/1.jpg", "11111111-1111-1111-1111-111111111111", "portfolio")]
    [InlineData("11111111-1111-1111-1111-111111111111/portfolio/1.jpg", "11111111-1111-1111-1111-111111111111", "portfolio")]
    [InlineData("11111111-1111-1111-1111-111111111111/1.jpg", "11111111-1111-1111-1111-111111111111", "(root)")]
    [InlineData("appointments/guest-pending/g/area/1.jpg", "platform", "appointments/guest-pending")]
    [InlineData("loose-file.jpg", "platform", "(root)")]
    public void Classify_NamesTheOwnerAndArea_NeverTheFile(string key, string owner, string area)
    {
        OrphanedObjectSweepJob.Classify(key).Should().Be((owner, area));
    }

    // ---- Phase 3: the mode switch and the quarantine move ----

    private const string QuarantineDay = "_quarantine/2026-11-17/";

    // A faithful server-side copy: the HEAD of _quarantine/<day>/<key> answers with the original's size and ETag.
    private void CopiesVerify() =>
        _r2.HeadAsync(StorageBucket.Public, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(ci => StatOf(ci.Arg<string>()[QuarantineDay.Length..]));

    private readonly Dictionary<string, R2ObjectStat> _stats = [];
    private R2ObjectStat? StatOf(string key) => _stats.TryGetValue(key, out R2ObjectStat? stat) ? stat : null;

    // ETags arrive quoted from the listing and the HEAD alike; the copy's is given unquoted to pin that the
    // comparison is on the value inside the quotes.
    private R2ObjectInfo Obj(string key, long size, DateTime? at = null)
    {
        string etag = $"md5-{key.GetHashCode():x8}";
        _stats[key] = new R2ObjectStat(size, etag);
        return new R2ObjectInfo(key, at ?? Old, size, $"\"{etag}\"");
    }

    private string QuarantineSummary =>
        _logger.Entries.Single(e => e.Message.StartsWith("OrphanedObjectSweepJob (quarantine) listed")).Message;


    // A row pointing at an object outside the bucket: the reader returns at least one key, so the
    // "no keys at all" brake doesn't fire in tests that are about something else.
    private async Task AnyReference()
    {
        _db.PortfolioImages.Add(new PortfolioImage { StudioId = _studio, ArtistId = Guid.NewGuid(), ImageUrl = $"{Address}/{_studio}/portfolio/a/kept-elsewhere.jpg" });
        await _db.SaveChangesAsync();
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ReportOnly")]
    public async Task WithoutTheSwitch_TheJobIsReportOnly_AndTouchesNothing(string? mode)
    {
        Bucket(Obj($"{_studio}/portfolio/a/1.jpg", 10));

        await Run(mode: mode);

        Summary.Should().StartWith("OrphanedObjectSweepJob (report-only)");
        await _r2.DidNotReceive().CopyAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // A typo must never switch the move on, and must not pass unnoticed either.
    [Theory]
    [InlineData("Quarantined")]
    [InlineData("Delete")]
    [InlineData("HardDelete")]
    public async Task AnUnknownMode_RunsReportOnly_AndSaysSo(string mode)
    {
        Bucket(Obj($"{_studio}/portfolio/a/1.jpg", 10));

        await Run(mode: mode);

        _logger.Messages(LogLevel.Warning).Should().ContainSingle(m => m.Contains($"'{mode}'") && m.Contains("running report-only"));
        Summary.Should().StartWith("OrphanedObjectSweepJob (report-only)");
        await _r2.DidNotReceive().CopyAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task EveryRun_SkipsTheQuarantineFolderAtTheListCall()
    {
        Bucket();

        await Run();
        await Run(mode: "Quarantine");

        await _r2.Received(2).ListAllExceptAsync(
            StorageBucket.Public, Arg.Is<IReadOnlyCollection<string>>(c => c.Contains("_quarantine/")), Arg.Any<CancellationToken>());
        await _r2.DidNotReceive().ListByPrefixAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // RUN12: the count is a report; an object outside the allowlist moves only if it is an unreferenced old object anyway.
    [Fact]
    public async Task Quarantine_CountsObjectsOutsideTheAllowlist_AndMovesNoneOfThemBecauseOfIt()
    {
        string referenced = $"{_studio}/designs/d/kept.png";
        _db.PortfolioImages.Add(new PortfolioImage { StudioId = _studio, ArtistId = Guid.NewGuid(), ImageUrl = $"{Address}/{referenced}" });
        await _db.SaveChangesAsync();
        Bucket(Obj(referenced, 40), Obj($"{_studio}/portfolio/a/1.jpg", 10, Now.UtcDateTime.AddDays(-1)));
        CopiesVerify();

        await Run(mode: "Quarantine");

        QuarantineSummary.Should().Contain("hard-deleted 0. Outside the public allowlist (reported only): 1 object(s), 40 bytes. References:")
            .And.EndWith("_quarantine/ not listed");
        await _r2.DidNotReceive().CopyAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Quarantine_MovesOnlyTheUnreferencedOldObjects_CopyThenVerifyThenDelete()
    {
        string referenced = $"{_studio}/portfolio/a/1.jpg";
        string orphan = $"{_studio}/portfolio/a/2.jpg";
        _db.PortfolioImages.Add(new PortfolioImage { StudioId = _studio, ArtistId = Guid.NewGuid(), ImageUrl = $"{Address}/{referenced}" });
        await _db.SaveChangesAsync();
        Bucket(
            Obj(referenced, 10),
            Obj(orphan, 20),
            Obj($"{_studio}/portfolio/a/young.jpg", 30, Now.UtcDateTime.AddDays(-1)),
            Obj($"consent/{_studio}/form.pdf", 40));
        CopiesVerify();

        await Run(mode: "Quarantine");

        Received.InOrder(() =>
        {
            _r2.CopyAsync(StorageBucket.Public, orphan, QuarantineDay + orphan, Arg.Any<CancellationToken>());
            _r2.HeadAsync(StorageBucket.Public, QuarantineDay + orphan, Arg.Any<CancellationToken>());
            _r2.DeleteAsync(StorageBucket.Public, orphan, Arg.Any<CancellationToken>());
        });
        await _r2.Received(1).CopyAsync(StorageBucket.Public, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _r2.Received(1).DeleteAsync(StorageBucket.Public, Arg.Any<string>(), Arg.Any<CancellationToken>());
        _logger.Messages(LogLevel.Information).Should().Contain(
            $"OrphanedObjectSweepJob (quarantine) moved 1 object(s), 20 bytes, owner {_studio}, area portfolio to _quarantine/2026-11-17/");
        QuarantineSummary.Should()
            .Contain("listed 4 object(s): 1 excluded, 1 younger than 7 days, 1 referenced, 1 unreferenced (20 bytes)")
            .And.Contain("moved 1 (20 bytes) to _quarantine/2026-11-17/")
            .And.Contain("0 copy failed, 0 copy not verified, 0 copied but original kept; hard-deleted 0")
            .And.Contain("_quarantine/ not listed");
    }

    [Fact]
    public async Task AFailedCopy_LeavesTheOriginal_AndTheNextObjectStillMoves()
    {
        await AnyReference();
        string bad = $"{_studio}/portfolio/a/bad.jpg";
        string good = $"{_studio}/portfolio/a/good.jpg";
        Bucket(Obj(bad, 10), Obj(good, 20));
        CopiesVerify();
        _r2.CopyAsync(StorageBucket.Public, bad, Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => throw new AmazonS3Exception("boom") { ErrorCode = "InternalError", StatusCode = System.Net.HttpStatusCode.InternalServerError });

        await Run(mode: "Quarantine");

        await _r2.DidNotReceive().DeleteAsync(StorageBucket.Public, bad, Arg.Any<CancellationToken>());
        await _r2.Received(1).DeleteAsync(StorageBucket.Public, good, Arg.Any<CancellationToken>());
        _logger.Messages(LogLevel.Warning).Should().ContainSingle(m =>
            m.Contains("copy failed for one object") && m.Contains("InternalError (500)") && m.Contains("the original stays in place"));
        QuarantineSummary.Should().Contain("moved 1 (20 bytes)").And.Contain("1 copy failed");
    }

    // The copy must read back with the original's size AND ETag before the original is deleted. A length is
    // not an identity: the same-size, different-ETag case is the one a size-only check would have passed.
    [Theory]
    [InlineData("missing", "the copy is missing")]
    [InlineData("shorter", "the copy is 19 bytes against 20")]
    [InlineData("same size, other content", "the copy's ETag differs from the original's")]
    [InlineData("copy without an ETag", "an ETag is missing")]
    public async Task ACopyThatDoesNotVerify_NeverDeletesTheOriginal(string copyState, string reason)
    {
        await AnyReference();
        string orphan = $"{_studio}/portfolio/a/2.jpg";
        Bucket(Obj(orphan, 20), Obj($"{_studio}/portfolio/a/3.jpg", 30));
        CopiesVerify();
        string etag = _stats[orphan].ETag!;
        R2ObjectStat? copy = copyState switch
        {
            "missing" => null,
            "shorter" => new R2ObjectStat(19, etag),
            "same size, other content" => new R2ObjectStat(20, "md5-somethingelse"),
            _ => new R2ObjectStat(20, null),
        };
        _r2.HeadAsync(StorageBucket.Public, QuarantineDay + orphan, Arg.Any<CancellationToken>()).Returns(copy);

        await Run(mode: "Quarantine");

        await _r2.DidNotReceive().DeleteAsync(StorageBucket.Public, orphan, Arg.Any<CancellationToken>());
        _logger.Messages(LogLevel.Warning).Should().ContainSingle(m => m.Contains("verify failed") && m.Contains(reason));
        QuarantineSummary.Should().Contain("1 copy not verified").And.Contain("moved 1 (30 bytes)");
    }

    // The source's ETag comes from the listing. A listing without one can't be verified against: refuse.
    [Fact]
    public async Task AnOriginalListedWithoutAnETag_IsNeverDeleted()
    {
        await AnyReference();
        string orphan = $"{_studio}/portfolio/a/2.jpg";
        Bucket(Obj(orphan, 20) with { ETag = null }, Obj($"{_studio}/portfolio/a/3.jpg", 30));
        CopiesVerify();

        await Run(mode: "Quarantine");

        await _r2.DidNotReceive().DeleteAsync(StorageBucket.Public, orphan, Arg.Any<CancellationToken>());
        QuarantineSummary.Should().Contain("1 copy not verified");
    }

    // Retries off: a refusal or an all-failed run must land in Failed once, not retry ten times.
    [Fact]
    public void TheJobNeverRetries()
    {
        typeof(OrphanedObjectSweepJob).GetCustomAttributes(typeof(Hangfire.AutomaticRetryAttribute), inherit: false)
            .Cast<Hangfire.AutomaticRetryAttribute>().Should().ContainSingle().Which.Attempts.Should().Be(0);
    }

    [Fact]
    public async Task BothModes_SayTheQuarantineWasNotListed()
    {
        await AnyReference();
        Bucket(Obj($"{_studio}/portfolio/a/2.jpg", 20));
        CopiesVerify();

        await Run();
        await Run(mode: "Quarantine");

        _logger.Messages(LogLevel.Information).Single(m => m.StartsWith("OrphanedObjectSweepJob (report-only) listed"))
            .Should().EndWith("_quarantine/ not listed");
        QuarantineSummary.Should().EndWith("_quarantine/ not listed");
    }

    [Fact]
    public async Task AFailedDelete_IsCountedAsCopiedButKept()
    {
        await AnyReference();
        string orphan = $"{_studio}/portfolio/a/2.jpg";
        Bucket(Obj(orphan, 20), Obj($"{_studio}/portfolio/a/3.jpg", 30));
        CopiesVerify();
        _r2.DeleteAsync(StorageBucket.Public, orphan, Arg.Any<CancellationToken>())
            .Returns(_ => throw new AmazonS3Exception("locked") { ErrorCode = "ObjectLockedByBucketPolicy", StatusCode = System.Net.HttpStatusCode.Conflict });

        await Run(mode: "Quarantine");

        _logger.Messages(LogLevel.Warning).Should().ContainSingle(m =>
            m.Contains("delete failed") && m.Contains("ObjectLockedByBucketPolicy (409)") && m.Contains("a copy is in quarantine"));
        QuarantineSummary.Should().Contain("1 copied but original kept").And.Contain("moved 1 (30 bytes)");
    }

    // Every move failing is systemic (lost permission, a lock on the wrong prefix): fail the job so it is seen.
    [Fact]
    public async Task EveryMoveFailing_FailsTheJob_AfterLoggingTheSummary()
    {
        await AnyReference();
        Bucket(Obj($"{_studio}/portfolio/a/2.jpg", 20));
        _r2.CopyAsync(StorageBucket.Public, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => throw new AmazonS3Exception("denied") { ErrorCode = "AccessDenied", StatusCode = System.Net.HttpStatusCode.Forbidden });

        Func<Task> act = () => Run(mode: "Quarantine");

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*all 1 move(s) failed*");
        QuarantineSummary.Should().Contain("moved 0 (0 bytes)").And.Contain("1 copy failed");
    }

    // A brake that engages silently is not a brake: the refusal fails the job (after logging) so the alert sees it.
    [Fact]
    public async Task AReferenceReaderThatReturnsNoKeys_RefusesToMoveAnything_AndFailsTheJob()
    {
        Bucket(Obj($"{_studio}/portfolio/a/1.jpg", 10));

        Func<Task> act = () => Run(mode: "Quarantine");

        await act.Should().ThrowAsync<InvalidOperationException>().WithMessage("*refused to move anything*");
        _logger.Messages(LogLevel.Error).Should().ContainSingle(m =>
            m.StartsWith("OrphanedObjectSweepJob (quarantine, refused)") && m.Contains("moved 0 because the reference reader returned no keys at all"));
        await _r2.DidNotReceive().CopyAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // The brake's boundary: at 20 candidates, 10 unreferenced (exactly half) moves; 11 refuses.
    [Theory]
    [InlineData(10, false)]
    [InlineData(11, true)]
    public async Task MoreThanHalfOfTheCandidatesUnreferenced_RefusesToMove(int unreferenced, bool refused)
    {
        List<R2ObjectInfo> objects = [];
        for (int i = 0; i < 20; i++)
        {
            string key = $"{_studio}/portfolio/a/{i}.jpg";
            objects.Add(Obj(key, 1));
            if (i >= unreferenced)
                _db.PortfolioImages.Add(new PortfolioImage { StudioId = _studio, ArtistId = Guid.NewGuid(), ImageUrl = $"{Address}/{key}" });
        }
        await _db.SaveChangesAsync();
        Bucket([.. objects]);
        CopiesVerify();

        Func<Task> act = () => Run(mode: "Quarantine");

        if (refused) await act.Should().ThrowAsync<InvalidOperationException>();
        else await act.Should().NotThrowAsync();
        if (refused)
        {
            _logger.Messages(LogLevel.Error).Should().ContainSingle(m => m.Contains("moved 0 because 11 of 20 candidates look unreferenced, more than 50%"));
            await _r2.DidNotReceive().CopyAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        }
        else
        {
            _logger.Messages(LogLevel.Error).Should().BeEmpty();
            await _r2.Received(10).DeleteAsync(StorageBucket.Public, Arg.Any<string>(), Arg.Any<CancellationToken>());
        }
    }

    [Theory]
    [InlineData(0, 0, 5, null)]
    [InlineData(2, 4, 5, null)]          // production's shape: a small bucket never trips the share rule
    [InlineData(1, 0, 0, "no keys")]
    [InlineData(19, 0, 5, null)]         // below the minimum count
    [InlineData(11, 9, 5, "11 of 20")]
    public void RefusalReason_Boundaries(int unreferenced, int referenced, int keys, string? expected)
    {
        string? reason = OrphanedObjectSweepJob.RefusalReason(unreferenced, referenced, keys);

        if (expected is null) reason.Should().BeNull();
        else reason.Should().Contain(expected);
    }

    // This job logs counts, owners and areas, never a key, in either mode or on any failure path.
    [Fact]
    public async Task NoLogLine_EverContainsAKey()
    {
        await AnyReference();
        Bucket(Obj($"{_studio}/portfolio/a/secretname.jpg", 10), Obj($"{_studio}/designs/d/othername.png", 20));
        _r2.CopyAsync(StorageBucket.Public, $"{_studio}/designs/d/othername.png", Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ => throw new AmazonS3Exception($"could not copy {_studio}/designs/d/othername.png") { ErrorCode = "InternalError" });
        CopiesVerify();

        await Run();
        await Run(mode: "Quarantine");
        // Third run: every verify fails (wrong stat) and the other copy still throws, so the run fails the job.
        _r2.HeadAsync(StorageBucket.Public, Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(new R2ObjectStat(1, "x"));
        await FluentActions.Awaiting(() => Run(mode: "Quarantine")).Should().ThrowAsync<InvalidOperationException>();

        _logger.Entries.Should().NotBeEmpty().And.OnlyContain(e => !e.Message.Contains("secretname") && !e.Message.Contains("othername"));
    }
}
