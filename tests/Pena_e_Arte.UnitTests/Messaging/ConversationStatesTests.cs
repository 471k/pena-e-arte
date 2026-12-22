using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Messaging;
using Pena_e_Arte.Application.Messaging.Commands;
using Pena_e_Arte.Application.Messaging.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Messaging;

/// <summary>MESSAGES-REST step 2: "Mark as unread" and closing a conversation, each for the person who did it.</summary>
public class ConversationStatesTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly Guid _studio = Guid.NewGuid();
    private readonly Guid _artist = Guid.NewGuid();
    private readonly Guid _client = Guid.NewGuid();
    private readonly SettableClock _clock = new();

    [Fact]
    public async Task MarkUnread_CountsOneForThePersonWhoDidIt_AndNothingForTheOther()
    {
        Conversation conversation = await SeedAsync();

        await UnreadAsync(conversation, _artist);

        (await CountAsync(_artist)).Should().Be(1);
        (await CountAsync(_client)).Should().Be(0);
        (await ListAsync(_artist)).Single().IsMarkedUnread.Should().BeTrue();
        (await ListAsync(_client)).Single().IsMarkedUnread.Should().BeFalse();
        await _realtime.Received(1).NotifyUserAsync(_artist, "ConversationChanged", Arg.Any<object>(), Arg.Any<CancellationToken>());
        await _realtime.DidNotReceive().NotifyUserAsync(_client, Arg.Any<string>(), Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task AMarkedConversationWithUnreadMessages_CountsItsMessagesOnly()
    {
        Conversation conversation = await SeedAsync(unreadFromClient: 3);

        await UnreadAsync(conversation, _artist);

        (await CountAsync(_artist)).Should().Be(3);
    }

    [Fact]
    public async Task Reading_ClearsTheMark_AlsoWhenNoMessageIsUnread_WithoutTellingTheOtherPerson()
    {
        Conversation conversation = await SeedAsync();
        await UnreadAsync(conversation, _artist);
        _realtime.ClearReceivedCalls();

        await new MarkConversationReadHandler(_db, User(_artist, "artist"), _realtime)
            .Handle(new MarkConversationReadCommand(conversation.Id), default);

        (await CountAsync(_artist)).Should().Be(0);
        await _realtime.Received(1).NotifyUserAsync(_artist, "ConversationChanged", Arg.Any<object>(), Arg.Any<CancellationToken>());
        await _realtime.DidNotReceive().NotifyUserAsync(_client, Arg.Any<string>(), Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Reading_WithNothingToRead_SavesAndTellsNothing()
    {
        Conversation conversation = await SeedAsync();

        await new MarkConversationReadHandler(_db, User(_artist, "artist"), _realtime)
            .Handle(new MarkConversationReadCommand(conversation.Id), default);

        _realtime.ReceivedCalls().Should().BeEmpty();
    }

    [Theory]
    [InlineData("client")]
    [InlineData("artist")]
    public async Task Closed_IsForTheOneWhoClosed_AndEndsWithTheNextMessage_FromEitherSide(string whoWrites)
    {
        Conversation conversation = await SeedAsync();
        await CloseAsync(conversation, _artist);

        (await ListAsync(_artist)).Single().IsClosed.Should().BeTrue();
        (await ListAsync(_client)).Single().IsClosed.Should().BeFalse();

        Guid sender = whoWrites == "client" ? _client : _artist;
        _clock.Now = _clock.Now.AddMinutes(1);
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(_studio);
        await new SendChatMessageHandler(_db, User(sender, whoWrites), tenant, _realtime, Substitute.For<IJobScheduler>(), FakeStorage.Create(), Substitute.For<IMessagingSettings>())
            .Handle(new SendChatMessageCommand(conversation.Id, new SendChatMessageRequest("One more thing")), default);

        (await ListAsync(_artist)).Single().IsClosed.Should().BeFalse();
    }

    [Fact]
    public async Task Reopen_UndoesClosing_AndClosingAgainWorks()
    {
        Conversation conversation = await SeedAsync();
        await CloseAsync(conversation, _artist);

        await new ReopenConversationHandler(_db, User(_artist, "artist"), _realtime)
            .Handle(new ReopenConversationCommand(conversation.Id), default);
        (await ListAsync(_artist)).Single().IsClosed.Should().BeFalse();

        await CloseAsync(conversation, _artist);
        (await ListAsync(_artist)).Single().IsClosed.Should().BeTrue();
        _db.ConversationStates.Should().ContainSingle("one row per person and conversation");
    }

    [Fact]
    public async Task SomebodyElsesConversation_IsRefused()
    {
        Conversation conversation = await SeedAsync();
        Guid stranger = Guid.NewGuid();

        await FluentActions.Awaiting(() => UnreadAsync(conversation, stranger)).Should().ThrowAsync<ForbiddenException>();
        await FluentActions.Awaiting(() => CloseAsync(conversation, stranger)).Should().ThrowAsync<ForbiddenException>();
        await FluentActions.Awaiting(() => new ReopenConversationHandler(_db, User(stranger, "artist"), _realtime)
            .Handle(new ReopenConversationCommand(conversation.Id), default)).Should().ThrowAsync<ForbiddenException>();
        _db.ConversationStates.Should().BeEmpty();
    }

    [Fact]
    public async Task StartingAConversationThatIsClosed_SaysThatItIs()
    {
        _db.Clients.Add(new Client { StudioId = _studio, UserId = _client, FirstName = "Ana", LastName = "Hoxha", Email = "ana@test.com" });
        Conversation conversation = await SeedAsync(ownerInstead: true);
        await CloseAsync(conversation, _artist);
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(_studio);

        ConversationResponse response = await new CreateConversationHandler(
                _db, User(_artist, "owner"), tenant, Substitute.For<IIdentityService>())
            .Handle(new CreateConversationCommand(new CreateConversationRequest(_client)), default);

        response.Id.Should().Be(conversation.Id);
        response.IsClosed.Should().BeTrue();
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private sealed class SettableClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private static ICurrentUser User(Guid id, string role)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(id);
        user.Role.Returns(role);
        return user;
    }

    private async Task<Conversation> SeedAsync(int unreadFromClient = 0, bool ownerInstead = false)
    {
        Conversation conversation = Conversation.Create(_studio, _client, "client", _artist, ownerInstead ? "owner" : "artist");
        _db.Conversations.Add(conversation);
        ChatMessage first = ChatMessage.Create(_studio, conversation.Id, _client, "client", "Hello");
        first.MarkRead();
        _db.ChatMessages.Add(first);
        for (int i = 0; i < unreadFromClient; i++)
            _db.ChatMessages.Add(ChatMessage.Create(_studio, conversation.Id, _client, "client", $"Unread {i}"));
        conversation.RecordLastMessage(_client, "Hello", null);
        await _db.SaveChangesAsync();
        _clock.Now = DateTimeOffset.UtcNow;
        return conversation;
    }

    private Task UnreadAsync(Conversation c, Guid who) =>
        new MarkConversationUnreadHandler(_db, User(who, "artist"), _realtime, _clock).Handle(new MarkConversationUnreadCommand(c.Id), default);

    private Task CloseAsync(Conversation c, Guid who) =>
        new CloseConversationHandler(_db, User(who, "artist"), _realtime, _clock).Handle(new CloseConversationCommand(c.Id), default);

    private Task<int> CountAsync(Guid who) =>
        new GetUnreadMessageCountHandler(_db, User(who, "artist")).Handle(new GetUnreadMessageCountQuery(), default);

    private Task<List<ConversationResponse>> ListAsync(Guid who) =>
        new GetConversationsHandler(_db, User(who, "artist"), Substitute.For<IIdentityService>()).Handle(new GetConversationsQuery(), default);
}
