using System.Data.Common;
using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Pena_e_Arte.Application.Appointments.Queries;
using Pena_e_Arte.Application.Studios.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Application;

/// <summary>
/// E05a against real MySQL: the owner's exceptions cost a fixed number of SQL statements however many
/// exceptions there are (no N+1, no query per group item), they stay inside the caller's studio, and
/// setup readiness reads its facts in one statement with the tenant filters applied.
/// </summary>
[Collection("Database")]
public class OwnerDashboardIntegrationTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task TheExceptionsQueryCount_DoesNotScaleWithTheNumberOfExceptions()
    {
        Seeded few = await Seed(perGroup: 1);
        Seeded many = await Seed(perGroup: 12);

        (int forFew, OwnerExceptionsResponse fewResult) = await CountExceptionQueries(few);
        (int forMany, OwnerExceptionsResponse manyResult) = await CountExceptionQueries(many);

        // Measured 10 Nov 2026: 10 statements (count + items for unassigned, awaiting and cash = 6; the
        // window rows; the readiness facts; the shown unpaid deposits' payments; the studio currency).
        forFew.Should().Be(10, "the cost is pinned so a new per-item query shows up here");
        forMany.Should().Be(forFew, "every group is a count plus one bounded read, never a query per item");

        fewResult.Groups.Select(g => g.Kind).Should().BeEquivalentTo(OwnerExceptionKinds.All);
        fewResult.Groups.Should().OnlyContain(g => g.Total == 1);
        manyResult.Groups.Should().OnlyContain(g => g.Total == 12 && g.Items.Count == 10);
    }

    [Fact]
    public async Task Exceptions_StayInsideTheCallersStudio()
    {
        Seeded mine = await Seed(perGroup: 2);
        await Seed(perGroup: 3); // another studio's exceptions

        (_, OwnerExceptionsResponse result) = await CountExceptionQueries(mine);

        result.Groups.Should().OnlyContain(g => g.Total == 2);
        result.Groups.SelectMany(g => g.Items).Select(i => i.AppointmentId)
            .Should().OnlyContain(id => mine.AppointmentIds.Contains(id));
    }

    [Fact]
    public async Task SetupReadiness_SeededHoursAreUnreviewed_AndOtherStudiosRowsDontCount()
    {
        Guid bare = await BareStudio(withHours: true);
        // Another studio that has artists, one of them with a working day, a deposit rule and an active service.
        Seeded other = await Seed(perGroup: 1);
        await AddWorkingArtist(other.StudioId);

        await using AppDbContext db = fixture.CreateDbContext(bare);
        SetupReadinessResponse r = await new GetSetupReadinessHandler(db, Tenant(bare)).Handle(new GetSetupReadinessQuery(), default);

        r.Areas.Select(a => (a.Area, a.State)).Should().Equal(
            ("Artists", "NotConfigured"), ("Services", "NotConfigured"), ("PortfolioPhotos", "NotConfigured"), ("CoverPhoto", "NotConfigured"),
            ("Description", "NotConfigured"), ("Logo", "NotConfigured"), ("BookingPage", "NotConfigured"), ("DepositRules", "NotConfigured"),
            ("Hours", "DefaultUnreviewed"), ("PayModel", "DefaultUnreviewed"), ("Contact", "NotConfigured"));
        r.Areas.Single(a => a.Area == "Artists").Detail.Should().BeNull();
    }

    // STUDIO-ARTIST-BOOK (23 Dec 2026), against the real filters: an artist counts once clients can book them.
    [Fact]
    public async Task SetupReadiness_Artists_NeedsAWorkingDay_AndSaysWhenOnlyThatIsMissing()
    {
        Guid bare = await BareStudio(withHours: true);

        async Task<(string State, string? Detail)> ArtistsState()
        {
            await using AppDbContext db = fixture.CreateDbContext(bare);
            SetupReadinessResponse r = await new GetSetupReadinessHandler(db, Tenant(bare)).Handle(new GetSetupReadinessQuery(), default);
            SetupAreaResponse area = r.Areas.Single(a => a.Area == "Artists");
            return (area.State, area.Detail);
        }

        await AddArtistWithPhotos(bare, 0);
        (await ArtistsState()).Should().Be(("NotConfigured", "NoWorkingHours"));

        await AddWorkingArtist(bare);
        (await ArtistsState()).Should().Be(("Reviewed", null));
    }

    private async Task AddWorkingArtist(Guid studioId)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        Artist artist = new() { StudioId = studioId, UserId = Guid.NewGuid(), FirstName = "W", LastName = "H", Email = $"{Guid.NewGuid():N}@a.test" };
        ctx.Artists.Add(artist);
        ctx.ArtistSchedules.Add(new ArtistSchedule
        {
            StudioId = studioId,
            ArtistId = artist.Id,
            DayOfWeek = DayOfWeek.Monday,
            StartTime = new TimeSpan(9, 0, 0),
            EndTime = new TimeSpan(18, 0, 0),
            IsAvailable = true,
        });
        await ctx.SaveChangesAsync();
    }

    // STUDIO-PAGE (22 Dec 2026), against the real tenant and soft-delete filters: a photo counts when it is this
    // studio's, isn't deleted, and its artist isn't deleted and has a public page.
    [Fact]
    public async Task SetupReadiness_PortfolioPhotos_CountsOnlyPhotosThePublicPageCanShow()
    {
        Guid bare = await BareStudio(withHours: true);
        Guid other = await BareStudio(withHours: true);
        await AddArtistWithPhotos(other, 9);
        await AddArtistWithPhotos(bare, 9, artistDeleted: true);
        await AddArtistWithPhotos(bare, 9, withPage: false);
        await AddArtistWithPhotos(bare, 9, photosDeleted: true);
        await AddArtistWithPhotos(bare, 5);

        async Task<string> PhotosState()
        {
            await using AppDbContext db = fixture.CreateDbContext(bare);
            SetupReadinessResponse r = await new GetSetupReadinessHandler(db, Tenant(bare)).Handle(new GetSetupReadinessQuery(), default);
            return r.Areas.Single(a => a.Area == "PortfolioPhotos").State;
        }

        (await PhotosState()).Should().Be("NotConfigured", "only 5 of them are on the page");
        await AddArtistWithPhotos(bare, 1);
        (await PhotosState()).Should().Be("Reviewed", "6, from two artists");
    }

    private async Task AddArtistWithPhotos(Guid studioId, int photos, bool artistDeleted = false, bool withPage = true, bool photosDeleted = false)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        Artist artist = new()
        {
            StudioId = studioId,
            UserId = Guid.NewGuid(),
            FirstName = "P",
            LastName = "Q",
            Email = $"{Guid.NewGuid():N}@a.test",
            DeletedAt = artistDeleted ? DateTime.UtcNow : null,
        };
        if (withPage) artist.SetSlug("p-" + artist.Id.ToString("N")[..12]);
        ctx.Artists.Add(artist);
        await ctx.SaveChangesAsync();
        for (int i = 0; i < photos; i++)
        {
            ctx.PortfolioImages.Add(new PortfolioImage
            {
                StudioId = studioId,
                ArtistId = artist.Id,
                ImageUrl = $"{artist.Id:N}-{i}.jpg",
                DeletedAt = photosDeleted ? DateTime.UtcNow : null,
            });
        }
        await ctx.SaveChangesAsync();
    }

    // C04 (22 Nov 2026), against real MySQL and the real tenant filter: only this studio's ACTIVE services count.
    [Fact]
    public async Task SetupReadiness_Services_CountsOnlyThisStudiosActiveServices()
    {
        Guid bare = await BareStudio(withHours: false);
        await Seed(perGroup: 1); // another studio, with an active service of its own
        await using (AppDbContext ctx = fixture.CreateDbContext(bare))
        {
            ctx.Services.Add(new Service { StudioId = bare, Name = "Retired flash day", DurationMinutes = 60, IsActive = false });
            await ctx.SaveChangesAsync();
        }

        async Task<string> ServicesState()
        {
            await using AppDbContext db = fixture.CreateDbContext(bare);
            SetupReadinessResponse r = await new GetSetupReadinessHandler(db, Tenant(bare)).Handle(new GetSetupReadinessQuery(), default);
            return r.Areas.Single(a => a.Area == "Services").State;
        }

        (await ServicesState()).Should().Be("NotConfigured", "an inactive service is offered to nobody, and another studio's active one isn't ours");

        await using (AppDbContext ctx = fixture.CreateDbContext(bare))
        {
            ctx.Services.Add(new Service { StudioId = bare, Name = "Large colour session", DurationMinutes = 240, IsActive = true });
            await ctx.SaveChangesAsync();
        }
        (await ServicesState()).Should().Be("Reviewed");
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private static CurrentTenantService Tenant(Guid studioId)
    {
        CurrentTenantService tenant = new();
        tenant.SetTenant(studioId);
        return tenant;
    }

    private async Task<(int Count, OwnerExceptionsResponse Result)> CountExceptionQueries(Seeded s)
    {
        CommandCounter counter = new();
        DbContextOptions<AppDbContext> options = new DbContextOptionsBuilder<AppDbContext>()
            .UseTestMySql(fixture.ConnectionString)
            .AddInterceptors(counter)
            .Options;
        CurrentTenantService tenant = Tenant(s.StudioId);
        await using AppDbContext db = new(options, tenant);

        OwnerExceptionsResponse result = await new GetOwnerExceptionsHandler(db, tenant, TimeProvider.System)
            .Handle(new GetOwnerExceptionsQuery(), default);
        return (counter.Count, result);
    }

    private sealed record Seeded(Guid StudioId, HashSet<Guid> AppointmentIds);

    private async Task<Guid> BareStudio(bool withHours)
    {
        Guid studioId = Guid.NewGuid();
        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        ctx.Studios.Add(new Studio { Id = studioId, Name = "Bare", Slug = studioId.ToString("N")[..8], CountryCode = "AL", Currency = "ALL" });
        if (withHours)
            ctx.StudioHours.Add(new StudioHours { StudioId = studioId, DayOfWeek = DayOfWeek.Monday, StartTime = new TimeSpan(9, 0, 0), EndTime = new TimeSpan(18, 0, 0) });
        await ctx.SaveChangesAsync();
        return studioId;
    }

    /// <summary><paramref name="perGroup"/> items in every one of the five groups.</summary>
    private async Task<Seeded> Seed(int perGroup)
    {
        Guid studioId = Guid.NewGuid();
        await using AppDbContext ctx = fixture.CreateDbContext(studioId);
        ctx.Studios.Add(new Studio { Id = studioId, Name = "Busy", Slug = studioId.ToString("N")[..8], CountryCode = "PT", Currency = "EUR" });
        Artist artist = new() { StudioId = studioId, FirstName = "A", LastName = "B", Email = $"{Guid.NewGuid():N}@a.test", IsActive = true };
        Client client = new() { StudioId = studioId, FirstName = "C", LastName = "D", Email = $"{Guid.NewGuid():N}@c.test" };
        Service needsConsent = new() { StudioId = studioId, Name = "Session", DurationMinutes = 120, IsActive = true, RequiresConsentForm = true };
        ctx.Artists.Add(artist);
        ctx.Clients.Add(client);
        ctx.Services.Add(needsConsent);
        ctx.DepositRules.Add(new DepositRule { StudioId = studioId, Name = "Std", AmountFixed = 50m, IsActive = true });
        ctx.Services.Add(new Service { StudioId = studioId, Name = "Session", DurationMinutes = 120, IsActive = true });
        await ctx.SaveChangesAsync();

        HashSet<Guid> ids = [];
        int minute = 0;
        Appointment Add(int daysOut, Guid? artistId, AppointmentStatus status, DepositStatus deposit, Guid? serviceId = null)
        {
            DateTime start = DateTime.UtcNow.AddDays(daysOut).AddMinutes(++minute * 3);
            Appointment a = new()
            {
                StudioId = studioId,
                ClientId = client.Id,
                ArtistId = artistId,
                ServiceId = serviceId,
                Date = start,
                EndDate = start.AddHours(2),
                DurationMinutes = 120,
                Status = status,
                DepositStatus = deposit,
                DepositAmount = 50m,
            };
            ctx.Appointments.Add(a);
            ids.Add(a.Id);
            return a;
        }

        for (int i = 0; i < perGroup; i++)
        {
            Add(20, null, AppointmentStatus.Pending, DepositStatus.Paid);                 // Unassigned
            Add(20, artist.Id, AppointmentStatus.Pending, DepositStatus.Paid);            // AwaitingConfirmation
            Appointment cash = Add(20, artist.Id, AppointmentStatus.Confirmed, DepositStatus.Pending); // CashToConfirm
            ctx.Payments.Add(new Payment
            {
                StudioId = studioId,
                AppointmentId = cash.Id,
                ClientId = client.Id,
                Amount = 50m,
                Status = PaymentStatus.CashPending,
                Method = ClientPaymentMethod.Cash,
                Currency = "EUR",
            });
            Add(2, artist.Id, AppointmentStatus.Confirmed, DepositStatus.Pending);        // UnpaidDeposit
            Add(3, artist.Id, AppointmentStatus.Confirmed, DepositStatus.Paid, needsConsent.Id); // Preparation
        }
        await ctx.SaveChangesAsync();

        return new Seeded(studioId, ids);
    }

    private sealed class CommandCounter : DbCommandInterceptor
    {
        public int Count;

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Interlocked.Increment(ref Count);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Count);
            return ValueTask.FromResult(result);
        }

        public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<object> result,
            CancellationToken cancellationToken = default)
        {
            Interlocked.Increment(ref Count);
            return ValueTask.FromResult(result);
        }
    }
}
