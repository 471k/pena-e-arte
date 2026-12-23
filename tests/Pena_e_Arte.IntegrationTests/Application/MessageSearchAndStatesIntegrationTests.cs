using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using Pena_e_Arte.Application.Messaging;
using Pena_e_Arte.Application.Messaging.Commands;
using Pena_e_Arte.Application.Messaging.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Application;

/// <summary>MESSAGES-REST step 2, the parts only a real MySQL decides: the collation, the escaping and the unique indexes.</summary>
[Collection("Database")]
public class MessageSearchAndStatesIntegrationTests(DatabaseFixture fixture)
{
    private readonly Guid _studio = Guid.NewGuid();
    private readonly Guid _artist = Guid.NewGuid();
    private readonly Guid _client = Guid.NewGuid();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();

    [Theory]
    [InlineData("koci", "Mr Koçi asked about the price", true)]
    [InlineData("KOÇI", "mr koci asked about the price", true)]
    [InlineData("enderr", "Një ëndërr me tatuazh", true)]
    [InlineData("100%", "It is 100% healed", true)]
    [InlineData("100%", "It costs 1000 euros", false)] // "%" is a character here, not a wildcard
    [InlineData("a_b", "file axb", false)]             // nor is "_"
    [InlineData(@"c:\art", @"It is in c:\art now", true)]
    [InlineData("price", "Nothing about money", false)]
    public async Task Search_IgnoresCaseAndAccents_AndTakesWildcardsLiterally(string term, string text, bool found)
    {
        Guid conversation = await SeedAsync(_client, _artist, text);

        List<MessageSearchResultResponse> results = await SearchAsync(_artist, term);

        results.Select(r => r.ConversationId).Should().BeEquivalentTo(found ? new[] { conversation } : []);
        if (found) results.Single().Snippet.Should().Be(text);
    }

    [Fact]
    public async Task Search_NeverReachesAnotherPersonsConversation_NorAnotherStudio()
    {
        await SeedAsync(_client, _artist, "secret flower");
        Guid colleague = Guid.NewGuid();
        await using (AppDbContext elsewhere = fixture.CreateDbContext(Guid.NewGuid()))
        {
            Conversation other = Conversation.Create(Guid.NewGuid(), _artist, "artist", _client, "client");
            elsewhere.Conversations.Add(other);
            elsewhere.ChatMessages.Add(ChatMessage.Create(other.StudioId, other.Id, _client, "client", "secret flower elsewhere"));
            await elsewhere.SaveChangesAsync();
        }

        (await SearchAsync(colleague, "secret")).Should().BeEmpty();
        (await SearchAsync(_artist, "secret")).Should().ContainSingle().Which.Snippet.Should().Be("secret flower");
    }

    [Fact]
    public async Task Search_GivesTheNewestTwenty_ClosedConversationsIncluded()
    {
        Guid conversation = await SeedAsync(_client, _artist, [.. Enumerable.Range(1, 25).Select(i => $"rose {i}")]);
        await using (AppDbContext db = fixture.CreateDbContext(_studio))
            await new CloseConversationHandler(db, User(_artist, "artist"), _realtime, TimeProvider.System)
                .Handle(new CloseConversationCommand(conversation), default);

        List<MessageSearchResultResponse> results = await SearchAsync(_artist, "rose");

        results.Select(r => r.Snippet).Should().Equal(Enumerable.Range(6, 20).Reverse().Select(i => $"rose {i}"));
        results.Should().OnlyContain(r => !r.FromMe);
    }

