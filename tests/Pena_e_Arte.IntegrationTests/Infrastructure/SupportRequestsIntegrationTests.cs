using System.Text.Json;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Application.Feedback.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>SUPPORT-ASSISTANT 17.1 against real MySQL: how long a support request is kept, what goes with it, and what the
/// person gets in their export.</summary>
[Collection("Database")]
public class SupportRequestsIntegrationTests(DatabaseFixture fixture)
{
    private const string Marker = "marker-text-that-must-not-be-logged";
    private const int KeptDays = 730;
    private static readonly IIdentityService NoOpIdentity = Substitute.For<IIdentityService>();
    private static readonly DateTimeOffset Now = new(2026, 12, 24, 12, 0, 0, TimeSpan.Zero);
    private readonly IR2Service _storage = FakeStorage.Create();

    [Theory]
    [InlineData(0, true)]   // exactly 24 months: still inside
    [InlineData(1, false)]  // a second more: gone
    public async Task AClosedRequest_IsKeptForTheWholePeriod_AndNoLonger(int secondsOver, bool kept)
    {
        FeedbackReport closed = await AddAsync(Request(Guid.NewGuid(), "client"), closedAt: Now.UtcDateTime.AddDays(-KeptDays).AddSeconds(-secondsOver));

        await RunJobAsync();

        (await ExistsAsync(closed)).Should().Be(kept);
        (await MessagesOfAsync(closed)).Should().Be(kept ? 1 : 0, "the messages go with their request");
    }

    [Fact]
    public async Task WhatIsNotAClosedRequest_Stays_HoweverOldItIs()
    {
        DateTime longAgo = Now.UtcDateTime.AddDays(-KeptDays * 2);
        FeedbackReport open = await AddAsync(Request(Guid.NewGuid(), "client"), writtenAt: longAgo);
        FeedbackReport bug = await AddAsync(
            FeedbackReport.Create(Guid.NewGuid(), Guid.NewGuid(), "owner", "Ink Soul", FeedbackType.BugReport, "Bug", "Something is broken."),
            closedAt: longAgo);

        await RunJobAsync();

        (await ExistsAsync(open)).Should().BeTrue();
        (await ExistsAsync(bug)).Should().BeTrue();
    }

    [Fact]
    public async Task AVisitorsClosedRequest_GoesAfterTheSamePeriod()
    {
        FeedbackReport visitor = await AddAsync(
            FeedbackReport.CreateFromGuest("visitor@example.test", "How do I sign up my studio?", null), closedAt: Now.UtcDateTime.AddDays(-KeptDays - 1));
        await RunJobAsync();
        (await ExistsAsync(visitor)).Should().BeFalse();
    }

    // SUPPORT-REQUEST-RETENTION: 7 days for what went to a studio, 25 for what went to TattooOS.
    [Theory]
    [InlineData(SupportRoute.StudioOwner, 6, 0, true)]
    [InlineData(SupportRoute.StudioOwner, 7, 0, true)]
    [InlineData(SupportRoute.StudioOwner, 7, 1, false)]
    [InlineData(SupportRoute.StudioOwner, 8, 0, false)]
    [InlineData(SupportRoute.PlatformAdmin, 24, 0, true)]
    [InlineData(SupportRoute.PlatformAdmin, 25, 0, true)]
    [InlineData(SupportRoute.PlatformAdmin, 25, 1, false)]
    [InlineData(SupportRoute.PlatformAdmin, 26, 0, false)]
    public async Task AnErasedClientsRequest_GoesByWhoGotIt(SupportRoute reader, int days, int seconds, bool kept)
    {
        Guid login = Guid.NewGuid();
        Guid studio = Guid.NewGuid();
        await AddClientAsync(studio, login, erasedAt: Now.UtcDateTime.AddDays(-days).AddSeconds(-seconds));
        FeedbackReport request = await AddAsync(Request(login, "client", studio, reader: reader));

        await RunJobAsync();

        (await ExistsAsync(request)).Should().Be(kept);
        (await MessagesOfAsync(request)).Should().Be(kept ? 1 : 0);
    }

    [Fact]
    public async Task OneClientsTwoRequests_EachHasItsOwnPeriod_AndThePersonStaysUntilDay30()
    {
        Guid login = Guid.NewGuid();
        Guid studio = Guid.NewGuid();
        Client client = await AddClientAsync(studio, login, erasedAt: Now.UtcDateTime);
        FeedbackReport toStudio = await AddAsync(Request(login, "client", studio, reader: SupportRoute.StudioOwner));
        FeedbackReport toUs = await AddAsync(Request(login, "client", studio));

        await RunJobAsync(Now.AddDays(8));
        (await ExistsAsync(toStudio)).Should().BeFalse();
        (await ExistsAsync(toUs)).Should().BeTrue();

        await RunJobAsync(Now.AddDays(26));
        (await ExistsAsync(toUs)).Should().BeFalse();
        (await UserIdOfAsync(client)).Should().Be(login, "everything else waits for the grace period, which an owner can still stop");
    }

