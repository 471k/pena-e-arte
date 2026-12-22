using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using NSubstitute;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Messaging.Commands;
using Pena_e_Arte.Application.Messaging.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>MESSAGES-REST P1 (Phi, 22 Dec 2026): the whole path of a client's conversations through "Delete my account",
/// against real MySQL: the filters, the foreign key's cascade and the purge's own sweep are the real ones.</summary>
[Collection("Database")]
public class MessagesInPrivacyRequestsIntegrationTests(DatabaseFixture fixture)
{
    private static readonly IIdentityService NoOpIdentity = Substitute.For<IIdentityService>();
    private static readonly DateTimeOffset Now = new(2026, 12, 22, 12, 0, 0, TimeSpan.Zero);

    [Fact]
    public async Task AfterTheGracePeriod_NoConversationAndNoMessageIsLeft_InAnyStudio()
    {
        Guid login = Guid.NewGuid();
        Seeded here = await SeedAsync(Guid.NewGuid(), login);
        Seeded there = await SeedAsync(Guid.NewGuid(), login);
        Seeded bystander = await SeedAsync(here.Studio, Guid.NewGuid());

        await EraseAsync(here);
        await using (AppDbContext db = fixture.CreateDbContext(here.Studio))
        {
            // The other person's list no longer has it on the next load; the rows wait for the grace period.
            (await db.Conversations.AnyAsync(c => c.Id == here.Conversation)).Should().BeFalse();
            (await db.Conversations.IgnoreQueryFilters().CountAsync(c => c.Id == here.Conversation || c.Id == there.Conversation)).Should().Be(2);
        }

        ListLogger<RetentionPurgeJob> logger = new();
        await RunJobAsync(DateTimeOffset.UtcNow.AddDays(31), logger);

        await using AppDbContext after = fixture.CreateDbContext(here.Studio);
        (await after.Conversations.IgnoreQueryFilters().AnyAsync(c => c.Id == here.Conversation || c.Id == there.Conversation)).Should().BeFalse();
        (await after.ChatMessages.IgnoreQueryFilters().AnyAsync(m => m.ConversationId == here.Conversation || m.ConversationId == there.Conversation)).Should().BeFalse();
        (await after.ChatMessages.CountAsync(m => m.ConversationId == bystander.Conversation)).Should().Be(3);
        logger.Messages(LogLevel.Information).Should().ContainSingle(m => m.StartsWith("RetentionPurgeJob finished"))
            .Which.Should().Contain("conversations: soft-deleted ").And.NotContain(Marker);
    }

    [Fact]
    public async Task ACancelledRequest_LeavesEverythingAsItWas_UnreadCountsIncluded()
    {
        Guid login = Guid.NewGuid();
        Seeded here = await SeedAsync(Guid.NewGuid(), login);
        Seeded there = await SeedAsync(Guid.NewGuid(), login);
        int unreadBefore = await UnreadAsync(here);
        unreadBefore.Should().Be(2, "the client wrote twice and the artist read neither");

        await EraseAsync(here);
        (await UnreadAsync(here)).Should().Be(0);
        await using (AppDbContext db = fixture.CreateDbContext(there.Studio))
            await new CancelDataErasureHandler(db, NoOpIdentity).Handle(new CancelDataErasureCommand(there.Client), default);

        (await UnreadAsync(here)).Should().Be(unreadBefore);
        foreach (Seeded s in new[] { here, there })
        {
            await using AppDbContext db = fixture.CreateDbContext(s.Studio);
            (await db.Conversations.AnyAsync(c => c.Id == s.Conversation)).Should().BeTrue();
            (await db.ChatMessages.CountAsync(m => m.ConversationId == s.Conversation)).Should().Be(3);
        }
    }

    [Theory]
    [InlineData(0, true)]   // exactly 30 days: still inside
    [InlineData(1, false)]  // a second more: gone
    public async Task ThePurge_KeepsAConversationForTheWholeGracePeriod_AndNoLonger(int secondsOver, bool kept)
    {
        Seeded s = await SeedAsync(Guid.NewGuid(), Guid.NewGuid());
        await using (AppDbContext db = fixture.CreateDbContext(s.Studio))
        {
            (await db.Conversations.SingleAsync(c => c.Id == s.Conversation)).DeletedAt = Now.UtcDateTime.AddDays(-30).AddSeconds(-secondsOver);
            await db.SaveChangesAsync();
        }

        await RunJobAsync(Now);

        await using AppDbContext after = fixture.CreateDbContext(s.Studio);
        (await after.Conversations.IgnoreQueryFilters().AnyAsync(c => c.Id == s.Conversation)).Should().Be(kept);
        (await after.ChatMessages.IgnoreQueryFilters().AnyAsync(m => m.ConversationId == s.Conversation)).Should().Be(kept);
    }