    [Fact]
    public async Task TheSameMessageTwiceAtTheSameMoment_IsStoredAndAnnouncedOnce()
    {
        Guid conversation = await SeedAsync(_client, _artist);
        Guid clientMessageId = Guid.NewGuid();

        ChatMessageResponse[] answers = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => Task.Run(async () =>
        {
            await using AppDbContext db = fixture.CreateDbContext(_studio);
            ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
            tenant.StudioId.Returns(_studio);
            return await new SendChatMessageHandler(
                db, User(_client, "client"), tenant, _realtime, _jobs, FakeStorage.Create(), Substitute.For<IMessagingSettings>()).Handle(
                new SendChatMessageCommand(conversation, new SendChatMessageRequest("Hello", ClientMessageId: clientMessageId)), default);
        })));

        answers.Select(a => a.Id).Distinct().Should().ContainSingle("every try gets the stored message");
        await using AppDbContext after = fixture.CreateDbContext(_studio);
        (await after.ChatMessages.CountAsync(m => m.ConversationId == conversation)).Should().Be(1);
        await _realtime.Received(1).NotifyUserAsync(_artist, "MessageReceived", Arg.Any<object>(), Arg.Any<CancellationToken>());
        _jobs.Received(1).EnqueueNewMessageEmail(Arg.Any<Guid>());
    }

    [Fact]
    public async Task TheSameIdFromTheOtherPerson_IsAnotherMessage()
    {
        Guid conversation = await SeedAsync(_client, _artist);
        Guid id = Guid.NewGuid();
        await using (AppDbContext db = fixture.CreateDbContext(_studio))
        {
            db.ChatMessages.AddRange(
                ChatMessage.Create(_studio, conversation, _client, "client", "one", clientMessageId: id),
                ChatMessage.Create(_studio, conversation, _artist, "artist", "two", clientMessageId: id),
                ChatMessage.Create(_studio, conversation, _client, "client", "old one"),
                ChatMessage.Create(_studio, conversation, _client, "client", "old two"));
            Func<Task> act = () => db.SaveChangesAsync();
            await act.Should().NotThrowAsync();
        }
    }

    [Fact]
    public async Task TwoTabsMarkingAtTheSameMoment_LeaveOneRow_WithBothChanges()
    {
        Guid conversation = await SeedAsync(_client, _artist, "Hello");

        await Task.WhenAll(
            Task.Run(async () =>
            {
                await using AppDbContext db = fixture.CreateDbContext(_studio);
                await new MarkConversationUnreadHandler(db, User(_artist, "artist"), _realtime, TimeProvider.System)
                    .Handle(new MarkConversationUnreadCommand(conversation), default);
            }),
            Task.Run(async () =>
            {
                await using AppDbContext db = fixture.CreateDbContext(_studio);
                await new CloseConversationHandler(db, User(_artist, "artist"), _realtime, TimeProvider.System)
                    .Handle(new CloseConversationCommand(conversation), default);
            }));

        await using AppDbContext after = fixture.CreateDbContext(_studio);
        ConversationState state = await after.ConversationStates.SingleAsync(s => s.ConversationId == conversation);
        state.MarkedUnreadAt.Should().NotBeNull();
        state.ClosedAt.Should().NotBeNull();
    }

    [Fact]
    public async Task ADeletedConversation_TakesItsStatesWithIt()
    {
        Guid conversation = await SeedAsync(_client, _artist, "Hello");
        await using AppDbContext db = fixture.CreateDbContext(_studio);
        db.ConversationStates.Add(ConversationState.Create(_studio, conversation, _artist));
        await db.SaveChangesAsync();

        await db.Conversations.Where(c => c.Id == conversation).ExecuteDeleteAsync();

        (await db.ConversationStates.IgnoreQueryFilters().AnyAsync(s => s.ConversationId == conversation)).Should().BeFalse();
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private static ICurrentUser User(Guid id, string role)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(id);
        user.Role.Returns(role);
        return user;
    }

    private async Task<List<MessageSearchResultResponse>> SearchAsync(Guid caller, string term)
    {
        await using AppDbContext db = fixture.CreateDbContext(_studio);
        return await new SearchMessagesHandler(db, User(caller, "artist"))
            .Handle(new SearchMessagesQuery(new SearchMessagesRequest(term)), default);
    }

    private async Task<Guid> SeedAsync(Guid client, Guid artist, params string[] texts)
    {
        await using AppDbContext db = fixture.CreateDbContext(_studio);
        Conversation conversation = Conversation.Create(_studio, client, "client", artist, "artist");
        db.Conversations.Add(conversation);
        for (int i = 0; i < texts.Length; i++)
        {
            db.ChatMessages.Add(ChatMessage.Create(_studio, conversation.Id, client, "client", texts[i]))
                .Property(m => m.CreatedAt).CurrentValue = DateTime.UtcNow.AddHours(-1).AddMinutes(i);
            conversation.RecordLastMessage(client, texts[i], null);
        }
        await db.SaveChangesAsync();
        return conversation.Id;
    }
}