    [Fact]
    public async Task ASettingLongerThanTheGracePeriod_DoesNotLeaveARequestBehind()
    {
        Guid login = Guid.NewGuid();
        Guid studio = Guid.NewGuid();
        Client client = await AddClientAsync(studio, login, erasedAt: Now.UtcDateTime.AddDays(-6));
        FeedbackReport request = await AddAsync(Request(login, "client", studio));

        await RunJobAsync(graceDays: 5);

        (await UserIdOfAsync(client)).Should().BeNull();
        (await ExistsAsync(request)).Should().BeFalse("after the anonymization nothing leads to it any more");
    }

    [Fact]
    public async Task AfterTheErasure_ThePersonsRequestsGo_FilesIncluded_AndNothingElse()
    {
        await EmptyAsync();
        Guid login = Guid.NewGuid();
        Guid studio = Guid.NewGuid();
        Client client = await AddClientAsync(studio, login);
        FeedbackReport open = await AddAsync(Request(login, "client", studio, "feedback/open.png"));
        FeedbackReport withoutStudio = await AddAsync(Request(login, "client"));
        // The same person also works somewhere: that request belongs to the work.
        FeedbackReport asArtist = await AddAsync(Request(login, "artist", studio));
        FeedbackReport someoneElses = await AddAsync(Request(Guid.NewGuid(), "client", studio, "feedback/theirs.png"));
        FeedbackReport toStudio = await AddAsync(Request(login, "client", studio, reader: SupportRoute.StudioOwner));
        await EraseAsync(client);

        ListLogger<RetentionPurgeJob> log = new();
        await RunJobAsync(DateTimeOffset.UtcNow.AddDays(31), log);

        (await ExistsAsync(open)).Should().BeFalse();
        (await MessagesOfAsync(open)).Should().Be(0);
        (await ExistsAsync(withoutStudio)).Should().BeFalse();
        (await ExistsAsync(toStudio)).Should().BeFalse();
        (await ExistsAsync(asArtist)).Should().BeTrue();
        (await ExistsAsync(someoneElses)).Should().BeTrue();
        await _storage.Received(1).DeleteAsync(Arg.Any<StorageBucket>(), "feedback/open.png", Arg.Any<CancellationToken>());
        await _storage.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), "feedback/theirs.png", Arg.Any<CancellationToken>());
        (await UserIdOfAsync(client)).Should().BeNull();
        log.Messages(LogLevel.Information).Should().ContainSingle(m => m.StartsWith("RetentionPurgeJob finished"))
            .Which.Should().Contain("1 to a studio and 2 to TattooOS of erased clients (0 deferred)").And.NotContain(Marker);
    }

    [Fact]
    public async Task AFileThatCantBeDeleted_KeepsTheRequestAndTheLink_UntilTheNextRun()
    {
        Guid login = Guid.NewGuid();
        Guid studio = Guid.NewGuid();
        Client client = await AddClientAsync(studio, login);
        FeedbackReport request = await AddAsync(Request(login, "client", studio, "feedback/stuck.png"));
        await EraseAsync(client);
        _storage.DeleteAsync(Arg.Any<StorageBucket>(), "feedback/stuck.png", Arg.Any<CancellationToken>()).ThrowsAsync(new HttpRequestException("The storage is down."));

        await RunJobAsync(DateTimeOffset.UtcNow.AddDays(31));

        (await ExistsAsync(request)).Should().BeTrue();
        (await UserIdOfAsync(client)).Should().Be(login, "without it nothing would lead to the request any more");

        _storage.DeleteAsync(Arg.Any<StorageBucket>(), "feedback/stuck.png", Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        await RunJobAsync(DateTimeOffset.UtcNow.AddDays(32));

        (await ExistsAsync(request)).Should().BeFalse();
        (await UserIdOfAsync(client)).Should().BeNull();
    }

    // SUPPORT-REQUEST-RETENTION: the pictures go 12 months after the closing, the request itself stays another 12.
    [Theory]
    [InlineData(364, 0, true)]
    [InlineData(365, 0, true)]
    [InlineData(365, 1, false)]
    [InlineData(366, 0, false)]
    public async Task ThePicturesOfAClosedRequest_AreKeptAYear_AndTheTextStays(int days, int seconds, bool kept)
    {
        FeedbackReport request = Request(Guid.NewGuid(), "client", Guid.NewGuid(), "feedback/one.png");
        request.AttachmentUrls.Add(FakeStorage.PrivateRef("feedback/two.png"));
        await AddAsync(request, closedAt: Now.UtcDateTime.AddDays(-days).AddSeconds(-seconds));

        await RunJobAsync();

        FeedbackReport after = await ReadAsync(request);
        after.Body.Should().Contain(Marker);
        after.AttachmentUrls.Should().HaveCount(kept ? 2 : 0);
        after.RemovedPictureCount.Should().Be(kept ? 0 : 2);
        (await MessagesOfAsync(request)).Should().Be(1);
        foreach (string key in new[] { "feedback/one.png", "feedback/two.png" })
            await _storage.Received(kept ? 0 : 1).DeleteAsync(Arg.Any<StorageBucket>(), key, Arg.Any<CancellationToken>());

        await RunJobAsync(Now.AddDays(2));
        (await ReadAsync(request)).RemovedPictureCount.Should().Be(2, "a second night doesn't count them again");
    }

    [Fact]
    public async Task ThePicturesOfAnOpenRequest_AndOfABugReport_Stay()
    {
        DateTime longAgo = Now.UtcDateTime.AddDays(-600);
        FeedbackReport open = await AddAsync(Request(Guid.NewGuid(), "client", file: "feedback/open-one.png"), writtenAt: longAgo);
        FeedbackReport bug = await AddAsync(
            FeedbackReport.Create(Guid.NewGuid(), Guid.NewGuid(), "owner", "Ink Soul", FeedbackType.BugReport, "Bug", "Something is broken.",
                [FakeStorage.PrivateRef("feedback/bug.png")]),
            closedAt: longAgo);

        await RunJobAsync();

        (await ReadAsync(open)).AttachmentUrls.Should().ContainSingle();
        (await ReadAsync(bug)).AttachmentUrls.Should().ContainSingle();
    }

    [Fact]
    public async Task APictureThatCantBeDeleted_IsTriedAgain_AndTheLogSaysHowMany()
    {
        await EmptyAsync();
        DateTime overAYear = Now.UtcDateTime.AddDays(-366);
        FeedbackReport stuck = Request(Guid.NewGuid(), "client", file: "feedback/fine.png");
        stuck.AttachmentUrls.Add(FakeStorage.PrivateRef("feedback/stuck-picture.png"));
        await AddAsync(stuck, closedAt: overAYear);
        FeedbackReport other = await AddAsync(Request(Guid.NewGuid(), "client", file: "feedback/other.png"), closedAt: overAYear);
        _storage.DeleteAsync(Arg.Any<StorageBucket>(), "feedback/stuck-picture.png", Arg.Any<CancellationToken>())
            .ThrowsAsync(new HttpRequestException("The storage is down."));

        ListLogger<RetentionPurgeJob> log = new();
        await RunJobAsync(log: log);

        (await ReadAsync(stuck)).AttachmentUrls.Should().HaveCount(2, "the next run needs their names");
        (await ReadAsync(stuck)).RemovedPictureCount.Should().Be(0);
        (await ReadAsync(other)).RemovedPictureCount.Should().Be(1);
        log.Messages(LogLevel.Information).Should().ContainSingle(m => m.StartsWith("RetentionPurgeJob finished"))
            .Which.Should().Contain("pictures in support requests: deleted 1 of requests closed longer than 365 days (2 deferred)").And.NotContain("feedback/");

        _storage.DeleteAsync(Arg.Any<StorageBucket>(), "feedback/stuck-picture.png", Arg.Any<CancellationToken>()).Returns(Task.CompletedTask);
        await RunJobAsync(Now.AddDays(1));
        (await ReadAsync(stuck)).RemovedPictureCount.Should().Be(2);
    }

    [Fact]
    public async Task APictureAnotherRequestStillNames_StaysInTheStorage()
    {
        FeedbackReport old = await AddAsync(
            Request(Guid.NewGuid(), "client", file: "feedback/shared.png"), closedAt: Now.UtcDateTime.AddDays(-366));
        FeedbackReport open = await AddAsync(Request(Guid.NewGuid(), "client", file: "feedback/shared.png"));

        await RunJobAsync();

        (await ReadAsync(old)).RemovedPictureCount.Should().Be(1);
        (await ReadAsync(open)).AttachmentUrls.Should().ContainSingle();
        await _storage.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), "feedback/shared.png", Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "1 picture is no longer kept.")]
    [InlineData(2, "2 pictures are no longer kept.")]
    public async Task TheExport_SaysHowManyPicturesAreGone(int pictures, string? sentence)
    {
        Guid login = Guid.NewGuid();
        Guid studio = Guid.NewGuid();
        await AddClientAsync(studio, login);
        FeedbackReport request = Request(login, "client", studio);
        for (int i = 0; i < pictures; i++) request.AttachmentUrls.Add(FakeStorage.PrivateRef($"feedback/{login:N}-{i}.png"));
        await AddAsync(request, closedAt: Now.UtcDateTime.AddDays(-366));
        await RunJobAsync();
        ICurrentUser me = Substitute.For<ICurrentUser>();
        me.UserId.Returns(login);
        await using AppDbContext db = fixture.CreateDbContext(studio);

        ClientDataExportResponse export = await new ExportMyDataHandler(db, me, _storage, NoOpIdentity, TwoStepOff.Create()).Handle(new ExportMyDataQuery(), default);

        ClientDataExportSupportRequest exported = export.SupportRequests.Should().ContainSingle().Subject;
        exported.RemovedPictures.Should().Be(sentence);
        exported.PictureUrls.Should().BeEmpty();
        // The three pages read the same number, through SQL.
        ICurrentTenant nowhere = Substitute.For<ICurrentTenant>();
        (await new GetMyFeedbackReportsHandler(db, me, nowhere, _storage).Handle(new GetMyFeedbackReportsQuery("SupportRequest"), default))
            .Should().ContainSingle().Which.RemovedPictureCount.Should().Be(pictures);
    }

    [Fact]
    public async Task TheExport_HasThePersonsRequestsAnswersAndPictures_AndNeverTheAdminsNote()
    {
        Guid login = Guid.NewGuid();
        Guid studio = Guid.NewGuid();
        await AddClientAsync(studio, login);
        FeedbackReport toStudio = Request(login, "client", studio, "feedback/mine.png", SupportRoute.StudioOwner);
        toStudio.UpdateStatus(FeedbackStatus.Reviewing, "internal: a note nobody else reads");
        await AddAsync(toStudio);
        FeedbackReport toTeam = await AddAsync(Request(login, "client"));
        await AddAsync(Request(login, "artist", studio));
        await AddAsync(Request(Guid.NewGuid(), "client", studio));
        await using AppDbContext db = fixture.CreateDbContext(studio);
        db.FeedbackMessages.Add(FeedbackMessage.Create(toStudio.Id, login, "client", "Thanks!"));
        await db.SaveChangesAsync();
        ICurrentUser me = Substitute.For<ICurrentUser>();
        me.UserId.Returns(login);

        ClientDataExportResponse export = await new ExportMyDataHandler(db, me, _storage, NoOpIdentity, TwoStepOff.Create()).Handle(new ExportMyDataQuery(), default);

        export.SupportRequests.Select(r => r.Reference).Should().BeEquivalentTo(SupportReference.For(toStudio.Id), SupportReference.For(toTeam.Id));
        ClientDataExportSupportRequest mine = export.SupportRequests.Single(r => r.Reference == SupportReference.For(toStudio.Id));
        (mine.SentTo, mine.Status, mine.Text).Should().Be(("Ink Soul", "Reviewing", $"Please help. {Marker}"));
        mine.PictureUrls.Should().ContainSingle();
        mine.Replies.Select(r => r.From).Should().BeEquivalentTo("studio", "you");
        export.SupportRequests.Single(r => r != mine).SentTo.Should().Be("TattooOS team");
        JsonSerializer.Serialize(export).Should().NotContain("internal:");
    }

    // EF turns these two into SQL, which the in-memory tests can't show.
    [Fact]
    public async Task NewAnswers_AreCountedByTheDatabase()
    {
        Guid me = Guid.NewGuid();
        FeedbackReport answered = await AddAsync(Request(me, "client"));
        FeedbackReport read = Request(me, "client");
        read.MarkReadByRequester(DateTime.UtcNow.AddMinutes(5));
        await AddAsync(read);
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(me);
        ICurrentTenant nowhere = Substitute.For<ICurrentTenant>();
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        (await new GetNewSupportAnswersHandler(db, user, nowhere).Handle(new GetNewSupportAnswersQuery(), default)).Count.Should().Be(1);
        List<MyFeedbackReportResponse> mine =
            await new GetMyFeedbackReportsHandler(db, user, nowhere, _storage).Handle(new GetMyFeedbackReportsQuery("SupportRequest"), default);
        mine.Where(r => r.HasNewAnswer).Should().ContainSingle().Which.Id.Should().Be(answered.Id);
    }

    [Fact]
    public async Task ARowFromBefore_ReadsAsAFormForTheTeam()
    {
        FeedbackReport old = await AddAsync(
            FeedbackReport.Create(Guid.NewGuid(), Guid.NewGuid(), "owner", "Ink Soul", FeedbackType.SupportRequest, "Old", "Written before."));
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        // As the migration fills it for a row that is there already.
        await db.Database.ExecuteSqlAsync(
            $"UPDATE FeedbackReports SET Category = DEFAULT, RoutedTo = DEFAULT, Source = DEFAULT, AboutStudioOwner = DEFAULT WHERE Id = {old.Id}");
        FeedbackReport after = await db.FeedbackReports.AsNoTracking().SingleAsync(r => r.Id == old.Id);
        (after.Category, after.RoutedTo, after.Source, after.AboutStudioOwner).Should().Be(
            (SupportCategory.Other, SupportRoute.PlatformAdmin, SupportSource.Form, false));
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private static FeedbackReport Request(
        Guid sender, string role, Guid? studioId = null, string? file = null, SupportRoute reader = SupportRoute.PlatformAdmin)
    {
        FeedbackReport report = FeedbackReport.CreateFromAssistant(
            sender, role, studioId, studioId is null ? null : "Ink Soul", $"Please help. {Marker}", SupportCategory.Other, reader, false, null);
        if (file is not null) report.AttachmentUrls.Add(FakeStorage.PrivateRef(file));
        return report;
    }

    private async Task<FeedbackReport> AddAsync(FeedbackReport report, DateTime? closedAt = null, DateTime? writtenAt = null)
    {
        if (closedAt is not null) report.UpdateStatus(FeedbackStatus.Resolved, null);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        db.FeedbackReports.Add(report);
        db.FeedbackMessages.Add(FeedbackMessage.Create(
            report.Id, Guid.NewGuid(), report.RoutedTo == SupportRoute.StudioOwner ? "owner" : "admin", "An answer"));
        if (closedAt is not null) db.Entry(report).Property(r => r.ResolvedAt).CurrentValue = closedAt;
        if (writtenAt is DateTime at) db.Entry(report).Property(r => r.CreatedAt).CurrentValue = at;
        await db.SaveChangesAsync();
        return report;
    }

    private async Task<Client> AddClientAsync(Guid studio, Guid login, DateTime? erasedAt = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(studio);
        Client client = new()
        {
            StudioId = studio,
            UserId = login,
            FirstName = "Test",
            LastName = "Client",
            Email = $"{Guid.NewGuid()}@test.com",
            ErasureRequestedAt = erasedAt,
        };
        db.Clients.Add(client);
        await db.SaveChangesAsync();
        return client;
    }

    private async Task EraseAsync(Client client)
    {
        await using AppDbContext db = fixture.CreateDbContext(client.StudioId);
        await new RequestDataErasureHandler(db, NoOpIdentity, _storage, NullLogger<RequestDataErasureHandler>.Instance)
            .Handle(new RequestDataErasureCommand(client.Id), default);
    }

    /// <summary>The job works on the whole table, so a test that reads its counts starts without the rows of the others.</summary>
    private async Task EmptyAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await db.FeedbackReports.ExecuteDeleteAsync();
    }

    private async Task<FeedbackReport> ReadAsync(FeedbackReport report)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.FeedbackReports.AsNoTracking().SingleAsync(r => r.Id == report.Id);
    }

    private async Task RunJobAsync(DateTimeOffset? at = null, ILogger<RetentionPurgeJob>? log = null, int graceDays = 30)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.NewGuid());
        RetentionOptions options = new()
        { ConsentForms = 100_000, BodyMaps = 100_000, IntakeForms = 100_000, GracePeriodBeforeHardPurge = graceDays, ClosedSupportRequests = KeptDays };
        await new RetentionPurgeJob(db, _storage, NoOpIdentity, Options.Create(options), log ?? NullLogger<RetentionPurgeJob>.Instance,
            new TestClock(at ?? Now)).RunAsync();
    }

    private async Task<bool> ExistsAsync(FeedbackReport report)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.FeedbackReports.AnyAsync(r => r.Id == report.Id);
    }

    private async Task<int> MessagesOfAsync(FeedbackReport report)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.FeedbackMessages.CountAsync(m => m.FeedbackReportId == report.Id);
    }

    private async Task<Guid?> UserIdOfAsync(Client client)
    {
        await using AppDbContext db = fixture.CreateDbContext(client.StudioId);
        return await db.Clients.IgnoreQueryFilters().Where(c => c.Id == client.Id).Select(c => c.UserId).SingleAsync();
    }
}
