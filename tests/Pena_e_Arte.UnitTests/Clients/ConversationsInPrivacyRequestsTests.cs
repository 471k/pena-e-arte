using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Clients.Queries;
using Pena_e_Arte.Application.Messaging.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Clients;

/// <summary>MESSAGES-REST P1 (Phi, 22 Dec 2026): a client's conversations are part of "Delete my account" and of "Export
/// my data". The purge and the real filters: MessagesInPrivacyRequestsIntegrationTests.</summary>
public class ConversationsInPrivacyRequestsTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();
    private readonly Guid _login = Guid.NewGuid();
    private readonly Guid _studioA = Guid.NewGuid();
    private readonly Guid _studioB = Guid.NewGuid();
    private readonly Guid _artist = Guid.NewGuid();
    private readonly Guid _owner = Guid.NewGuid();

    private Task EraseAsync(Guid clientId) =>
        new RequestDataErasureHandler(_db, _identity, FakeStorage.Create(), NullLogger<RequestDataErasureHandler>.Instance)
            .Handle(new RequestDataErasureCommand(clientId), default);

    [Fact]
    public async Task Erasure_PutsAwayTheWholeConversation_InEveryStudio_AtTheSameInstantAsTheClient()
    {
        Client here = await SeedClientAsync(_studioA, _login);
        await SeedClientAsync(_studioB, _login);
        Conversation withArtist = await SeedConversationAsync(_studioA, _artist, "artist", "Hello", "Hi there");
        Conversation withOwnerThere = await SeedConversationAsync(_studioB, _owner, "owner", "Good morning");

        await EraseAsync(here.Id);

        DateTime requestedAt = _db.Clients.Single(c => c.Id == here.Id).ErasureRequestedAt!.Value;
        foreach (Conversation conversation in new[] { withArtist, withOwnerThere })
        {
            _db.Conversations.Single(c => c.Id == conversation.Id).DeletedAt.Should().Be(requestedAt);
            _db.ChatMessages.Where(m => m.ConversationId == conversation.Id).ToList()
                .Should().OnlyContain(m => m.DeletedAt == requestedAt, "both sides go");
        }
    }

    [Fact]
    public async Task Erasure_LeavesOtherPeoplesConversations_AndTheSameLoginsOwnWorkAsAnArtist()
    {
        Client here = await SeedClientAsync(_studioA, _login);
        Guid someoneElse = Guid.NewGuid();
        await SeedClientAsync(_studioA, someoneElse);
        Conversation theirs = await SeedConversationAsync(_studioA, _artist, "artist", ["Mine to keep"], client: someoneElse);
        // The same login works as an artist at studio B, and writes there to one of its clients.
        await SeedClientAsync(_studioB, _login);
        Conversation asArtist = Conversation.Create(_studioB, _login, "artist", someoneElse, "client");
        _db.Conversations.Add(asArtist);
        await _db.SaveChangesAsync();

        await EraseAsync(here.Id);

        _db.Conversations.Single(c => c.Id == theirs.Id).DeletedAt.Should().BeNull();
        _db.ChatMessages.Single(m => m.ConversationId == theirs.Id).DeletedAt.Should().BeNull();
        _db.Conversations.Single(c => c.Id == asArtist.Id).DeletedAt.Should().BeNull();
    }

    [Fact]
    public async Task Cancel_BringsBackWhatThisRequestPutAway_AndNothingElse()
    {
        Client here = await SeedClientAsync(_studioA, _login);
        Conversation goes = await SeedConversationAsync(_studioA, _artist, "artist", "Hello", "Hi there");
        DateTime earlier = DateTime.UtcNow.AddDays(-60);
        ChatMessage goneBefore = ChatMessage.Create(_studioA, goes.Id, _artist, "artist", "Gone before");
        goneBefore.DeletedAt = earlier;
        _db.ChatMessages.Add(goneBefore);
        Conversation putAwayBefore = await SeedConversationAsync(_studioA, _owner, "owner", "Old");
        putAwayBefore.DeletedAt = earlier;
        await _db.SaveChangesAsync();

        await EraseAsync(here.Id);
        await new CancelDataErasureHandler(_db, _identity).Handle(new CancelDataErasureCommand(here.Id), default);

        _db.Conversations.Single(c => c.Id == goes.Id).DeletedAt.Should().BeNull();
        _db.ChatMessages.Where(m => m.ConversationId == goes.Id && m.Id != goneBefore.Id).ToList().Should().OnlyContain(m => m.DeletedAt == null);
        _db.ChatMessages.Single(m => m.Id == goneBefore.Id).DeletedAt.Should().Be(earlier);
        _db.Conversations.Single(c => c.Id == putAwayBefore.Id).DeletedAt.Should().Be(earlier);
    }

    [Fact]
    public async Task Export_HasBothSides_OldestFirst_PerStudio_WithNamesAndNobodyElsesMessages()
    {
        await SeedStudioAsync(_studioA, "Studio A");
        await SeedStudioAsync(_studioB, "Studio B");
        await SeedClientAsync(_studioA, _login);
        await SeedClientAsync(_studioB, _login);
        _db.Artists.Add(new Artist { StudioId = _studioA, UserId = _artist, FirstName = "Mira", LastName = "Test", Email = "mira@example.com" });
        _identity.GetUserEmailAsync(_owner, Arg.Any<CancellationToken>()).Returns("owner@example.com");
        _identity.GetUserDisplayNameAsync("owner@example.com", Arg.Any<CancellationToken>()).Returns("Olta Test");
        await SeedConversationAsync(_studioA, _artist, "artist", "Hello", "Hi there", "See you");
        await SeedConversationAsync(_studioB, _owner, "owner", "Good morning");
        await SeedConversationAsync(_studioA, _artist, "artist", ["Not yours"], client: Guid.NewGuid());
        Conversation deleted = await SeedConversationAsync(_studioB, _artist, "artist", "Already deleted");
        deleted.DeletedAt = DateTime.UtcNow;
        _db.Conversations.Add(Conversation.Create(_studioA, _login, "client", _owner, "owner")); // nobody wrote in it
        await _db.SaveChangesAsync();
        _user.UserId.Returns(_login);

        ClientDataExportResponse export = await new ExportMyDataHandler(_db, _user, FakeStorage.Create(), _identity, TwoStepOff.Create())
            .Handle(new ExportMyDataQuery(), default);

        ClientDataExportConversation atA = export.Studios.Single(s => s.StudioName == "Studio A").Conversations.Should().ContainSingle().Subject;
        atA.WithRole.Should().Be("artist");
        atA.WithName.Should().Be("Mira Test");
        atA.Messages.Select(m => (m.From, m.Text)).Should().Equal(("you", "Hello"), ("Mira Test", "Hi there"), ("you", "See you"));
        ClientDataExportConversation atB = export.Studios.Single(s => s.StudioName == "Studio B").Conversations.Should().ContainSingle().Subject;
        atB.WithName.Should().Be("Olta Test");
        atB.Messages.Should().ContainSingle(m => m.From == "you" && m.Text == "Good morning");
    }

    [Fact]
    public async Task ANewConversationWithAClientWhoAskedToBeDeleted_IsRefusedWithTheReason()
    {
        // With an old conversation still in the table: MessagesInPrivacyRequestsIntegrationTests (needs the real filter).
        Client here = await SeedClientAsync(_studioA, _login);
        await EraseAsync(here.Id);
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(_studioA);
        _user.UserId.Returns(_owner);
        _user.Role.Returns("owner");

        Func<Task> act = () => new CreateConversationHandler(_db, _user, tenant, _identity)
            .Handle(new CreateConversationCommand(new CreateConversationRequest(_login)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("This client asked to delete their account*");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private async Task SeedStudioAsync(Guid id, string name)
    {
        _db.Studios.Add(new Studio { Id = id, Name = name, Slug = name.ToLowerInvariant().Replace(' ', '-'), OwnerEmail = "owner@example.com" });
        await _db.SaveChangesAsync();
    }

    private async Task<Client> SeedClientAsync(Guid studioId, Guid userId)
    {
        Client client = new() { StudioId = studioId, UserId = userId, FirstName = "Test", LastName = "Client", Email = $"{Guid.NewGuid()}@test.com" };
        _db.Clients.Add(client);
        await _db.SaveChangesAsync();
        return client;
    }

    private Task<Conversation> SeedConversationAsync(Guid studioId, Guid other, string otherRole, params string[] texts) =>
        SeedConversationAsync(studioId, other, otherRole, texts, _login);

    /// <summary>A conversation in which the two write in turn, the client first, a minute apart.</summary>
    private async Task<Conversation> SeedConversationAsync(Guid studioId, Guid other, string otherRole, string[] texts, Guid client)
    {
        Conversation conversation = Conversation.Create(studioId, client, "client", other, otherRole);
        _db.Conversations.Add(conversation);
        for (int i = 0; i < texts.Length; i++)
        {
            bool fromClient = i % 2 == 0;
            ChatMessage message = ChatMessage.Create(
                studioId, conversation.Id, fromClient ? client : other, fromClient ? "client" : otherRole, texts[i]);
            _db.ChatMessages.Add(message).Property(m => m.CreatedAt).CurrentValue = DateTime.UtcNow.AddHours(-1).AddMinutes(i);
            conversation.RecordLastMessage(message.SenderUserId, texts[i], null);
        }
        await _db.SaveChangesAsync();
        return conversation;
    }
}
