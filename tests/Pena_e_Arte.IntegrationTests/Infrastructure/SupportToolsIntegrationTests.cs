using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Application.Feedback.Queries;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Application.SupportAssistant.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>SUPPORT-ASSISTANT 17.2 against real MySQL: the owner's list, the admin's inbox, a chat's figures and the figures page.</summary>
[Collection("Database")]
public class SupportToolsIntegrationTests(DatabaseFixture fixture)
{
    private readonly IR2Service _storage = FakeStorage.Create();

    // ── The owner's list ─────────────────────────────────────────────────────────

    [Fact]
    public async Task TheOwner_SeesWhatWasSentToTheirStudio_WithTheSendersName_AndNothingElse()
    {
        Guid studio = await StudioAsync();
        Guid client = Guid.NewGuid();
        Guid artist = Guid.NewGuid();
        await using (AppDbContext db = fixture.CreateDbContext(studio))
        {
            db.Clients.Add(new Client { StudioId = studio, UserId = client, FirstName = "Mira", LastName = "Test", Email = $"{client}@example.test" });
            db.Artists.Add(new Artist { StudioId = studio, UserId = artist, FirstName = "Ana", LastName = "Test", Email = $"{artist}@example.test" });
            await db.SaveChangesAsync();
        }
        FeedbackReport fromClient = await AddAsync(Request(studio, client, "client"), new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc));
        FeedbackReport fromArtist = await AddAsync(Request(studio, artist, "artist"), new DateTime(2026, 12, 21, 9, 0, 0, DateTimeKind.Utc));
        FeedbackReport fromSomeoneGone = await AddAsync(Request(studio, Guid.NewGuid(), "client"), new DateTime(2026, 12, 19, 9, 0, 0, DateTimeKind.Utc));
        await AddAsync(Request(studio, client, "client", SupportRoute.PlatformAdmin));
        await AddAsync(Request(await StudioAsync(), client, "client"));

        StudioSupportRequestPageResponse page = await OwnersListAsync(studio, new GetStudioSupportRequestsQuery());

