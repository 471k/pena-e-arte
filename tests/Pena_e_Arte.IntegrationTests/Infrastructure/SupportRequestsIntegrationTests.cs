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

    [Fact]
    public async Task ThirtyDaysAfterTheErasure_ThePersonsRequestsAreGone_FilesIncluded_AndNothingElse()
    {
        Guid login = Guid.NewGuid();
        Guid studio = Guid.NewGuid();
        Client client = await AddClientAsync(studio, login);
        FeedbackReport open = await AddAsync(Request(login, "client", studio, "feedback/open.png"));
        FeedbackReport withoutStudio = await AddAsync(Request(login, "client"));
        // The same person also works somewhere: that request belongs to the work.
        FeedbackReport asArtist = await AddAsync(Request(login, "artist", studio));
        FeedbackReport someoneElses = await AddAsync(Request(Guid.NewGuid(), "client", studio, "feedback/theirs.png"));
        await EraseAsync(client);

        await RunJobAsync(DateTimeOffset.UtcNow.AddDays(29));
        (await ExistsAsync(open)).Should().BeTrue("the person can still change their mind");

        ListLogger<RetentionPurgeJob> log = new();
        await RunJobAsync(DateTimeOffset.UtcNow.AddDays(31), log);

        (await ExistsAsync(open)).Should().BeFalse();
        (await MessagesOfAsync(open)).Should().Be(0);
        (await ExistsAsync(withoutStudio)).Should().BeFalse();
        (await ExistsAsync(asArtist)).Should().BeTrue();
        (await ExistsAsync(someoneElses)).Should().BeTrue();
        await _storage.Received(1).DeleteAsync(Arg.Any<StorageBucket>(), "feedback/open.png", Arg.Any<CancellationToken>());
        await _storage.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), "feedback/theirs.png", Arg.Any<CancellationToken>());
        (await UserIdOfAsync(client)).Should().BeNull();
        log.Messages(LogLevel.Information).Should().ContainSingle(m => m.StartsWith("RetentionPurgeJob finished"))
            .Which.Should().Contain("2 of erased clients").And.NotContain(Marker);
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

        ClientDataExportResponse export = await new ExportMyDataHandler(db, me, _storage, NoOpIdentity).Handle(new ExportMyDataQuery(), default);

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

    private async Task<Client> AddClientAsync(Guid studio, Guid login)
    {
        await using AppDbContext db = fixture.CreateDbContext(studio);
        Client client = new() { StudioId = studio, UserId = login, FirstName = "Test", LastName = "Client", Email = $"{Guid.NewGuid()}@test.com" };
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

    private async Task RunJobAsync(DateTimeOffset? at = null, ILogger<RetentionPurgeJob>? log = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.NewGuid());
        RetentionOptions options = new()
        { ConsentForms = 100_000, BodyMaps = 100_000, IntakeForms = 100_000, GracePeriodBeforeHardPurge = 30, ClosedSupportRequests = KeptDays };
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
