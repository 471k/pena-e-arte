using System.Data;
using System.Data.Common;
using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Storage;
using NSubstitute;
using Pena_e_Arte.Application.Appointments.Queries;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Common.Behaviors;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Application.Studios.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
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
            unmarked = await new GetPublicStudioHandler(db, TimeProvider.System).Handle(new GetPublicStudioQuery(studio.Slug), default);
        }

        OpenCounter markedOpens = new();
        PublicStudioResponse? marked;
        await using (AppDbContext db = CreateCountingContext(markedOpens))
        {
            OneConnectionBehavior<GetPublicStudioQuery, PublicStudioResponse?> behavior = new(new AppDbConnectionScope(db));
            GetPublicStudioQuery query = new(studio.Slug);
            marked = await behavior.Handle(query, ct => new GetPublicStudioHandler(db, TimeProvider.System).Handle(query, ct), default);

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

    // ── Widened list (10 Dec): each marked handler, same response, one opened connection ──────────
    // The unmarked counts are what EF opens without the behaviour today, pinned so the PR's numbers stay reproducible.

    [Fact]
    public async Task MarkedOwnerExceptions_SameResult_OnOneOpenedConnection()
    {
        Guid studioId = await SeedBookableStudio(withOwnerExceptions: true);
        FixedClock clock = new(DateTimeOffset.UtcNow);

        Measured<OwnerExceptionsResponse> run = await RunWithAndWithoutTheBehaviour(
            new GetOwnerExceptionsQuery(), studioId,
            (db, tenant) => new GetOwnerExceptionsHandler(db, tenant, clock));

        run.Marked.Groups.Should().NotBeEmpty();
        run.Marked.Should().BeEquivalentTo(run.Unmarked);
        run.UnmarkedOpens.Should().Be(10);
        run.MarkedOpens.Should().Be(1);
    }

    [Fact]
    public async Task MarkedPublicAvailableSlots_SameResult_OnOneOpenedConnection()
    {
        Guid studioId = await SeedBookableStudio(withOwnerExceptions: false);
        string slug = await SlugOf(studioId);
        DateOnly day = DateOnly.FromDateTime(DateTime.UtcNow.Date.AddDays(8));

        Measured<AvailableSlotsResult> run = await RunWithAndWithoutTheBehaviour(
            new GetPublicAvailableSlotsQuery(slug, null, day, day, 60), Guid.Empty,
            (db, tenant) => new GetPublicAvailableSlotsHandler(db, TimeProvider.System, tenant, Substitute.For<IPaymentProvider>()));

        run.Marked.Days.Should().ContainSingle().Which.Starts.Should().NotBeEmpty();
        run.Marked.Should().BeEquivalentTo(run.Unmarked);
        run.UnmarkedOpens.Should().Be(9, "studio, timezone, step, closures, hours, artists, schedules, time off, booked");
        run.MarkedOpens.Should().Be(1);
    }

    [Fact]
    public async Task MarkedPublicSlotCheck_AnyArtist_SameResult_OnOneOpenedConnection()
    {
        Guid studioId = await SeedBookableStudio(withOwnerExceptions: false);
        string slug = await SlugOf(studioId);
        DateTime start = DateTime.UtcNow.Date.AddDays(8).AddHours(10);

        Measured<SlotAvailabilityResult> run = await RunWithAndWithoutTheBehaviour(
            new CheckPublicSlotAvailabilityQuery(slug, null, start, 60), Guid.Empty,
            (db, _) => new CheckPublicSlotAvailabilityHandler(db));

        run.Marked.Available.Should().BeTrue();
        run.Marked.Should().BeEquivalentTo(run.Unmarked);
        run.UnmarkedOpens.Should().Be(8, "the studio, then seven reads for the any-artist check");
        run.MarkedOpens.Should().Be(1);
    }

    [Fact]
    public async Task MarkedMyStudio_SameResult_OnOneOpenedConnection()
    {
        Guid studioId = await SeedBookableStudio(withOwnerExceptions: false);

        Measured<StudioResponse> run = await RunWithAndWithoutTheBehaviour(
            new GetMyStudioQuery(), studioId,
            (db, tenant) => new GetMyStudioHandler(db, tenant));

        run.Marked.Id.Should().Be(studioId);
        run.Marked.Should().BeEquivalentTo(run.Unmarked);
        run.UnmarkedOpens.Should().Be(5, "the studio, then the currency lock's four checks when nothing locks it");
        run.MarkedOpens.Should().Be(1);
    }

    private sealed record Measured<TResponse>(TResponse Unmarked, int UnmarkedOpens, TResponse Marked, int MarkedOpens);

    /// <summary>
    /// Runs the handler once on its own and once inside <see cref="OneConnectionBehavior{TRequest, TResponse}"/>, each
    /// on a fresh context that counts opened connections, and checks the behaviour leaves the connection closed.
    /// </summary>
    private async Task<Measured<TResponse>> RunWithAndWithoutTheBehaviour<TRequest, TResponse>(
        TRequest request,
        Guid tenantId,
        Func<AppDbContext, CurrentTenantService, IRequestHandler<TRequest, TResponse>> createHandler)
        where TRequest : IRequest<TResponse>
    {
        request.Should().BeAssignableTo<IHoldsOneConnection>();

        OpenCounter unmarkedOpens = new();
        TResponse unmarked;
        CurrentTenantService unmarkedTenant = TenantFor(tenantId);
        await using (AppDbContext db = CreateCountingContext(unmarkedOpens, unmarkedTenant))
        {
            unmarked = await createHandler(db, unmarkedTenant).Handle(request, default);
        }

        OpenCounter markedOpens = new();
        TResponse marked;
        CurrentTenantService markedTenant = TenantFor(tenantId);
        await using (AppDbContext db = CreateCountingContext(markedOpens, markedTenant))
        {
            OneConnectionBehavior<TRequest, TResponse> behavior = new(new AppDbConnectionScope(db));
            marked = await behavior.Handle(request, ct => createHandler(db, markedTenant).Handle(request, ct), default);

            db.Database.GetDbConnection().State.Should().Be(ConnectionState.Closed, "the behaviour must not leave the connection open");
        }

        return new Measured<TResponse>(unmarked, unmarkedOpens.Count, marked, markedOpens.Count);
    }

    private static CurrentTenantService TenantFor(Guid tenantId)
    {
        CurrentTenantService tenant = new();
        if (tenantId != Guid.Empty) tenant.SetTenant(tenantId);
        return tenant;
    }

    private async Task<string> SlugOf(Guid studioId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.Studios.Where(s => s.Id == studioId).Select(s => s.Slug).SingleAsync();
    }

    /// <summary>
    /// A published studio with one artist open all day every day. With <paramref name="withOwnerExceptions"/>, also an
    /// unassigned request, a cash promise and a confirmed booking with an unpaid deposit, so every owner-home group runs.
    /// </summary>
    private async Task<Guid> SeedBookableStudio(bool withOwnerExceptions)
    {
        Guid studioId = Guid.NewGuid();
        await using AppDbContext seed = fixture.CreateDbContext(studioId);
        seed.Studios.Add(new Studio
        {
            Id = studioId,
            Name = "One Connection Booking",
            Slug = "one-conn-" + Guid.NewGuid().ToString("N")[..8],
            City = "Tirana",
            CountryCode = "AL",
            Currency = "EUR",
            IsActive = true,
            IsPublished = true,
        });
        Artist artist = new()
        {
            StudioId = studioId,
            FirstName = "Ana",
            LastName = "Doe",
            Email = $"one-conn-{Guid.NewGuid():N}@test.com",
            IsActive = true,
        };
        seed.Artists.Add(artist);
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            seed.ArtistSchedules.Add(new ArtistSchedule
            {
                StudioId = studioId,
                ArtistId = artist.Id,
                DayOfWeek = day,
                StartTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromHours(23).Add(TimeSpan.FromMinutes(59)),
                IsAvailable = true,
            });
            seed.StudioHours.Add(new StudioHours
            {
                StudioId = studioId,
                DayOfWeek = day,
                StartTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromHours(23).Add(TimeSpan.FromMinutes(59)),
                IsOpen = true,
            });
        }
        await seed.SaveChangesAsync();

        if (!withOwnerExceptions) return studioId;

        Client client = new() { StudioId = studioId, FirstName = "C", LastName = "D", Email = $"{Guid.NewGuid():N}@c.test" };
        seed.Clients.Add(client);
        await seed.SaveChangesAsync();

        Appointment Add(int daysOut, Guid? artistId, AppointmentStatus status, DepositStatus deposit)
        {
            DateTime start = DateTime.UtcNow.Date.AddDays(daysOut).AddHours(12);
            Appointment appointment = new()
            {
                StudioId = studioId,
                ClientId = client.Id,
                ArtistId = artistId,
                Date = start,
                EndDate = start.AddHours(2),
                DurationMinutes = 120,
                Status = status,
                DepositStatus = deposit,
                DepositAmount = 50m,
            };
            seed.Appointments.Add(appointment);
            return appointment;
        }

        Add(20, null, AppointmentStatus.Pending, DepositStatus.Paid);
        Appointment cash = Add(20, artist.Id, AppointmentStatus.Confirmed, DepositStatus.Pending);
        seed.Payments.Add(new Payment
        {
            StudioId = studioId,
            AppointmentId = cash.Id,
            ClientId = client.Id,
            Amount = 50m,
            Status = PaymentStatus.CashPending,
            Method = ClientPaymentMethod.Cash,
            Currency = "EUR",
        });
        Add(2, artist.Id, AppointmentStatus.Confirmed, DepositStatus.Pending);
        await seed.SaveChangesAsync();
        return studioId;
    }

    private sealed class FixedClock(DateTimeOffset now) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => now;
    }

    private AppDbContext CreateCountingContext(OpenCounter counter, CurrentTenantService? tenant = null)
    {
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseTestMySql(fixture.ConnectionString)
            .AddInterceptors(counter)
            .Options;
        return new AppDbContext(options, tenant ?? new CurrentTenantService());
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