        page.TotalCount.Should().Be(3);
        page.Items.Select(i => (i.Id, i.SubmitterName)).Should().Equal(
            (fromArtist.Id, "Ana Test"), (fromClient.Id, "Mira Test"), (fromSomeoneGone.Id, null));
        page.Items.Select(i => i.ClientId is not null).Should().Equal(false, true, false);
    }

    [Fact]
    public async Task TheOwnersFilters_UseTheStudiosOwnDays_AndThePagesAddUp()
    {
        // Lisbon in July is an hour ahead of UTC: 23:30 on the 9th in UTC is the 10th there.
        Guid studio = await StudioAsync("Europe/Lisbon");
        FeedbackReport lateOnThe9th = await AddAsync(Request(studio), new DateTime(2026, 7, 9, 23, 30, 0, DateTimeKind.Utc));
        FeedbackReport onThe10th = await AddAsync(Request(studio), new DateTime(2026, 7, 10, 12, 0, 0, DateTimeKind.Utc));
        FeedbackReport closed = Request(studio);
        closed.UpdateStatus(FeedbackStatus.Resolved, null);
        await AddAsync(closed, new DateTime(2026, 7, 8, 12, 0, 0, DateTimeKind.Utc));

        DateOnly the10th = new(2026, 7, 10);
        (await OwnersListAsync(studio, new GetStudioSupportRequestsQuery(From: the10th, To: the10th))).Items.Select(i => i.Id)
            .Should().Equal(onThe10th.Id, lateOnThe9th.Id);
        (await OwnersListAsync(studio, new GetStudioSupportRequestsQuery("Resolved"))).Items.Should().ContainSingle().Which.Id.Should().Be(closed.Id);

        StudioSupportRequestPageResponse second = await OwnersListAsync(studio, new GetStudioSupportRequestsQuery(Page: 2, PageSize: 2));
        (second.TotalCount, second.Items.Single().Id).Should().Be((3, closed.Id));
    }

    // ── The admin's inbox ────────────────────────────────────────────────────────

    [Fact]
    public async Task TheInbox_FiltersBySourceReaderAndAssignee_AndSaysWhetherTheChatIsStillThere()
    {
        Guid admin = Guid.NewGuid();
        Guid studio = Guid.NewGuid();
        (Guid chat, _) = await ChatAsync();
        FeedbackReport fromChat = Request(studio, reader: SupportRoute.PlatformAdmin, chat: chat);
        fromChat.AssignTo(admin);
        await AddAsync(fromChat);
        FeedbackReport chatGone = await AddAsync(Request(studio, reader: SupportRoute.PlatformAdmin, chat: Guid.NewGuid()));
        FeedbackReport toStudio = await AddAsync(Request(studio));
        FeedbackReport visitor = await AddAsync(FeedbackReport.CreateFromGuest("visitor@example.test", "How do I sign up?", null));
        HashSet<Guid> mine = [fromChat.Id, chatGone.Id, toStudio.Id, visitor.Id];
        async Task<List<FeedbackReportResponse>> Inbox(string? source = null, string? reader = null, string? assignee = null)
        {
            await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
            List<FeedbackReportResponse> all = await new GetFeedbackReportsHandler(db, _storage)
                .Handle(new GetFeedbackReportsQuery("SupportRequest", null, source, reader, assignee), default);
            return all.Where(r => mine.Contains(r.Id)).ToList();
        }

        (await Inbox(source: "Assistant")).Select(r => (r.Id, r.HasChat)).Should().BeEquivalentTo([(fromChat.Id, true), (chatGone.Id, false)]);
        (await Inbox(source: "Guest")).Should().ContainSingle().Which.GuestEmail.Should().Be("visitor@example.test");
        (await Inbox(reader: "StudioOwner")).Should().ContainSingle().Which.Id.Should().Be(toStudio.Id);
        (await Inbox(reader: "PlatformAdmin")).Should().HaveCount(3);
        (await Inbox(assignee: admin.ToString())).Should().ContainSingle().Which.AssignedToUserId.Should().Be(admin);
        (await Inbox(assignee: "none")).Should().HaveCount(3);
    }

    // ── A chat behind a request ──────────────────────────────────────────────────

    [Fact]
    public async Task ReadingAChat_ShowsToTheSenderTheOwnerAndTheExport_AndGoesWithTheRequest()
    {
        Guid studio = await StudioAsync();
        Guid login = Guid.NewGuid();
        await using (AppDbContext clients = fixture.CreateDbContext(studio))
        {
            clients.Clients.Add(new Client { StudioId = studio, UserId = login, FirstName = "Mira", LastName = "Test", Email = $"{login}@example.test" });
            await clients.SaveChangesAsync();
        }
        FeedbackReport request = await AddAsync(Request(studio, login, "client"));
        DateTime first = new(2026, 12, 22, 10, 0, 0, DateTimeKind.Utc);
        await using AppDbContext db = fixture.CreateDbContext(studio);
        db.SupportAdminAccessLogs.AddRange(
            SupportAdminAccessLog.Create(request.Id, Guid.NewGuid(), "The second look at it.", first.AddDays(1)),
            SupportAdminAccessLog.Create(request.Id, Guid.NewGuid(), "They say it was wrong.", first));
        await db.SaveChangesAsync();
        ICurrentUser me = Substitute.For<ICurrentUser>();
        me.UserId.Returns(login);
        DateTime[] both = [first, first.AddDays(1)];

        (await OwnersListAsync(studio, new GetStudioSupportRequestsQuery())).Items.Single().ChatReadAt.Should().Equal(both);
        (await new GetMyFeedbackReportsHandler(db, me, TenantOf(studio), _storage).Handle(new GetMyFeedbackReportsQuery(), default))
            .Single().ChatReadAt.Should().Equal(both);
        ClientDataExportResponse export = await new ExportMyDataHandler(db, me, _storage, Substitute.For<IIdentityService>(), TwoStepOff.Create()).Handle(new ExportMyDataQuery(), default);
        export.SupportRequests.Single().ChatReadAt.Should().Equal(both);

        await db.FeedbackReports.Where(r => r.Id == request.Id).ExecuteDeleteAsync();
        (await db.SupportAdminAccessLogs.AnyAsync(l => l.FeedbackReportId == request.Id)).Should().BeFalse();
    }

    [Fact]
    public async Task AChatsFigures_NameTheArticles_AndLeaveOutOnesThatChangedSince()
    {
        (Guid chat, DateTime at) = await ChatAsync();
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        SupportArticle article = new() { Slug = $"made-up-{Guid.NewGuid():N}", Type = "article", Status = SupportArticle.Archived, Title = "Move a booking" };
        SupportArticleSection section = new() { ArticleId = article.Id, Order = 1, Heading = "Steps", Title = article.Title, BodyText = "Open it and pick a new time." };
        article.Sections.Add(section);
        db.SupportArticles.Add(article);
        List<Guid> cited = [section.Id, Guid.NewGuid()];
        db.SupportMessages.Add(Message(chat, 1, SupportMessage.FromPerson, at));
        db.SupportMessages.Add(Message(chat, 2, SupportMessage.FromAssistant, at, SupportOutcomes.Answered, cited));
        await db.SaveChangesAsync();
        FeedbackReport request = await AddAsync(Request(Guid.NewGuid(), chat: chat));

        SupportChatFiguresResponse figures = await new GetSupportChatFiguresHandler(db, new TestClock(at)).Handle(new GetSupportChatFiguresQuery(request.Id), default);

        figures.Answers.Should().ContainSingle().Which.Articles.Should().Equal("Move a booking");
    }

    // ── The figures page ─────────────────────────────────────────────────────────

    // Its own month, so rows of other tests don't count.
    [Fact]
    public async Task TheFigures_AddUpThePeriod_AndListWhatHadNoAnswer()
    {
        DateTime now = new(2031, 3, 15, 10, 0, 0, DateTimeKind.Utc);
        DateOnly today = DateOnly.FromDateTime(now);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        SupportFigures figures = new(db);
        await figures.AddAsync(today, "client", new SupportFigureChange { Conversations = 3, Answered = 4, NoAnswer = 2, Helpful = 1, ModelCalls = 6, FailedCalls = 1, CostUsd = 1.5m }, default);
        await figures.AddAsync(today, "guest", new SupportFigureChange { Conversations = 1, NotHelpful = 1 }, default);
        await figures.AddAsync(today.AddDays(-6), "owner", new SupportFigureChange { Conversations = 2, CostUsd = 0.25m }, default);
        await figures.AddAsync(today.AddDays(-7), "owner", new SupportFigureChange { Conversations = 50 }, default);
        Guid chat = (await ChatAsync(now)).Chat;
        await AddAsync(Request(Guid.NewGuid(), chat: chat), now);
        await AddAsync(Request(Guid.NewGuid(), chat: chat), now);
        await AddAsync(Request(Guid.NewGuid()), now);
        await AddAsync(Request(Guid.NewGuid()), now.AddDays(-20));
        (string Text, string Outcome, int DaysAgo, string? Prompt, int Out)[] asked =
        [
            ("How do I export my tattoos?", SupportOutcomes.NoAnswer, 1, null, 0),
            ("how do i export my tattoos", SupportOutcomes.NoAnswer, 0, "v1", 12),
            ("Where is mira@example.test?", SupportOutcomes.NoAnswer, 2, "v1", 12),
            ("The call failed for this one", SupportOutcomes.NoAnswer, 1, "v1", 0),
            ("Something serious", SupportOutcomes.Escalated, 1, null, 0),
            ("This one was answered", SupportOutcomes.Answered, 1, "v1", 80),
            ("Asked long ago", SupportOutcomes.NoAnswer, 8, null, 0),
        ];
        int number = 1;
        foreach ((string text, string outcome, int daysAgo, string? prompt, int output) in asked)
        {
            db.SupportMessages.Add(Message(chat, number++, SupportMessage.FromPerson, now.AddDays(-daysAgo), text: text));
            db.SupportMessages.Add(Message(chat, number++, SupportMessage.FromAssistant, now.AddDays(-daysAgo), outcome, prompt: prompt, output: output));
        }
        await db.SaveChangesAsync();

        SupportFiguresResponse page = await FiguresPageAsync(db, now, 7);

        (page.Chats, page.ChatsWithRequest, page.Answered, page.NoAnswer, page.Requests).Should().Be((6, 1, 4, 2, 3));
        (page.Helpful, page.NotHelpful, page.ModelCalls, page.FailedCalls).Should().Be((1, 1, 6, 1));
        (page.CostThisMonthUsd, page.CostAlertUsd, page.CostCeilingUsd, page.State).Should().Be((1.75m, 15m, 30m, "Off"));
        page.ChatsByDay.Should().HaveCount(7);
        (page.ChatsByDay[0], page.ChatsByDay[^1]).Should().Be((new SupportFiguresDay(today.AddDays(-6), 2), new SupportFiguresDay(today, 4)));
        page.Unanswered.Should().Equal(
            new SupportUnansweredQuestion("how do i export my tattoos", 2), new SupportUnansweredQuestion("Where is [email]?", 1));

        (await FiguresPageAsync(db, now, 30)).Should().BeEquivalentTo(new { Chats = 56, Requests = 4 }, o => o.ExcludingMissingMembers());
    }

    private static Task<SupportFiguresResponse> FiguresPageAsync(AppDbContext db, DateTime now, int days)
    {
        SupportSettings settings = new(Microsoft.Extensions.Options.Options.Create(new VirtualSupportOptions()));
        SupportFigures figures = new(db);
        TestClock clock = new(now);
        return new GetSupportFiguresHandler(db, figures, settings, new SupportAvailability(settings, figures, clock), clock)
            .Handle(new GetSupportFiguresQuery(days), default);
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private Task<StudioSupportRequestPageResponse> OwnersListAsync(Guid studio, GetStudioSupportRequestsQuery query)
    {
        AppDbContext db = fixture.CreateDbContext(studio);
        return new GetStudioSupportRequestsHandler(db, TenantOf(studio), _storage).Handle(query, default);
    }

    private static ICurrentTenant TenantOf(Guid studio)
    {
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(studio);
        tenant.IsSet.Returns(true);
        return tenant;
    }

    private async Task<Guid> StudioAsync(string timezone = "Europe/Tirane")
    {
        Guid id = Guid.NewGuid();
        await using AppDbContext db = fixture.CreateDbContext(id);
        db.Studios.Add(new Studio { Id = id, Name = "Ink Soul", Slug = id.ToString("N")[..8], CountryCode = "PT", Currency = "EUR", OwnerEmail = "owner@example.test", Timezone = timezone });
        await db.SaveChangesAsync();
        return id;
    }

    private static FeedbackReport Request(
        Guid studio, Guid? sender = null, string role = "client", SupportRoute reader = SupportRoute.StudioOwner, Guid? chat = null) =>
        FeedbackReport.CreateFromAssistant(
            sender ?? Guid.NewGuid(), role, studio, "Ink Soul", "Please help me with this.", SupportCategory.Studio, reader, false, chat);

    private async Task<FeedbackReport> AddAsync(FeedbackReport report, DateTime? writtenAt = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        db.FeedbackReports.Add(report);
        if (writtenAt is DateTime at) db.Entry(report).Property(r => r.CreatedAt).CurrentValue = at;
        await db.SaveChangesAsync();
        return report;
    }

    private async Task<(Guid Chat, DateTime At)> ChatAsync(DateTime? at = null)
    {
        DateTime startedAt = at ?? new DateTime(2026, 12, 24, 12, 0, 0, DateTimeKind.Utc);
        SupportConversation chat = SupportConversation.ForUser(Guid.NewGuid(), null, ["client"], startedAt);
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        db.SupportConversations.Add(chat);
        await db.SaveChangesAsync();
        return (chat.Id, startedAt);
    }

    private static SupportMessage Message(
        Guid chat, int number, string sender, DateTime at, string? outcome = null, List<Guid>? cited = null, string text = "words", string? prompt = null, int output = 0) =>
        new()
        {
            ConversationId = chat,
            Number = number,
            Sender = sender,
            Text = text,
            Outcome = outcome,
            CitedSectionIds = cited ?? [],
            PromptVersion = prompt,
            OutputTokens = output,
            CreatedAt = at,
            ExpiresAt = at.AddDays(7),
        };
}
