using System.Data.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using NSubstitute;
using Pena_e_Arte.Application.Messaging.Queries;
using Pena_e_Arte.Application.SavedReplies.Commands;
using Pena_e_Arte.Application.SavedReplies.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Application;

/// <summary>MESSAGES-REST step 3 on a real MySQL: the panel's SQL and its number of queries, and the studio filter of both.</summary>
[Collection("Database")]
public class ConversationClientAndSavedRepliesIntegrationTests(DatabaseFixture fixture)
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ThePanel_TakesFourQueriesAtMost_AndShowsTheConsentFormToTheClientsOwnArtist(bool ownClient)
    {
        Seeded s = await SeedAsync(ownClient);
        CommandCounter counter = new();

        ConversationClientResponse panel = await PanelAsync(s, counter);

        counter.Count.Should().BeLessThanOrEqualTo(4);
        panel.FirstName.Should().Be("Ana");
        panel.NextAppointment!.Id.Should().Be(s.NextAppointment, "the nearest one that hasn't ended");
        panel.NextAppointment.Currency.Should().Be("ALL");
        panel.NextAppointment.ConsentState.Should().Be(ownClient ? "Signed" : null);
        panel.NextAppointment.ConsentFormId.Should().Be(ownClient ? s.ConsentForm : null);
        panel.LatestDesign.Should().Be(ownClient
            ? new ConversationClientDesignResponse(s.Design, "Peony", "Draft", "Artist")
            : null);
    }

    [Fact]
    public async Task SavedReplies_StayInTheirStudio()
    {
        Guid studioA = Guid.NewGuid(), studioB = Guid.NewGuid(), me = Guid.NewGuid();
        SavedReplyResponse a = await SaveAsync(studioA, me, "Studio A's price list");
        await SaveAsync(studioB, me, "Studio B's price list");

        await using AppDbContext db = fixture.CreateDbContext(studioB);
        List<SavedReplyResponse> seen = await new GetSavedRepliesHandler(db, User(me, "owner")).Handle(new GetSavedRepliesQuery(), default);

        seen.Should().ContainSingle().Which.Title.Should().Be("Studio B's price list");
        await FluentActions.Awaiting(() => new DeleteSavedReplyHandler(db, User(me, "owner"), TimeProvider.System)
            .Handle(new DeleteSavedReplyCommand(a.Id), default)).Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task ADeletedReply_IsGoneFromTheList_AndMakesRoom()
    {
        Guid studio = Guid.NewGuid(), me = Guid.NewGuid();
        await using (AppDbContext db = fixture.CreateDbContext(studio))
        {
            db.SavedReplies.AddRange(Enumerable.Range(1, SavedReply.MaxPerStudio).Select(i => new SavedReply
            {
                StudioId = studio,
                Title = $"Reply {i}",
                Body = "Text",
                CreatedByUserId = me,
            }));
            await db.SaveChangesAsync();
        }
        await FluentActions.Awaiting(() => SaveAsync(studio, me, "One more")).Should().ThrowAsync<ConflictException>();

        await using (AppDbContext db = fixture.CreateDbContext(studio))
        {
            Guid first = (await db.SavedReplies.FirstAsync()).Id;
            await new DeleteSavedReplyHandler(db, User(me, "artist"), TimeProvider.System).Handle(new DeleteSavedReplyCommand(first), default);
        }

        (await SaveAsync(studio, me, "One more")).Title.Should().Be("One more");
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private sealed record Seeded(Guid Studio, Guid ArtistUser, Guid Conversation, Guid NextAppointment, Guid ConsentForm, Guid Design);

    private static ICurrentUser User(Guid id, string role)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.UserId.Returns(id);
        user.Role.Returns(role);
        return user;
    }

    private async Task<SavedReplyResponse> SaveAsync(Guid studio, Guid who, string title)
    {
        await using AppDbContext db = fixture.CreateDbContext(studio);
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(studio);
        return await new CreateSavedReplyHandler(db, tenant, User(who, "artist"), TimeProvider.System)
            .Handle(new CreateSavedReplyCommand(new SaveReplyRequest(title, "Text")), default);
    }

    private async Task<ConversationClientResponse> PanelAsync(Seeded s, CommandCounter counter)
    {
        CurrentTenantService tenant = new();
        tenant.SetTenant(s.Studio);
        await using AppDbContext db = new(
            new DbContextOptionsBuilder<AppDbContext>().UseTestMySql(fixture.ConnectionString).AddInterceptors(counter).Options, tenant);
        return await new GetConversationClientHandler(db, User(s.ArtistUser, "artist"), TimeProvider.System)
            .Handle(new GetConversationClientQuery(s.Conversation), default);
    }

    private async Task<Seeded> SeedAsync(bool ownClient)
    {
        Studio studio = new() { Name = "Demo", Slug = $"demo-{Guid.NewGuid():N}", Currency = "ALL" };
        await using AppDbContext db = fixture.CreateDbContext(studio.Id);
        Artist me = new() { StudioId = studio.Id, UserId = Guid.NewGuid(), FirstName = "Bora", LastName = "Demo", Email = $"{Guid.NewGuid():N}@example.test" };
        Artist colleague = new() { StudioId = studio.Id, UserId = Guid.NewGuid(), FirstName = "Dritan", LastName = "Demo", Email = $"{Guid.NewGuid():N}@example.test" };
        Client client = new() { StudioId = studio.Id, UserId = Guid.NewGuid(), FirstName = "Ana", LastName = "Demo", Email = $"{Guid.NewGuid():N}@example.test" };
        Artist theirs = ownClient ? me : colleague;
        Appointment Book(int days, AppointmentStatus status = AppointmentStatus.Confirmed)
        {
            DateTime start = DateTime.UtcNow.AddDays(days);
            Appointment a = new()
            {
                StudioId = studio.Id,
                ClientId = client.Id,
                ArtistId = theirs.Id,
                Status = status,
                Date = start,
                EndDate = start.AddHours(1),
                DurationMinutes = 60,
            };
            db.Appointments.Add(a);
            return a;
        }
        Book(-3);
        Book(1, AppointmentStatus.Cancelled);
        Book(9);
        Appointment next = Book(2);
        ConsentForm form = new() { StudioId = studio.Id, ClientId = client.Id, AppointmentId = next.Id, SignedAt = DateTime.UtcNow };
        Design design = new() { StudioId = studio.Id, ClientId = client.Id, ArtistId = theirs.Id, Title = "Peony" };
        Conversation conversation = Conversation.Create(studio.Id, client.UserId!.Value, "client", me.UserId!.Value, "artist");
        db.AddRange(studio, me, colleague, client, form, design, conversation);
        await db.SaveChangesAsync();
        return new Seeded(studio.Id, me.UserId.Value, conversation.Id, next.Id, form.Id, design.Id);
    }

    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int Count;

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Count);
            return ValueTask.FromResult(result);
        }
    }
}
