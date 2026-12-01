using System.Data;
using System.Data.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Application;

/// <summary>
/// OneConnectionBehavior + AppDbConnectionScope against real MySQL: a marked handler's queries share one opened
/// connection, the result is the same as without the behaviour, and the connection is closed again afterwards, so a
/// leak fails here rather than as pool exhaustion later. Only the connection's lifetime may change.
/// </summary>
[Collection("Database")]
public class OneConnectionPerHandlerIntegrationTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task Scope_OpensAClosedConnection_AndClosesItOnDispose()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        AppDbConnectionScope scope = new(db);

        await using (await scope.HoldOpenAsync(default))
        {
            db.Database.GetDbConnection().State.Should().Be(ConnectionState.Open);
            await db.Studios.CountAsync();
            db.Database.GetDbConnection().State.Should().Be(ConnectionState.Open, "EF must not close a held connection after a query");
        }

        db.Database.GetDbConnection().State.Should().Be(ConnectionState.Closed);
    }

    [Fact]
    public async Task Scope_LeavesAConnectionItDidNotOpen_OpenAfterwards()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await db.Database.OpenConnectionAsync();
        AppDbConnectionScope scope = new(db);

        await using (await scope.HoldOpenAsync(default))
        {
            await db.Studios.CountAsync();
        }

        db.Database.GetDbConnection().State.Should().Be(ConnectionState.Open);
        await db.Database.CloseConnectionAsync();
    }

    [Fact]
    public async Task Scope_DoesNotDisturbAnOpenTransaction()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync();
        AppDbConnectionScope scope = new(db);

        await using (await scope.HoldOpenAsync(default))
        {
            await db.Studios.CountAsync();
        }

        db.Database.CurrentTransaction.Should().BeSameAs(transaction);
        db.Database.GetDbConnection().State.Should().Be(ConnectionState.Open);
        await transaction.CommitAsync();
    }

    [Fact]
    public async Task MarkedPublicStudio_SameResult_OnOneOpenedConnection_ClosedAfterwards()
    {
        Studio studio = await SeedStudioWithArtist();

        OpenCounter unmarkedOpens = new();
        PublicStudioResponse? unmarked;
        await using (AppDbContext db = CreateCountingContext(unmarkedOpens))
        {
            unmarked = await new GetPublicStudioHandler(db).Handle(new GetPublicStudioQuery(studio.Slug), default);
        }

        OpenCounter markedOpens = new();
        PublicStudioResponse? marked;
        await using (AppDbContext db = CreateCountingContext(markedOpens))
        {
            OneConnectionBehavior<GetPublicStudioQuery, PublicStudioResponse?> behavior = new(new AppDbConnectionScope(db));
            GetPublicStudioQuery query = new(studio.Slug);
            marked = await behavior.Handle(query, ct => new GetPublicStudioHandler(db).Handle(query, ct), default);

            db.Database.GetDbConnection().State.Should().Be(ConnectionState.Closed, "the behaviour must not leave the connection open");
        }

        marked.Should().NotBeNull();
        marked.Should().BeEquivalentTo(unmarked);
        unmarkedOpens.Count.Should().BeGreaterThanOrEqualTo(5, "without the behaviour EF opens once per query");
        markedOpens.Count.Should().Be(1, "every query in the marked handler shares one opened connection");
    }

    [Fact]
    public async Task MarkedRequest_HandlerThrowsAfterAQuery_ConnectionIsClosedAnyway()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        OneConnectionBehavior<GetPublicStudioQuery, PublicStudioResponse?> behavior = new(new AppDbConnectionScope(db));

        Func<Task> act = () => behavior.Handle(new GetPublicStudioQuery("x"), async ct =>
        {
            await db.Studios.CountAsync(ct);
            throw new InvalidOperationException("handler failed");
        }, default);

        await act.Should().ThrowAsync<InvalidOperationException>();
        db.Database.GetDbConnection().State.Should().Be(ConnectionState.Closed);
    }

    private AppDbContext CreateCountingContext(OpenCounter counter)
    {
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseMySql(fixture.ConnectionString, DatabaseServerVersion.MySql)
            .AddInterceptors(counter)
            .Options;
        return new AppDbContext(options, new CurrentTenantService());
    }

    private async Task<Studio> SeedStudioWithArtist()
    {
        await using AppDbContext seed = fixture.CreateDbContext(Guid.Empty);
        Studio studio = new()
        {
            Name = "One Connection Studio",
            Slug = "one-conn-" + Guid.NewGuid().ToString("N")[..8],
            City = "Tiranë",
            IsActive = true,
        };
        seed.Studios.Add(studio);
        await seed.SaveChangesAsync();

        Artist artist = new()
        {
            StudioId = studio.Id,
            FirstName = "Ana",
            LastName = "Doe",
            Email = $"one-conn-{Guid.NewGuid():N}@test.com",
        };
        artist.SetSlug("one-conn-" + Guid.NewGuid().ToString("N")[..8]);
        seed.Artists.Add(artist);
        await seed.SaveChangesAsync();
        return studio;
    }

    private sealed class OpenCounter : DbConnectionInterceptor
    {
        public int Count { get; private set; }

        public override Task ConnectionOpenedAsync(DbConnection connection, ConnectionEndEventData eventData, CancellationToken cancellationToken = default)
        {
            Count++;
            return Task.CompletedTask;
        }

        public override void ConnectionOpened(DbConnection connection, ConnectionEndEventData eventData) => Count++;
    }
}
