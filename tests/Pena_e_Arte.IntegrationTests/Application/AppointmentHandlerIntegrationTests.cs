using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Appointments;
using Pena_e_Arte.Application.Appointments.Commands;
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

[Collection("Database")]
public class AppointmentHandlerIntegrationTests
{
    private readonly DatabaseFixture _fixture;
    private readonly ICurrentUser _user;
    private readonly ISlotLocker _locker;
    private readonly IJobScheduler _jobs;
    private readonly IRealtimeNotifier _realtime;
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly IPaymentProvider _stripe = Substitute.For<IPaymentProvider>();
    private readonly IPlanLimitService _planLimits = Substitute.For<IPlanLimitService>();

    public AppointmentHandlerIntegrationTests(DatabaseFixture fixture)
    {
        _fixture = fixture;
        _user = Substitute.For<ICurrentUser>();
        _locker = Substitute.For<ISlotLocker>();
        _jobs = Substitute.For<IJobScheduler>();
        _realtime = Substitute.For<IRealtimeNotifier>();

        _user.Role.Returns("artist");
        _locker.TryAcquireLockAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
               .Returns(true);
    }

    // ── CreateAppointment ────────────────────────────────────────────────────────

    [Fact]
    public async Task CreateAppointment_WithValidForeignKeys_PersistsToDatabase()
    {
        Guid tenantId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId);

        CreateAppointmentRequest req = new(artistId, clientId, DateTime.UtcNow.Date.AddDays(3).AddHours(9), 90, null);
        AppointmentResponse result = await RunCreateHandler(tenantId, req);

