using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Messaging;
using Pena_e_Arte.Application.Messaging.Commands;
using Pena_e_Arte.Application.Messaging.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>MESSAGES-REST step 5 (Phi, 22 Dec 2026): how long photos in messages are kept, and that a file always goes before
/// the row that names it. Real MySQL: the filters and the foreign keys' cascades are the real ones.</summary>
[Collection("Database")]
public class MessagePhotosIntegrationTests(DatabaseFixture fixture)
{
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);
    private readonly IR2Service _r2 = FakeStorage.Create();

    [Fact]
    public async Task APhoto_IsKeptForAYear_ThenItsFileGoes_ThenItsRow_AndTheMessageStays()
    {
        Seeded s = await SeedAsync(sentAt: Now.UtcDateTime.AddDays(-365));

        await RunJobAsync(Now);
        (await PhotoAsync(s))!.DeletedAt.Should().BeNull("365 days is the last one it is kept");
        (await ReadAsync(s)).Photos.Should().ContainSingle();

        await RunJobAsync(Now.AddMinutes(1));
        (await PhotoAsync(s))!.DeletedAt.Should().Be(Now.UtcDateTime.AddMinutes(1));
        ChatMessageResponse message = await ReadAsync(s);
        message.Photos.Should().BeEmpty();
        message.PhotoCount.Should().Be(1, "the thread says that there was one");
        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        bool rowWasThere = false;
        _r2.When(r => r.DeleteAsync(StorageBucket.Private, s.Key, Arg.Any<CancellationToken>()))
            .Do(_ => rowWasThere = PhotoAsync(s).GetAwaiter().GetResult() is not null);
        ListLogger<RetentionPurgeJob> logger = new();
        await RunJobAsync(Now.AddDays(31), logger);

        rowWasThere.Should().BeTrue("the file goes first");
        (await PhotoAsync(s)).Should().BeNull();
        (await ReadAsync(s)).PhotoCount.Should().Be(1);
        logger.Messages(LogLevel.Information).Single(m => m.StartsWith("RetentionPurgeJob finished"))
            .Should().Contain("message photos: soft-deleted ").And.NotContain("messages/");
    }

    [Fact]
    public async Task ADeletedAccountsConversation_WaitsForItsFiles()
    {
        Seeded s = await SeedAsync(sentAt: Now.UtcDateTime.AddDays(-40));
        Seeded other = await SeedAsync(sentAt: Now.UtcDateTime.AddDays(-40));
        await PutAwayAsync(s, Now.UtcDateTime.AddDays(-31));
        await PutAwayAsync(other, Now.UtcDateTime.AddDays(-31));
        bool storageIsDown = true;
        _r2.DeleteAsync(StorageBucket.Private, s.Key, Arg.Any<CancellationToken>())
            .Returns(_ => storageIsDown ? Task.FromException(new InvalidOperationException("storage is down")) : Task.CompletedTask);

        await RunJobAsync(Now);
        (await PhotoAsync(s)).Should().NotBeNull("its file is still there, and this row is what names it");
        (await ConversationExistsAsync(s)).Should().BeTrue("the cascade would take the photo's row with it");
        (await ConversationExistsAsync(other)).Should().BeFalse("one file that can't be deleted doesn't hold up the rest");

        storageIsDown = false;
        await RunJobAsync(Now.AddDays(1));
        (await PhotoAsync(s)).Should().BeNull();
        (await ConversationExistsAsync(s)).Should().BeFalse();
    }

    // The whole path with the real erasure, the real cancel and the real job: every kind of row must be in all three.
    [Fact]
    public async Task ADeletedClient_LeavesNothingAfterTheGracePeriod_AndACancelBringsAllOfItBack()
    {
        Seeded s = await SeedAsync(sentAt: DateTime.UtcNow);
        Guid client;
        await using (AppDbContext db = fixture.CreateDbContext(s.Studio))
        {
            client = (await db.Clients.SingleAsync(c => c.UserId == s.Client)).Id;
            db.ClientNotes.Add(new ClientNote { StudioId = s.Studio, ClientId = client, AuthorUserId = s.Artist, AuthorRole = "artist", Body = "Likes to hear the price first" });
            await db.SaveChangesAsync();
        }
        LeftOver everything = new(Conversations: 1, Messages: 1, Notes: 1, Photos: 1), nothing = new(0, 0, 0, 0);
        (await CountAsync(s, client, hiddenToo: false)).Should().Be(everything);

        await EraseAsync(s, client);
        (await CountAsync(s, client, hiddenToo: false)).Should().Be(nothing, "nobody sees any of it from now on");
        (await CountAsync(s, client, hiddenToo: true)).Should().Be(everything, "a cancel must find it");

        await using (AppDbContext db = fixture.CreateDbContext(s.Studio))
            await new CancelDataErasureHandler(db, Substitute.For<IIdentityService>()).Handle(new CancelDataErasureCommand(client), default);
        (await CountAsync(s, client, hiddenToo: false)).Should().Be(everything);
        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), s.Key, Arg.Any<CancellationToken>());

        await EraseAsync(s, client);
        await RunJobAsync(DateTimeOffset.UtcNow.AddDays(29));
        (await CountAsync(s, client, hiddenToo: true)).Should().Be(everything, "the grace period isn't over");
        await _r2.DidNotReceive().DeleteAsync(Arg.Any<StorageBucket>(), s.Key, Arg.Any<CancellationToken>());

        await RunJobAsync(DateTimeOffset.UtcNow.AddDays(31));
        (await CountAsync(s, client, hiddenToo: true)).Should().Be(nothing);
        await _r2.Received(1).DeleteAsync(StorageBucket.Private, s.Key, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task TryAgain_WithTheSameId_KeepsOneMessageAndItsFirstPhotos()
    {
        Seeded s = await SeedAsync(sentAt: DateTime.UtcNow);
        Guid clientMessageId = Guid.NewGuid();
        string first = NewKey(s), second = NewKey(s);

        ChatMessageResponse sent = await SendAsync(s, clientMessageId, first);
        ChatMessageResponse again = await SendAsync(s, clientMessageId, second); // the upload was done again as well

        again.Id.Should().Be(sent.Id);
        again.PhotoCount.Should().Be(1);
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        (await db.ChatMessagePhotos.Where(p => p.ChatMessageId == sent.Id).Select(p => p.ImageUrl).ToListAsync())
            .Should().Equal(FakeStorage.PrivateRef(first));
    }

    // Two of the lists of stored files that a new column must be in: the orphan sweep would delete live photos otherwise.
    [Fact]
    public async Task TheSweep_SeesEveryStudiosPhotos_DeletedOnesIncluded()
    {
        Seeded kept = await SeedAsync(sentAt: DateTime.UtcNow);
        Seeded softDeleted = await SeedAsync(sentAt: DateTime.UtcNow);
        await PutAwayAsync(softDeleted, DateTime.UtcNow);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        StoredObjectReferences refs = await new StoredObjectReferenceReader(db, _r2).ReadAsync(default);

        refs.IsReferenced(kept.Key).Should().BeTrue();
        refs.IsReferenced(softDeleted.Key).Should().BeTrue();
        refs.IsReferenced(NewKey(kept)).Should().BeFalse("one that was uploaded and never sent goes with the sweep");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private sealed record Seeded(Guid Studio, Guid Conversation, Guid Client, Guid Artist, Guid Message, string Key);

    private sealed record LeftOver(int Conversations, int Messages, int Notes, int Photos);

    /// <summary>What the studio's own people can see, or (<paramref name="hiddenToo"/>) what the tables hold.</summary>
    private async Task<LeftOver> CountAsync(Seeded s, Guid client, bool hiddenToo)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        IQueryable<T> All<T>() where T : class => hiddenToo ? db.Set<T>().IgnoreQueryFilters() : db.Set<T>();
        return new LeftOver(
            await All<Conversation>().CountAsync(c => c.Id == s.Conversation),
            await All<ChatMessage>().CountAsync(m => m.ConversationId == s.Conversation),
            await All<ClientNote>().CountAsync(n => n.ClientId == client),
            await All<ChatMessagePhoto>().CountAsync(p => p.ConversationId == s.Conversation));
    }

    private async Task EraseAsync(Seeded s, Guid client)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        await new RequestDataErasureHandler(db, Substitute.For<IIdentityService>(), _r2, NullLogger<RequestDataErasureHandler>.Instance)
            .Handle(new RequestDataErasureCommand(client), default);
    }

    private static string NewKey(Seeded s) => $"{s.Studio}/messages/{s.Conversation}/{Guid.NewGuid():N}.jpg";

    private async Task<Seeded> SeedAsync(DateTime sentAt)
    {
        Studio studio = new() { Name = "Demo", Slug = $"demo-{Guid.NewGuid():N}", Currency = "ALL" };
        Client client = new() { StudioId = studio.Id, UserId = Guid.NewGuid(), FirstName = "Ana", LastName = "Demo", Email = $"{Guid.NewGuid():N}@example.test" };
        Guid artist = Guid.NewGuid();
        Conversation conversation = Conversation.Create(studio.Id, client.UserId!.Value, "client", artist, "artist");
        ChatMessage message = ChatMessage.Create(studio.Id, conversation.Id, client.UserId.Value, "client", "Look", photoCount: 1);
        Seeded s = new(studio.Id, conversation.Id, client.UserId.Value, artist, message.Id, "");
        s = s with { Key = NewKey(s) };
        await using AppDbContext db = fixture.CreateDbContext(studio.Id);
        db.AddRange(studio, client, conversation, message, new ChatMessagePhoto
        {
            StudioId = studio.Id,
            ChatMessageId = message.Id,
            ConversationId = conversation.Id,
            ImageUrl = FakeStorage.PrivateRef(s.Key),
            Width = 100,
            Height = 100,
            CreatedAt = sentAt,
        });
        await db.SaveChangesAsync();
        return s;
    }

    /// <summary>What an account deletion does to the conversation, at a chosen moment.</summary>
    private async Task PutAwayAsync(Seeded s, DateTime at)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        (await db.Conversations.SingleAsync(c => c.Id == s.Conversation)).DeletedAt = at;
        (await db.ChatMessages.SingleAsync(m => m.Id == s.Message)).DeletedAt = at;
        (await db.ChatMessagePhotos.SingleAsync(p => p.ChatMessageId == s.Message)).DeletedAt = at;
        await db.SaveChangesAsync();
    }

    private async Task<ChatMessagePhoto?> PhotoAsync(Seeded s)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        return await db.ChatMessagePhotos.IgnoreQueryFilters().AsNoTracking().SingleOrDefaultAsync(p => p.ChatMessageId == s.Message);
    }

    private async Task<bool> ConversationExistsAsync(Seeded s)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        return await db.Conversations.IgnoreQueryFilters().AnyAsync(c => c.Id == s.Conversation);
    }

    private async Task<ChatMessageResponse> ReadAsync(Seeded s)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        return (await new GetConversationMessagesHandler(db, User(s.Artist, "artist"), _r2)
            .Handle(new GetConversationMessagesQuery(s.Conversation, null, 30), default)).Single();
    }

    private async Task<ChatMessageResponse> SendAsync(Seeded s, Guid clientMessageId, string key)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(s.Studio);
        IMessagingSettings settings = Substitute.For<IMessagingSettings>();
        settings.PhotosEnabled.Returns(true);
        return await new SendChatMessageHandler(
                db, User(s.Client, "client"), tenant, Substitute.For<IRealtimeNotifier>(), Substitute.For<IJobScheduler>(), _r2, settings)
            .Handle(new SendChatMessageCommand(s.Conversation, new SendChatMessageRequest(
                "", ClientMessageId: clientMessageId, Photos: [new ChatMessagePhotoRequest(FakeStorage.PrivateRef(key), 10, 10)])), default);
    }

    private static ICurrentUser User(Guid id, string role)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(id);
        user.Role.Returns(role);
        return user;
    }

    private async Task RunJobAsync(DateTimeOffset now, ILogger<RetentionPurgeJob>? logger = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.NewGuid());
        RetentionOptions opts = new() { ConsentForms = 100_000, BodyMaps = 100_000, IntakeForms = 100_000 };
        await new RetentionPurgeJob(db, _r2, Substitute.For<IIdentityService>(), Options.Create(opts),
            logger ?? NullLogger<RetentionPurgeJob>.Instance, new TestClock(now)).RunAsync();
    }
}