    // §5.4: accounts deleted before conversations were part of an erasure. The job had already emptied Client.UserId.
    [Fact]
    public async Task TheJob_PutsAwayConversationsOfAccountsItDeletedEarlier_AndOnlyThose()
    {
        Seeded live = await SeedAsync(Guid.NewGuid(), Guid.NewGuid());
        Seeded rowDeleted = await SeedAsync(Guid.NewGuid(), Guid.NewGuid());
        Seeded accountGone = await SeedAsync(Guid.NewGuid(), Guid.NewGuid());
        await using (AppDbContext db = fixture.CreateDbContext(rowDeleted.Studio))
        {
            (await db.Clients.SingleAsync(c => c.Id == rowDeleted.Client)).DeletedAt = DateTime.UtcNow;
            await db.SaveChangesAsync();
        }
        await using (AppDbContext db = fixture.CreateDbContext(accountGone.Studio))
        {
            (await db.Clients.SingleAsync(c => c.Id == accountGone.Client)).UserId = null;
            await db.SaveChangesAsync();
        }

        await RunJobAsync(Now);

        (await DeletedAtAsync(live)).Should().BeNull();
        (await DeletedAtAsync(rowDeleted)).Should().BeNull("a soft-deleted client row still says whose conversation it is");
        (await DeletedAtAsync(accountGone)).Should().Be(Now.UtcDateTime, "the grace period starts now");
        await using AppDbContext after = fixture.CreateDbContext(accountGone.Studio);
        (await after.ChatMessages.IgnoreQueryFilters().Where(m => m.ConversationId == accountGone.Conversation).ToListAsync())
            .Should().HaveCount(3).And.OnlyContain(m => m.DeletedAt == Now.UtcDateTime);

        await RunJobAsync(Now.AddDays(31));
        await using AppDbContext gone = fixture.CreateDbContext(accountGone.Studio);
        (await gone.Conversations.IgnoreQueryFilters().AnyAsync(c => c.Id == accountGone.Conversation)).Should().BeFalse();
        (await DeletedAtAsync(live)).Should().BeNull();
    }

    // The old conversation is hidden but still holds the pair's place in the unique index: without the refusal, "New
    // message" would try to add a second one and answer with a server error.
    [Fact]
    public async Task WritingToAClientWhoAskedToBeDeleted_IsRefusedWithTheReason_NotAServerError()
    {
        Seeded s = await SeedAsync(Guid.NewGuid(), Guid.NewGuid());
        await EraseAsync(s);
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        ICurrentUser owner = Substitute.For<ICurrentUser>();
        owner.UserId.Returns(s.ArtistLogin);
        owner.Role.Returns("owner");
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(s.Studio);

        Func<Task> act = () => new CreateConversationHandler(db, owner, tenant, NoOpIdentity)
            .Handle(new CreateConversationCommand(new CreateConversationRequest(s.Login)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>().WithMessage("This client asked to delete their account*");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private const string Marker = "marker-text-that-must-not-be-logged";

    private sealed record Seeded(Guid Studio, Guid Client, Guid Login, Guid ArtistLogin, Guid Conversation);

    private async Task EraseAsync(Seeded s)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        await new RequestDataErasureHandler(db, NoOpIdentity, FakeStorage.Create(), NullLogger<RequestDataErasureHandler>.Instance)
            .Handle(new RequestDataErasureCommand(s.Client), default);
    }

    private async Task RunJobAsync(DateTimeOffset now, ILogger<RetentionPurgeJob>? logger = null)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.NewGuid());
        RetentionOptions opts = new() { ConsentForms = 100_000, BodyMaps = 100_000, IntakeForms = 100_000, GracePeriodBeforeHardPurge = 30 };
        await new RetentionPurgeJob(db, FakeStorage.Create(), NoOpIdentity, Options.Create(opts),
            logger ?? NullLogger<RetentionPurgeJob>.Instance, new TestClock(now)).RunAsync();
    }

    private async Task<int> UnreadAsync(Seeded s)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        ICurrentUser artist = Substitute.For<ICurrentUser>();
        artist.UserId.Returns(s.ArtistLogin);
        return await new GetUnreadMessageCountHandler(db, artist).Handle(new GetUnreadMessageCountQuery(), default);
    }

    private async Task<DateTime?> DeletedAtAsync(Seeded s)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.Studio);
        return (await db.Conversations.IgnoreQueryFilters().SingleAsync(c => c.Id == s.Conversation)).DeletedAt;
    }

    /// <summary>A client and an artist of one studio; the client wrote twice and the artist once.</summary>
    private async Task<Seeded> SeedAsync(Guid studio, Guid login)
    {
        await using AppDbContext db = fixture.CreateDbContext(studio);
        Guid artistLogin = Guid.NewGuid();
        Client client = new() { StudioId = studio, UserId = login, FirstName = "Test", LastName = "Client", Email = $"{Guid.NewGuid()}@test.com" };
        db.Clients.Add(client);
        db.Artists.Add(new Artist { StudioId = studio, UserId = artistLogin, FirstName = "Art", LastName = "Ist", Email = $"{Guid.NewGuid()}@test.com" });
        Conversation conversation = Conversation.Create(studio, login, "client", artistLogin, "artist");
        db.Conversations.Add(conversation);
        db.ChatMessages.AddRange(
            ChatMessage.Create(studio, conversation.Id, login, "client", $"Hello {Marker}"),
            ChatMessage.Create(studio, conversation.Id, artistLogin, "artist", $"Hi {Marker}"),
            ChatMessage.Create(studio, conversation.Id, login, "client", $"See you {Marker}"));
        conversation.RecordLastMessage(login, $"See you {Marker}", null);
        await db.SaveChangesAsync();
        return new Seeded(studio, client.Id, login, artistLogin, conversation.Id);
    }
}