        await using AppDbContext verify = _fixture.CreateDbContext(tenantId);
        bool exists = await verify.Appointments.AnyAsync(a => a.Id == result.Id);
        exists.Should().BeTrue();
    }

    // Only a real database shows this: the category column has a default, and EF left AreaPhoto (the enum's zero) out
    // of the INSERT, so MySQL stored "Reference" (found 19 Dec 2026).
    [Fact]
    public async Task CreateAppointment_AreaAndReferencePhotos_KeepTheirCategories()
    {
        Guid tenantId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId);

        AppointmentResponse result = await RunCreateHandler(tenantId, new CreateAppointmentRequest(
            artistId, clientId, DateTime.UtcNow.Date.AddDays(3).AddHours(9), 90, null,
            Images: [new("https://r2.test/area.jpg", "AreaPhoto"), new("https://r2.test/ref.jpg", "Reference")]));

        await using AppDbContext verify = _fixture.CreateDbContext(tenantId);
        List<AppointmentAttachment> stored = await verify.AppointmentAttachments
            .AsNoTracking().Where(a => a.AppointmentId == result.Id).ToListAsync();
        stored.Select(a => (a.ImageUrl, a.Category)).Should().BeEquivalentTo(new[]
        {
            ("https://r2.test/area.jpg", AppointmentAttachmentCategory.AreaPhoto),
            ("https://r2.test/ref.jpg", AppointmentAttachmentCategory.Reference),
        });
    }

    [Fact]
    public async Task CreateAppointment_TimeOverlapWithRealSql_ThrowsSlotAlreadyBookedException()
    {
        Guid tenantId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId);

        DateTime start = DateTime.UtcNow.Date.AddDays(5).AddHours(9);
        await SeedAppointment(tenantId, artistId, clientId, start, start.AddMinutes(120));

        // New appointment overlaps the existing one (starts 60 min into it)
        CreateAppointmentRequest req = new(artistId, clientId, start.AddMinutes(60), 90, null);

        Func<Task> act = () => RunCreateHandler(tenantId, req);

        await act.Should().ThrowAsync<SlotAlreadyBookedException>();
    }

    [Fact]
    public async Task CreateAppointment_CancelledOverlapWithRealSql_DoesNotThrow()
    {
        Guid tenantId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId);

        DateTime start = DateTime.UtcNow.Date.AddDays(6).AddHours(9);
        await SeedAppointment(tenantId, artistId, clientId, start, start.AddMinutes(120),
                              AppointmentStatus.Cancelled);

        CreateAppointmentRequest req = new(artistId, clientId, start.AddMinutes(60), 90, null);

        Func<Task> act = () => RunCreateHandler(tenantId, req);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task CreateAppointment_DifferentArtistSameSlot_DoesNotThrow()
    {
        Guid tenantId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId);
        (Guid artistId2, _) = await SeedArtistAndClient(tenantId);

        DateTime start = DateTime.UtcNow.Date.AddDays(7).AddHours(9);
        await SeedAppointment(tenantId, artistId, clientId, start, start.AddMinutes(120));

        // Same slot but different artist — no conflict
        CreateAppointmentRequest req = new(artistId2, clientId, start, 90, null);

        Func<Task> act = () => RunCreateHandler(tenantId, req);

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task CreateAppointment_OverlapFromDifferentTenant_DoesNotThrow()
    {
        Guid tenantA = Guid.NewGuid();
        Guid tenantB = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantA);

        DateTime start = DateTime.UtcNow.Date.AddDays(8).AddHours(9);
        await SeedAppointment(tenantA, artistId, clientId, start, start.AddMinutes(120));

        // tenantB creates artist/client with same IDs (impossible in prod but tests filter isolation)
        // Instead, create same-time appointment for tenantB's own artist
        (Guid b_artistId, Guid b_clientId) = await SeedArtistAndClient(tenantB);
        CreateAppointmentRequest req = new(b_artistId, b_clientId, start.AddMinutes(60), 90, null);

        Func<Task> act = () => RunCreateHandler(tenantB, req);

        await act.Should().NotThrowAsync();
    }

    // ── CancelAppointment ────────────────────────────────────────────────────────

    [Fact]
    public async Task CancelAppointment_PendingAppointment_SetsStatusCancelled()
    {
        Guid tenantId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId);

        DateTime start = DateTime.UtcNow.Date.AddDays(10).AddHours(9);
        Guid apptId = await SeedAppointment(tenantId, artistId, clientId, start, start.AddMinutes(90));

        await using AppDbContext db = _fixture.CreateDbContext(tenantId);
        CancelAppointmentHandler handler = new(db, TenantFor(tenantId), _user, _realtime, _sender, _jobs, _stripe,
            NullLogger<CancelAppointmentHandler>.Instance, TimeProvider.System);
        await handler.Handle(new CancelAppointmentCommand(apptId), default);

        await using AppDbContext verify = _fixture.CreateDbContext(tenantId);
        Appointment? appt = await verify.Appointments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.Id == apptId);
        appt!.Status.Should().Be(AppointmentStatus.Cancelled);
    }

    [Fact]
    public async Task CancelAppointment_NonExistentId_ThrowsNotFoundException()
    {
        Guid tenantId = Guid.NewGuid();
        await using AppDbContext db = _fixture.CreateDbContext(tenantId);
        CancelAppointmentHandler handler = new(db, TenantFor(tenantId), _user, _realtime, _sender, _jobs, _stripe,
            NullLogger<CancelAppointmentHandler>.Instance, TimeProvider.System);

        Func<Task> act = () => handler.Handle(new CancelAppointmentCommand(Guid.NewGuid()), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task CancelAppointment_CompletedAppointment_ThrowsBusinessRuleViolationException()
    {
        Guid tenantId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId);

        DateTime start = DateTime.UtcNow.Date.AddDays(11).AddHours(9);
        Guid apptId = await SeedAppointment(tenantId, artistId, clientId, start, start.AddMinutes(90),
                                            AppointmentStatus.Completed);

        await using AppDbContext db = _fixture.CreateDbContext(tenantId);
        CancelAppointmentHandler handler = new(db, TenantFor(tenantId), _user, _realtime, _sender, _jobs, _stripe,
            NullLogger<CancelAppointmentHandler>.Instance, TimeProvider.System);

        Func<Task> act = () => handler.Handle(new CancelAppointmentCommand(apptId), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task CancelAppointment_ClientOwnAppointment_Succeeds()
    {
        Guid tenantId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId, userId);

        DateTime start = DateTime.UtcNow.Date.AddDays(10).AddHours(9);
        Guid apptId = await SeedAppointment(tenantId, artistId, clientId, start, start.AddMinutes(90));

        ICurrentUser clientUser = Substitute.For<ICurrentUser>();
        clientUser.Role.Returns("client");
        clientUser.UserId.Returns(userId);

        await using AppDbContext db = _fixture.CreateDbContext(tenantId);
        CancelAppointmentHandler handler = new(db, TenantFor(tenantId), clientUser, _realtime, _sender, _jobs, _stripe,
            NullLogger<CancelAppointmentHandler>.Instance, TimeProvider.System);
        await handler.Handle(new CancelAppointmentCommand(apptId), default);

        await using AppDbContext verify = _fixture.CreateDbContext(tenantId);
        Appointment? appt = await verify.Appointments.IgnoreQueryFilters()
            .FirstOrDefaultAsync(a => a.Id == apptId);
        appt!.Status.Should().Be(AppointmentStatus.Cancelled);
        appt.CancellationReason.Should().Be(CancellationReason.ClientCancelled);
    }

    [Fact]
    public async Task CancelAppointment_ClientAnotherClientsAppointment_ThrowsNotFoundException()
    {
        Guid tenantId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        await SeedArtistAndClient(tenantId, userId);
        (Guid artistId, Guid otherClientId) = await SeedArtistAndClient(tenantId);

        DateTime start = DateTime.UtcNow.Date.AddDays(10).AddHours(9);
        Guid apptId = await SeedAppointment(tenantId, artistId, otherClientId, start, start.AddMinutes(90));

        ICurrentUser clientUser = Substitute.For<ICurrentUser>();
        clientUser.Role.Returns("client");
        clientUser.UserId.Returns(userId);

        await using AppDbContext db = _fixture.CreateDbContext(tenantId);
        CancelAppointmentHandler handler = new(db, TenantFor(tenantId), clientUser, _realtime, _sender, _jobs, _stripe,
            NullLogger<CancelAppointmentHandler>.Instance, TimeProvider.System);

        Func<Task> act = () => handler.Handle(new CancelAppointmentCommand(apptId), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task CancelAppointment_StudioCancelsHeldCardDeposit_ReleasesHoldAndPersistsRefundedState()
    {
        Guid tenantId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId);

        DateTime start = DateTime.UtcNow.Date.AddDays(12).AddHours(9);
        Guid apptId = await SeedAppointment(tenantId, artistId, clientId, start, start.AddMinutes(90),
                                            AppointmentStatus.Confirmed);
        Guid paymentId;
        await using (AppDbContext seed = _fixture.CreateDbContext(tenantId))
        {
            Payment held = new()
            {
                StudioId = tenantId,
                AppointmentId = apptId,
                ClientId = clientId,
                Amount = 1234m,
                Currency = "ALL",
                Status = PaymentStatus.Captured, // authorised, not yet captured
                Method = ClientPaymentMethod.Card,
                Provider = "pok",
                ProviderReferenceId = $"pok_{Guid.NewGuid():N}",
            };
            seed.Payments.Add(held);
            await seed.SaveChangesAsync();
            paymentId = held.Id;
        }

        await using AppDbContext db = _fixture.CreateDbContext(tenantId);
        CancelAppointmentHandler handler = new(db, TenantFor(tenantId), _user, _realtime, _sender, _jobs, _stripe,
            NullLogger<CancelAppointmentHandler>.Instance, TimeProvider.System);
        await handler.Handle(new CancelAppointmentCommand(apptId), default);

        await _stripe.Received(1).CancelAsync(tenantId, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _stripe.DidNotReceive().RefundAsync(
            Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<decimal>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

        await using AppDbContext verify = _fixture.CreateDbContext(tenantId);
        Payment payment = await verify.Payments.IgnoreQueryFilters().SingleAsync(p => p.Id == paymentId);
        payment.Status.Should().Be(PaymentStatus.Refunded);
        payment.RefundedAmount.Should().Be(1234m);
        Appointment appt = await verify.Appointments.IgnoreQueryFilters().SingleAsync(x => x.Id == apptId);
        appt.Status.Should().Be(AppointmentStatus.Cancelled);
        appt.DepositStatus.Should().Be(DepositStatus.Refunded);
    }

    // ── RescheduleAppointment (client self-service) ─────────────────────────────

    [Fact]
    public async Task RescheduleAppointment_ClientOutsideNoticeWindow_Succeeds()
    {
        Guid tenantId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId, userId);

        DateTime start = DateTime.UtcNow.Date.AddDays(10).AddHours(9);
        Guid apptId = await SeedAppointment(tenantId, artistId, clientId, start, start.AddMinutes(90));

        ICurrentUser clientUser = Substitute.For<ICurrentUser>();
        clientUser.Role.Returns("client");
        clientUser.UserId.Returns(userId);

        await using AppDbContext db = _fixture.CreateDbContext(tenantId);
        RescheduleAppointmentHandler handler = new(db, TenantFor(tenantId), clientUser, _realtime, _sender, _jobs, TimeProvider.System);
        DateTime newStart = DateTime.UtcNow.Date.AddDays(11).AddHours(9);
        AppointmentResponse result = await handler.Handle(
            new RescheduleAppointmentCommand(apptId, new RescheduleAppointmentRequest(newStart, 90, null)), default);

        result.Date.Should().Be(newStart);
    }

    [Fact]
    public async Task RescheduleAppointment_ClientInsideNoticeWindow_ThrowsBusinessRuleViolationException()
    {
        Guid tenantId = Guid.NewGuid();
        Guid userId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId, userId);

        DateTime start = DateTime.UtcNow.AddHours(2);
        Guid apptId = await SeedAppointment(tenantId, artistId, clientId, start, start.AddMinutes(90));

        ICurrentUser clientUser = Substitute.For<ICurrentUser>();
        clientUser.Role.Returns("client");
        clientUser.UserId.Returns(userId);

        await using AppDbContext db = _fixture.CreateDbContext(tenantId);
        RescheduleAppointmentHandler handler = new(db, TenantFor(tenantId), clientUser, _realtime, _sender, _jobs, TimeProvider.System);

        Func<Task> act = () => handler.Handle(
            new RescheduleAppointmentCommand(apptId,
                new RescheduleAppointmentRequest(DateTime.UtcNow.Date.AddDays(3).AddHours(9), 90, null)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    // ── Seed helpers ─────────────────────────────────────────────────────────────

    // ── CreateAppointment + PromoCode ───────────────────────────────────────────

    [Fact]
    public async Task CreateAppointment_ValidPromoCodeWithRealSql_ReducesDepositAndIncrementsRedemption()
    {
        Guid tenantId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId);
        await SeedDepositRule(tenantId, 100m);
        Guid promoId = await SeedPromoCode(tenantId, "SAVE20", 20m, null, true);

        CreateAppointmentRequest req = new(
            artistId, clientId, DateTime.UtcNow.Date.AddDays(3).AddHours(9), 90, null, PromoCode: "save20");
        AppointmentResponse result = await RunCreateHandler(tenantId, req);

        result.DepositAmount.Should().Be(80m);
        result.PromoCodeApplied.Should().BeTrue();

        await using AppDbContext verify = _fixture.CreateDbContext(tenantId);
        PromoCode? promo = await verify.PromoCodes.FindAsync(promoId);
        promo!.RedemptionCount.Should().Be(1);
    }

    [Fact]
    public async Task CreateAppointment_InvalidPromoCodeWithRealSql_SucceedsWithoutApplying()
    {
        Guid tenantId = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantId);
        await SeedDepositRule(tenantId, 100m);

        CreateAppointmentRequest req = new(
            artistId, clientId, DateTime.UtcNow.Date.AddDays(3).AddHours(9), 90, null, PromoCode: "DOESNOTEXIST");
        AppointmentResponse result = await RunCreateHandler(tenantId, req);

        result.DepositAmount.Should().Be(100m);
        result.PromoCodeApplied.Should().BeFalse();
    }

    [Fact]
    public async Task CreateAppointment_PromoCodeFromOtherTenantWithRealSql_NotApplied()
    {
        Guid tenantA = Guid.NewGuid();
        Guid tenantB = Guid.NewGuid();
        (Guid artistId, Guid clientId) = await SeedArtistAndClient(tenantA);
        await SeedDepositRule(tenantA, 100m);
        await SeedPromoCode(tenantB, "CROSSTENANT", 20m, null, true);

        CreateAppointmentRequest req = new(
            artistId, clientId, DateTime.UtcNow.Date.AddDays(3).AddHours(9), 90, null, PromoCode: "CROSSTENANT");
        AppointmentResponse result = await RunCreateHandler(tenantA, req);

        result.DepositAmount.Should().Be(100m);
        result.PromoCodeApplied.Should().BeFalse();
    }

    private async Task SeedDepositRule(Guid tenantId, decimal amountFixed)
    {
        await using AppDbContext ctx = _fixture.CreateDbContext(tenantId);
        ctx.DepositRules.Add(new DepositRule { StudioId = tenantId, Name = "Standard", AmountFixed = amountFixed, IsActive = true });
        await ctx.SaveChangesAsync();
    }

    private async Task<Guid> SeedPromoCode(
        Guid tenantId, string code, decimal? amountFixed, decimal? amountPercent, bool isActive)
    {
        await using AppDbContext ctx = _fixture.CreateDbContext(tenantId);
        PromoCode promo = new()
        {
            StudioId = tenantId,
            Code = code,
            AmountFixed = amountFixed,
            AmountPercent = amountPercent,
            IsActive = isActive,
        };
        ctx.PromoCodes.Add(promo);
        await ctx.SaveChangesAsync();
        return promo.Id;
    }

    private Task<(Guid ArtistId, Guid ClientId)> SeedArtistAndClient(Guid tenantId) =>
        SeedArtistAndClient(tenantId, null);

    private async Task<(Guid ArtistId, Guid ClientId)> SeedArtistAndClient(Guid tenantId, Guid? clientUserId)
    {
        await using AppDbContext ctx = _fixture.CreateDbContext(tenantId);

        // CreateAppointmentCoreAsync now loads the studio's currency up front — this helper can
        // be called more than once for the same tenantId, so guard against a duplicate insert.
        if (!await ctx.Studios.AnyAsync(s => s.Id == tenantId))
        {
            ctx.Studios.Add(new Studio
            {
                Id = tenantId,
                Name = "Test Studio",
                Slug = tenantId.ToString("N")[..8],
                CountryCode = "AL",
                Currency = "EUR",
            });
        }

        Artist artist = new() { StudioId = tenantId, FirstName = "A", LastName = "B", Email = $"{Guid.NewGuid()}@a.com" };
        Client client = new() { StudioId = tenantId, UserId = clientUserId, FirstName = "C", LastName = "D", Email = $"{Guid.NewGuid()}@c.com" };
        ctx.Artists.Add(artist);
        ctx.Clients.Add(client);
        await ctx.SaveChangesAsync();

        // Seed open schedule for every day so CreateAppointmentHandler availability check passes.
        // StudioHours is seeded once per studio, not once per artist — this helper can be
        // called more than once for the same tenantId (a second artist at the same studio),
        // and StudioHours has a unique (StudioId, DayOfWeek) index unlike ArtistSchedule's
        // per-artist one.
        bool studioHoursAlreadySeeded = await ctx.StudioHours.AnyAsync(h => h.StudioId == tenantId);
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            ctx.ArtistSchedules.Add(new ArtistSchedule
            {
                ArtistId = artist.Id,
                StudioId = tenantId,
                DayOfWeek = day,
                StartTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromHours(23).Add(TimeSpan.FromMinutes(59)),
                IsAvailable = true,
            });
            if (!studioHoursAlreadySeeded)
            {
                ctx.StudioHours.Add(new StudioHours
                {
                    StudioId = tenantId,
                    DayOfWeek = day,
                    StartTime = TimeSpan.Zero,
                    EndTime = TimeSpan.FromHours(23).Add(TimeSpan.FromMinutes(59)),
                    IsOpen = true,
                });
            }
        }
        await ctx.SaveChangesAsync();

        return (artist.Id, client.Id);
    }

    private async Task<Guid> SeedAppointment(
        Guid tenantId, Guid artistId, Guid clientId,
        DateTime start, DateTime end,
        AppointmentStatus status = AppointmentStatus.Pending)
    {
        await using AppDbContext ctx = _fixture.CreateDbContext(tenantId);
        Appointment appt = new()
        {
            StudioId = tenantId,
            ArtistId = artistId,
            ClientId = clientId,
            Date = start,
            EndDate = end,
            DurationMinutes = (int)(end - start).TotalMinutes,
            Status = status,
            DepositStatus = DepositStatus.Pending
        };
        ctx.Appointments.Add(appt);
        await ctx.SaveChangesAsync();
        return appt.Id;
    }

    private async Task<AppointmentResponse> RunCreateHandler(Guid tenantId, CreateAppointmentRequest req)
    {
        await using AppDbContext db = _fixture.CreateDbContext(tenantId);
        // An owner: an artist books only for themselves (STAFF-BOOKING), and these requests name the artist.
        ICurrentUser owner = Substitute.For<ICurrentUser>();
        owner.Role.Returns("owner");
        CreateAppointmentHandler handler = new(db, TenantFor(tenantId), owner, _locker, _jobs, _realtime, _sender, _planLimits, Substitute.For<IPaymentProvider>(), TimeProvider.System, Substitute.For<IBookingCapNotifier>());
        return await handler.Handle(new CreateAppointmentCommand(req), default);
    }

    private static ICurrentTenant TenantFor(Guid tenantId)
    {
        CurrentTenantService t = new();
        t.SetTenant(tenantId);
        return t;
    }
}
