using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// MESSAGES-REST: its migrations against real MySQL with conversations already in the tables. Nothing old may change, and
/// the version still running during a rollout must keep writing: its INSERTs don't name the new columns.
/// </summary>
public sealed class MessagesMigrationTests : IAsyncLifetime
{
    private const string BeforeMessagesRest = "20261222041749_AddStudioLogoUrl";

    // Short prefix: Pomelo's migrations lock name must fit MySQL's 64-character limit.
    private readonly string _databaseName = $"msg_mig_{Guid.NewGuid():N}";
    private readonly Guid _studio = Guid.NewGuid();
    private readonly Guid _conversation = Guid.NewGuid();
    private readonly Guid _artist = Guid.NewGuid();
    private readonly Guid _client = Guid.NewGuid();
    private readonly DateTime _sent = new(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc);

    private AppDbContext CreateContext()
    {
        CurrentTenantService tenant = new();
        tenant.SetTenant(_studio);
        return new AppDbContext(new DbContextOptionsBuilder<AppDbContext>()
            .UseTestMySql($"Server=127.0.0.1;Port=3306;Database={_databaseName};User=root;Password=root;AllowPublicKeyRetrieval=true;SslMode=None;")
            .Options, tenant);
    }

    public async Task InitializeAsync()
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.GetService<IMigrator>().MigrateAsync(BeforeMessagesRest);
        await ctx.Database.ExecuteSqlRawAsync(
            "INSERT INTO conversations (Id, StudioId, ParticipantAUserId, ParticipantARole, ParticipantBUserId, ParticipantBRole, " +
            "LastMessageAt, LastMessagePreview, LastMessageSenderUserId, CreatedAt, UpdatedAt) " +
            "VALUES ({0}, {1}, {2}, 'artist', {3}, 'client', {4}, 'second', {3}, {4}, {4});",
            _conversation, _studio, _artist, _client, _sent);
        await SendAsTheOldVersion(ctx, "first");
        await SendAsTheOldVersion(ctx, "second");
    }

    public async Task DisposeAsync()
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.Database.EnsureDeletedAsync();
    }

    /// <summary>What the version before this run writes: none of the new columns.</summary>
    private Task SendAsTheOldVersion(AppDbContext ctx, string body) => ctx.Database.ExecuteSqlRawAsync(
        "INSERT INTO chat_messages (Id, StudioId, ConversationId, SenderUserId, SenderRole, Body, CreatedAt, UpdatedAt) " +
        "VALUES ({0}, {1}, {2}, {3}, 'client', {4}, {5}, {5});",
        Guid.NewGuid(), _studio, _conversation, _client, body, _sent);

    [Fact]
    public async Task OldMessages_AreUntouched_AndTheOldVersionKeepsWriting()
    {
        await using AppDbContext ctx = CreateContext();
        await ctx.Database.MigrateAsync();

        await SendAsTheOldVersion(ctx, "third, from a server that wasn't replaced yet");

        List<ChatMessage> messages = await ctx.ChatMessages.OrderBy(m => m.Body).ToListAsync();
        messages.Select(m => m.Body).Should().Equal("first", "second", "third, from a server that wasn't replaced yet");
        messages.Should().OnlyContain(m => m.ClientMessageId == null, "three messages of one sender without an id don't collide in the unique index");
        Conversation conversation = await ctx.Conversations.SingleAsync();
        conversation.LastMessagePreview.Should().Be("second");
        conversation.LastMessageAt.Should().Be(_sent);
        (await ctx.ConversationStates.AnyAsync()).Should().BeFalse("nothing is closed or marked by a migration");
        messages.Should().OnlyContain(m => m.PhotoCount == 0, "a message from before photos has none, also one the old version writes now");
        conversation.LastMessagePhotoCount.Should().Be(0);
    }
}
