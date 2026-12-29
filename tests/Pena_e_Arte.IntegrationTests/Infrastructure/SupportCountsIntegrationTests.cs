using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Application.SupportAssistant.Commands;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.SupportAssistant;
using Pena_e_Arte.Tests.Shared;
using StackExchange.Redis;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>SUPPORT-ASSISTANT 15.5: what an answer costs is limited even when a hundred questions come at once, and chats go
/// after seven days. On MySQL and Redis, because the promise is theirs.
/// <para>Only the visitors' counts are in Redis. The nightly clock sweep skips those tests (Clock=RealOnly, see
/// clock-sweep.yml): with a faked clock in the test host the Redis client gives up on commands that were
/// answered.</para></summary>
[Collection("Database")]
public class SupportCountsIntegrationTests(DatabaseFixture fixture, RedisFixture redis) : IClassFixture<RedisFixture>, IAsyncLifetime
{
    private static readonly EmbeddedSupportKb Kb = new();
    private readonly TestClock _clock = new(new DateTimeOffset(2026, 12, 24, 10, 0, 0, TimeSpan.Zero));
    private readonly ListLogger<SupportQuota> _log = new();

    public async Task InitializeAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await db.SupportQuotaUsages.ExecuteDeleteAsync();
        await db.SupportDailyStats.ExecuteDeleteAsync();
    }

    /// <summary>For the tests of visitors' counts only: the others never read Redis and must not depend on it.</summary>
    private async Task EmptyRedisAsync()
    {
        // One key at a time: the connection isn't in admin mode, so it may not empty the database.
        await foreach (RedisKey key in redis.Connection.GetServers()[0].KeysAsync())
            await redis.Connection.GetDatabase().KeyDeleteAsync(key);
    }

    public Task DisposeAsync() => Task.CompletedTask;

    private static SupportCaller Owner(Guid studio) => new(Guid.NewGuid(), null, null, studio, ["owner"]);

    private static SupportCaller Customer(Guid user) => new(user, null, null, Guid.NewGuid(), ["client"]);

    private static SupportCaller Visitor(string session, string ip) => new(null, SupportCaller.HashOf(session), ip, null, ["guest"]);

    private static SupportSettings Settings(int studio = 300, int client = 30, int clients = 20_000, int session = 10, int ip = 30, int guests = 500) =>
        new(Options.Create(new VirtualSupportOptions
        {
            Enabled = true,
            GuestEnabled = true,
            ApiKey = "test-key",
            StudioMonthlyLimit = studio,
            ClientMonthlyLimit = client,
            AllClientsMonthlyLimit = clients,
            GuestSessionDailyLimit = session,
            GuestIpDailyLimit = ip,
            AllGuestsDailyLimit = guests,
        }));

    private async Task<SupportQuotaPlace> TakeAsync(SupportCaller caller, SupportSettings settings, IConnectionMultiplexer? store = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await new SupportQuota(db, store ?? redis.Connection, settings, _clock, _log).TakeAsync(caller);
    }

    private async Task GiveBackAsync(SupportQuotaPlace place)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await new SupportQuota(db, redis.Connection, Settings(), _clock, _log).GiveBackAsync(place);
    }

    private async Task<Dictionary<string, int>> CountsAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.SupportQuotaUsages.ToDictionaryAsync(q => $"{q.PoolKey}/{q.Period}", q => q.Count);
    }

    [Fact]
    public async Task AHundredQuestionsAtOnce_WithOnePlaceLeft_MakeOneCall()
    {
        Guid studio = Guid.NewGuid();
        Guid person = Guid.NewGuid();
        SupportSettings settings = Settings(studio: 3);
        await TakeAsync(Owner(studio), settings);
        await TakeAsync(Owner(studio), settings);
        List<Guid> chats = await ChatsAsync(person, studio, 100);
        ISupportModelClient model = Substitute.For<ISupportModelClient>();
        model.AskAsync(default!, default!).ReturnsForAnyArgs(async _ =>
        {
            await Task.Delay(50);
            return new SupportModelReply(true, null, new SupportTokens(1, 1, 0, 0));
        });

        SupportMessageResponse[] answers = await Task.WhenAll(chats.Select(chat => SendAsync(chat, person, studio, settings, model)));

        await model.ReceivedWithAnyArgs(1).AskAsync(default!, default!);
        answers.Count(a => a.Reply == SupportQuotaPlace.FullForStudio).Should().Be(99);
        (await CountsAsync()).Should().Equal(new Dictionary<string, int> { [$"studio:{studio:N}/2026-12"] = 3 });
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        SupportDailyStat day = await db.SupportDailyStats.SingleAsync();
        (day.QuotaBlocked, day.ModelCalls, day.InputTokens).Should().Be((99, 1, 1));
    }

    [Fact]
    public async Task AFailedCall_GivesItsPlaceBack_ForThePersonAndForEveryone()
    {
        Guid person = Guid.NewGuid();
        SupportSettings settings = Settings(client: 1);
        SupportQuotaPlace place = await TakeAsync(Customer(person), settings);
        place.Full.Should().BeNull();
        (await TakeAsync(Customer(person), settings)).Full.Should().Be(SupportQuotaPlace.FullForPerson);

        await GiveBackAsync(place);

        (await CountsAsync()).Values.Should().OnlyContain(count => count == 0);
        (await TakeAsync(Customer(person), settings)).Full.Should().BeNull();
    }

    [Fact]
    public async Task AClient_NeedsBothPlaces_OrTakesNeither()
    {
        SupportSettings settings = Settings(clients: 1);
        Guid first = Guid.NewGuid(), second = Guid.NewGuid();
        (await TakeAsync(Customer(first), settings)).Full.Should().BeNull();

        (await TakeAsync(Customer(second), settings)).Full.Should().Be(SupportQuotaPlace.FullForEveryone);

        Dictionary<string, int> counts = await CountsAsync();
        counts[$"user:{second:N}/2026-12"].Should().Be(0, "nothing was taken from their own places");
        counts["clients/2026-12"].Should().Be(1);
    }

    [Fact]
    public async Task ManyClientsAtOnce_NeverWaitForEachOther_AndNoneIsLost()
    {
        SupportSettings settings = Settings(client: 5, clients: 40);
        List<Guid> people = Enumerable.Range(0, 10).Select(_ => Guid.NewGuid()).ToList();

        SupportQuotaPlace[] places = await Task.WhenAll(people.SelectMany(p => Enumerable.Range(0, 6).Select(_ => TakeAsync(Customer(p), settings))));

        places.Count(p => p.Full is null).Should().Be(40);
        Dictionary<string, int> counts = await CountsAsync();
        counts["clients/2026-12"].Should().Be(40);
        counts.Where(c => c.Key.StartsWith("user:", StringComparison.Ordinal)).Sum(c => c.Value).Should().Be(40);
    }

    [Fact]
    public async Task ANewMonth_StartsAtNothing_AndTheAdminIsNeverCounted()
    {
        Guid studio = Guid.NewGuid();
        SupportSettings settings = Settings(studio: 1);
        await TakeAsync(Owner(studio), settings);
        (await TakeAsync(Owner(studio), settings)).Full.Should().Be(SupportQuotaPlace.FullForStudio);

        _clock.UtcNow = new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero);
        (await TakeAsync(Owner(studio), settings)).Full.Should().BeNull();

        SupportCaller admin = new(Guid.NewGuid(), null, null, null, ["guest", "client", "artist", "owner", "admin"]);
        (await TakeAsync(admin, Settings(studio: 0, client: 0, clients: 0))).Should().Be(SupportQuotaPlace.Unlimited);
        (await CountsAsync()).Should().HaveCount(2);
    }

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task Visitors_AreCountedBySession_ByAddress_AndAllTogether_EachDay()
    {
        await EmptyRedisAsync();
        SupportSettings settings = Settings(session: 2, ip: 3, guests: 4);
        (await FullAsync("a", "1")).Should().BeFalse();
        (await FullAsync("a", "1")).Should().BeFalse();
        (await FullAsync("a", "1")).Should().BeTrue("the session had two");
        (await FullAsync("b", "1")).Should().BeFalse();
        (await FullAsync("b", "1")).Should().BeTrue("the address had three, and a refusal counts for nobody");
        (await FullAsync("b", "2")).Should().BeFalse();
        (await FullAsync("c", "3")).Should().BeTrue("all of them had four");

        _clock.UtcNow = _clock.UtcNow.AddDays(1);
        (await FullAsync("a", "1")).Should().BeFalse();

        async Task<bool> FullAsync(string session, string ip) => (await TakeAsync(Visitor(session, ip), settings)).Full == SupportQuotaPlace.FullForEveryone;
    }

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task AHundredVisitorsAtOnce_ShareTheLastPlace_AndAFailedCallGivesItBack()
    {
        await EmptyRedisAsync();
        SupportSettings settings = Settings(session: 1000, ip: 1000, guests: 1);

        SupportQuotaPlace[] places = await Task.WhenAll(Enumerable.Range(0, 100).Select(i => TakeAsync(Visitor($"s{i}", "9"), settings)));

        SupportQuotaPlace taken = places.Should().ContainSingle(p => p.Full == null).Subject;
        await GiveBackAsync(taken);
        (await TakeAsync(Visitor("later", "9"), settings)).Full.Should().BeNull();
    }

    [Fact]
    [Trait("Clock", "RealOnly")] // see the class
    public async Task AVisitorsKeys_HoldNoAddressAndNoToken_AndEndByThemselves()
    {
        await EmptyRedisAsync();
        await TakeAsync(Visitor("my-secret-token", "203.0.113.7"), Settings());

        List<RedisKey> keys = redis.Connection.GetServers()[0].Keys(pattern: "support:guest:*").ToList();
        keys.Should().HaveCount(3).And.NotContain(k => k.ToString().Contains("203.0") || k.ToString().Contains("secret"));
        foreach (RedisKey key in keys)
            (await redis.Connection.GetDatabase().KeyTimeToLiveAsync(key)).Should().BePositive().And.BeLessThanOrEqualTo(TimeSpan.FromHours(25));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task WithoutRedis_AVisitorIsRefused_NotAnsweredForFree(bool slow)
    {
        IConnectionMultiplexer broken = Substitute.For<IConnectionMultiplexer>();
        broken.GetDatabase(Arg.Any<int>(), Arg.Any<object>()).Returns(_ => throw (slow
            ? new RedisTimeoutException("slow", CommandStatus.Sent)
            : new RedisConnectionException(ConnectionFailureType.UnableToConnect, "down")));

        (await TakeAsync(Visitor("a", "1"), Settings(), broken)).Full.Should().Be(SupportQuotaPlace.FullForEveryone);
        _log.Entries.Should().ContainSingle().Which.Level.Should().Be(LogLevel.Warning);
    }

    [Fact]
    public async Task TheDaysFigures_LoseNothing_WhenManyAddAtOnce()
    {
        DateOnly day = new(2026, 12, 31);
        await Task.WhenAll(Enumerable.Range(0, 40).Select(async _ =>
        {
            await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
            await new SupportFigures(db).AddAsync(day, "client", new SupportFigureChange
            {
                Answered = 1,
                ModelCalls = 1,
                Tokens = new SupportTokens(10, 20, 30, 40),
                CostUsd = 0.000123m,
            }, default);
        }));

        await using AppDbContext read = fixture.CreateDbContext(Guid.Empty);
        SupportDailyStat row = await read.SupportDailyStats.SingleAsync();
        (row.Answered, row.ModelCalls, row.InputTokens, row.OutputTokens, row.CacheReadTokens, row.CacheWriteTokens, row.CostUsd)
            .Should().Be((40, 40, 400, 800, 1200, 1600, 0.00492m));
        SupportFigures figures = new(read);
        (await figures.MonthCostAsync(new DateOnly(2026, 12, 1), default)).Should().Be(0.00492m);
        (await figures.MonthCostAsync(new DateOnly(2027, 1, 1), default)).Should().Be(0m);
    }

    [Fact]
    public async Task Chats_GoAfterSevenDays_WithTheirMessages_AndNothingElseDoes()
    {
        await using (AppDbContext clean = fixture.CreateDbContext(Guid.Empty)) await clean.SupportConversations.ExecuteDeleteAsync();
        DateTime now = _clock.UtcNow.UtcDateTime;
        SupportConversation old = SupportConversation.ForUser(Guid.NewGuid(), null, ["client"], now.AddDays(-7));
        SupportConversation young = SupportConversation.ForGuest("hash", ["guest"], now.AddDays(-7).AddMinutes(1));
        await using (AppDbContext seed = fixture.CreateDbContext(Guid.Empty))
        {
            seed.SupportConversations.AddRange(old, young);
            // The last message of the old chat is younger than the chat: it goes with it all the same.
            seed.SupportMessages.AddRange(Message(old, now.AddDays(-1)), Message(young, now.AddDays(-1)));
            await seed.SaveChangesAsync();
        }

        ListLogger<SupportChatCleanupJob> log = new();
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty)) await new SupportChatCleanupJob(db, FakeStorage.Create(), _clock, log).RunAsync();

        await using AppDbContext read = fixture.CreateDbContext(Guid.Empty);
        (await read.SupportConversations.SingleAsync()).Id.Should().Be(young.Id);
        (await read.SupportMessages.SingleAsync()).ConversationId.Should().Be(young.Id);
        log.Entries.Should().ContainSingle().Which.Message.Should().Contain("deleted 1 chat(s)");

        static SupportMessage Message(SupportConversation chat, DateTime at) => new()
        {
            ConversationId = chat.Id,
            Number = 1,
            Sender = SupportMessage.FromPerson,
            Text = "Hi",
            CreatedAt = at,
            ExpiresAt = at.AddDays(7),
        };
    }

    [Fact]
    public async Task TheFinalPurgeOfAClient_TakesTheirChatsToo()
    {
        Guid studio = Guid.NewGuid(), person = Guid.NewGuid();
        await using (AppDbContext seed = fixture.CreateDbContext(studio))
        {
            seed.Studios.Add(new Studio { Id = studio, Name = "Chats", Slug = studio.ToString("N")[..8], CountryCode = "PT", Currency = "EUR" });
            seed.Clients.Add(new Client
            {
                StudioId = studio,
                UserId = person,
                FirstName = "Ana",
                LastName = "Test",
                Email = $"{person:N}@example.com",
                ErasureRequestedAt = DateTime.UtcNow.AddDays(-60),
            });
            await seed.SaveChangesAsync();
        }
        await ChatsAsync(person, studio, 1);
        Guid other = (await ChatsAsync(Guid.NewGuid(), studio, 1))[0];

        RetentionOptions keep = new() { ConsentForms = 100_000, BodyMaps = 100_000, IntakeForms = 100_000, GracePeriodBeforeHardPurge = 30 };
        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
            await new RetentionPurgeJob(db, FakeStorage.Create(), Substitute.For<IIdentityService>(), Options.Create(keep),
                NullLogger<RetentionPurgeJob>.Instance, TimeProvider.System).RunAsync();

        await using AppDbContext read = fixture.CreateDbContext(Guid.Empty);
        (await read.SupportConversations.AnyAsync(c => c.UserId == person)).Should().BeFalse();
        (await read.SupportConversations.AnyAsync(c => c.Id == other)).Should().BeTrue();
    }

    private async Task<List<Guid>> ChatsAsync(Guid person, Guid studio, int count)
    {
        List<SupportConversation> chats = Enumerable.Range(0, count)
            .Select(_ => SupportConversation.ForUser(person, studio, ["owner"], _clock.UtcNow.UtcDateTime)).ToList();
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        db.SupportConversations.AddRange(chats);
        await db.SaveChangesAsync();
        return chats.Select(c => c.Id).ToList();
    }

    private async Task<SupportMessageResponse> SendAsync(Guid chat, Guid person, Guid studio, SupportSettings settings, ISupportModelClient model)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(person);
        user.Roles.Returns(["owner"]);
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(studio);
        ISupportArticleSearch search = Substitute.For<ISupportArticleSearch>();
        search.SearchAsync(default!, default!, default, default).ReturnsForAnyArgs(
            [new SupportSection(Guid.NewGuid(), Guid.NewGuid(), "x", "Add an artist", "Steps", SupportBlocks.FromText("Do it."), null, [], 5)]);
        await using AppDbContext db = fixture.CreateDbContext(studio);
        SupportFigures figures = new(db);
        return await new SendSupportMessageHandler(
                db, user, tenant, new SupportAvailability(settings, figures, _clock), new SupportRules(Kb), new SupportRetrieval(search, Kb, settings),
                Kb, settings, new SupportQuota(db, redis.Connection, settings, _clock, _log), model, figures,
                new SupportScreenshots(db, FakeStorage.Create(), settings, _clock, NullLogger<SupportScreenshots>.Instance), _clock,
                NullLogger<SendSupportMessageHandler>.Instance)
            .Handle(new SendSupportMessageCommand(chat, "how do i add an artist", null, null), default);
    }
}
