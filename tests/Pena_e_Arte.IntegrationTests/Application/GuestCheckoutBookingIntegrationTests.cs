using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Appointments;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Application.Appointments.Queries;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Public.Commands;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Tests.Shared;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Application;

/// <summary>
/// Guest checkout has no tenant JWT — every query in the public/guest path runs against an
/// AppDbContext whose ICurrentTenant.StudioId is Guid.Empty (see CurrentTenantService). This
/// class exists specifically to catch the class of bug found during this feature's build: EF
/// Core's global query filter (StudioId == tenant.StudioId) still applies IN ADDITION TO any
/// explicit studioId predicate a handler adds, silently zeroing every result for an anonymous
/// caller unless IgnoreQueryFilters() is also called. Unit tests against FakeDbContext cannot
/// catch this — FakeDbContext never registers query filters at all — only a real,
/// filter-configured AppDbContext (this fixture) can.
/// </summary>
[Collection("Database")]
public class GuestCheckoutBookingIntegrationTests(DatabaseFixture fixture)
{
    private readonly ISlotLocker _locker = CreateAvailableLocker();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly IPlanLimitService _planLimits = Substitute.For<IPlanLimitService>();
    private readonly IIdentityService _identity = Substitute.For<IIdentityService>();
    private readonly IEmailRenderer _emailRenderer = Substitute.For<IEmailRenderer>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly IAppSettings _appSettings = Substitute.For<IAppSettings>();
    private readonly IBookingDraftResumeTokens _resumeTokens =
        new Pena_e_Arte.Infrastructure.Services.BookingDrafts.BookingDraftResumeTokens(
            new Microsoft.AspNetCore.DataProtection.EphemeralDataProtectionProvider());

    private static ISlotLocker CreateAvailableLocker()
    {
        ISlotLocker locker = Substitute.For<ISlotLocker>();
        locker.TryAcquireLockAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<DateTime>(), Arg.Any<CancellationToken>())
              .Returns(true);
        return locker;
    }

    [Fact]
    public async Task CheckPublicSlotAvailability_SpecificArtistWithOpenSchedule_ReturnsAvailable()
    {
        (Studio studio, Guid artistId) = await SeedPublishedStudioWithArtist();
        DateTime slot = NextMondayAt(10);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        CheckPublicSlotAvailabilityHandler handler = new(db);
        SlotAvailabilityResult result = await handler.Handle(
            new CheckPublicSlotAvailabilityQuery(studio.Slug, artistId, slot, 60), default);

        result.Available.Should().BeTrue();
    }

    [Fact]
    public async Task CheckPublicSlotAvailability_AnyArtist_ActiveArtistAvailable_ReturnsAvailable()
    {
        (Studio studio, _) = await SeedPublishedStudioWithArtist();
        DateTime slot = NextMondayAt(10);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        CheckPublicSlotAvailabilityHandler handler = new(db);
        SlotAvailabilityResult result = await handler.Handle(
            new CheckPublicSlotAvailabilityQuery(studio.Slug, null, slot, 60), default);

        result.Available.Should().BeTrue();
    }

    [Fact]
    public async Task GetPublicBookingArtists_ReturnsSeededArtist()
    {
        (Studio studio, Guid artistId) = await SeedPublishedStudioWithArtist();

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        GetPublicBookingArtistsHandler handler = new(db);
        IReadOnlyList<PublicBookingArtistResponse> result =
            await handler.Handle(new GetPublicBookingArtistsQuery(studio.Slug), default);

        result.Should().ContainSingle(a => a.ArtistId == artistId);
    }

    [Fact]
    public async Task CreateGuestAppointment_ValidRequest_CreatesClientAppointmentAndBookingIntake()
    {
        (Studio studio, Guid artistId) = await SeedPublishedStudioWithArtist();
        DateTime slot = NextMondayAt(10);
        string email = $"guest-{Guid.NewGuid():N}@example.test";
        Guid newUserId = Guid.NewGuid();

        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns((Guid?)null);
        _identity.CreateUserAsync(email, Arg.Any<string>(), "client", studio.Id, "Jamie")
            .Returns((true, newUserId, Array.Empty<string>()));
        _identity.GeneratePasswordResetTokenAsync(email).Returns((true, "reset-token", (string?)null));
        _identity.GenerateEmailConfirmationTokenAsync(newUserId).Returns("confirm-token");
        _appSettings.BaseUrl.Returns("https://tattooos.co");
        _emailRenderer.RenderGuestBookingWelcome(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns("<html></html>");

        string uploads = $"{FakeStorage.PrivateUrl}/{StorageFolders.GuestPendingPrefix}{studio.Id}";
        CreateGuestAppointmentRequest request = new(
            "Jamie", "Guest", email, "+351912345678", MarketingOptIn: true,
            Booking: new CreateAppointmentRequest(
                artistId, Guid.Empty, slot, 60, "Anything else?", "A small rose",
                DesiredPlacementLocations: ["forearm_left"],
                Images: [new($"{uploads}/area/a.jpg", "AreaPhoto"), new($"{uploads}/reference/r.jpg", "Reference")]));

        CurrentTenantService tenant = new();
        await using AppDbContext db = fixture.CreateDbContext(tenant);
        CreateGuestAppointmentHandler handler = new(
            db, tenant, _identity, _locker, _jobs, _realtime, _sender, _planLimits,
            _emailRenderer, _notifications, _appSettings, _resumeTokens, TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CreateGuestAppointmentHandler>.Instance, Substitute.For<IPaymentProvider>(), Substitute.For<IBookingCapNotifier>(), FakeStorage.Create());

        GuestBookingAckResponse result = await handler.Handle(
            new CreateGuestAppointmentCommand(studio.Slug, request), default);

        result.Should().NotBeNull();

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        Client? client = verify.Clients.IgnoreQueryFilters().FirstOrDefault(c => c.Email == email);
        client.Should().NotBeNull();
        client!.UserId.Should().Be(newUserId);
        client.LastName.Should().Be("Guest");
        client.Phone.Should().Be("+351912345678");
        client.MarketingOptIn.Should().BeTrue();

        Appointment? appointment = verify.Appointments.IgnoreQueryFilters()
            .Include(a => a.Intake)
            .Include(a => a.Attachments)
            .FirstOrDefault(a => a.ClientId == client.Id);
        appointment.Should().NotBeNull();
        appointment!.ArtistId.Should().Be(artistId);
        // Each photo under the heading the guest put it under (an area photo used to be stored as a reference one).
        appointment.Attachments.Select(a => (a.ImageUrl, a.Category)).Should().BeEquivalentTo(new[]
        {
            ($"{uploads}/area/a.jpg", AppointmentAttachmentCategory.AreaPhoto),
            ($"{uploads}/reference/r.jpg", AppointmentAttachmentCategory.Reference),
        });
        appointment.Intake.Should().NotBeNull();
        appointment.Intake!.TattooDescription.Should().Be("A small rose");
        appointment.Intake.DesiredPlacement.Locations.Should().Equal("forearm_left");
    }

    // Regression (C-11 production test, 27 Oct 2026): the created-notification handler runs in the
    // same request, and with no tenant set it couldn't see the new appointment through the global
    // query filter, so the owner never heard about a guest booking. The real notification handler
    // is wired behind ISender here, sharing the request's DbContext and tenant as DI would.
    [Fact]
    public async Task CreateGuestAppointment_ValidRequest_SendsTheOwnerTheNewBookingRequestEmail()
    {
        (Studio studio, Guid artistId) = await SeedPublishedStudioWithArtist();
        DateTime slot = NextMondayAt(10);
        string email = $"guest-{Guid.NewGuid():N}@example.test";
        Guid newUserId = Guid.NewGuid();

        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns((Guid?)null);
        _identity.CreateUserAsync(email, Arg.Any<string>(), "client", studio.Id, "Jamie")
            .Returns((true, newUserId, Array.Empty<string>()));
        _identity.GeneratePasswordResetTokenAsync(email).Returns((true, "reset-token", (string?)null));
        _identity.GenerateEmailConfirmationTokenAsync(newUserId).Returns("confirm-token");
        _appSettings.BaseUrl.Returns("https://tattooos.co");
        _emailRenderer.RenderGuestBookingWelcome(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>())
            .Returns("<html></html>");

        INotificationPreferenceService prefs = Substitute.For<INotificationPreferenceService>();
        prefs.IsEnabledAsync(Arg.Any<Guid>(), Arg.Any<NotificationType>(), Arg.Any<NotificationChannel>(), Arg.Any<CancellationToken>())
            .Returns(true);

        CurrentTenantService tenant = new();
        await using AppDbContext db = fixture.CreateDbContext(tenant);
        SendAppointmentCreatedNotificationHandler createdHandler = new(
            db, _emailRenderer, _notifications, prefs, new UnlimitedSmsAllowance(), _realtime,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<SendAppointmentCreatedNotificationHandler>.Instance);
        _sender.Send(Arg.Any<SendAppointmentCreatedNotificationCommand>(), Arg.Any<CancellationToken>())
            .Returns(ci => createdHandler.Handle(ci.Arg<SendAppointmentCreatedNotificationCommand>(), default));

        CreateGuestAppointmentHandler handler = new(
            db, tenant, _identity, _locker, _jobs, _realtime, _sender, _planLimits,
            _emailRenderer, _notifications, _appSettings, _resumeTokens, TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CreateGuestAppointmentHandler>.Instance, Substitute.For<IPaymentProvider>(), Substitute.For<IBookingCapNotifier>(), FakeStorage.Create());

        CreateGuestAppointmentRequest request = new(
            "Jamie", "Guest", email, "+351912345678", MarketingOptIn: false,
            Booking: new CreateAppointmentRequest(artistId, Guid.Empty, slot, 60, null, "A small rose"));

        await handler.Handle(new CreateGuestAppointmentCommand(studio.Slug, request), default);

        await _notifications.Received(1).SendEmailAsync(
            studio.OwnerEmail, "New booking request from Jamie Guest", Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendEmailAsync(
            email, $"Booking request received — {studio.Name}", Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _notifications.Received(1).SendEmailAsync(
            email, $"Set your password to manage your booking at {studio.Name}", Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // Enumeration-resistance (2026-09-01, /code-review finding): a colliding email must return
    // the exact same ack as a real success and must not create a duplicate account/appointment
    // — disambiguation happens only via the (mocked) email sent, never via the HTTP response.
    [Fact]
    public async Task CreateGuestAppointment_DuplicateEmail_ReturnsSameAckAndCreatesNothing()
    {
        (Studio studio, Guid artistId) = await SeedPublishedStudioWithArtist();
        DateTime slot = NextMondayAt(10);
        string email = $"existing-{Guid.NewGuid():N}@example.test";

        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns(Guid.NewGuid());
        _emailRenderer.RenderGuestBookingEmailCollision(Arg.Any<string>(), Arg.Any<string?>()).Returns("<html></html>");

        CreateGuestAppointmentRequest request = new(
            "Jamie", "Guest", email, "+351912345678", MarketingOptIn: false,
            Booking: new CreateAppointmentRequest(artistId, Guid.Empty, slot, 60, null, "A small rose"));

        CurrentTenantService tenant = new();
        await using AppDbContext db = fixture.CreateDbContext(tenant);
        CreateGuestAppointmentHandler handler = new(
            db, tenant, _identity, _locker, _jobs, _realtime, _sender, _planLimits,
            _emailRenderer, _notifications, _appSettings, _resumeTokens, TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CreateGuestAppointmentHandler>.Instance, Substitute.For<IPaymentProvider>(), Substitute.For<IBookingCapNotifier>(), FakeStorage.Create());

        GuestBookingAckResponse result = await handler.Handle(
            new CreateGuestAppointmentCommand(studio.Slug, request), default);

        result.Should().NotBeNull();
        await _identity.DidNotReceive().CreateUserAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>());

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        verify.Clients.IgnoreQueryFilters().Any(c => c.Email == email).Should().BeFalse();
    }

    // ── Helpers ──────────────────────────────────────────────────────────────────

    private async Task<(Studio Studio, Guid ArtistId)> SeedPublishedStudioWithArtist()
    {
        await using AppDbContext seed = fixture.CreateDbContext(Guid.Empty);
        Studio studio = new()
        {
            Name = "Guest Checkout Studio",
            Slug = "guest-checkout-" + Guid.NewGuid().ToString("N")[..8],
            City = "Lisboa",
            OwnerEmail = $"owner-{Guid.NewGuid():N}@example.test",
            IsActive = true,
            IsPublished = true,
        };
        seed.Studios.Add(studio);
        await seed.SaveChangesAsync();

        Artist artist = new()
        {
            StudioId = studio.Id,
            FirstName = "Jane",
            LastName = "Doe",
            Email = $"artist-{Guid.NewGuid():N}@test.com",
            IsActive = true,
            HourlyRate = 100m,
        };
        seed.Artists.Add(artist);
        await seed.SaveChangesAsync();

        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            seed.ArtistSchedules.Add(new ArtistSchedule
            {
                StudioId = studio.Id,
                ArtistId = artist.Id,
                DayOfWeek = day,
                StartTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromHours(23).Add(TimeSpan.FromMinutes(59)),
                IsAvailable = true,
            });
            seed.StudioHours.Add(new StudioHours
            {
                StudioId = studio.Id,
                DayOfWeek = day,
                StartTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromHours(23).Add(TimeSpan.FromMinutes(59)),
                IsOpen = true,
            });
        }
        await seed.SaveChangesAsync();

        return (studio, artist.Id);
    }

    // W4 (R6, R8): on MySQL with no tenant (the guest path), a guest's request over the plan's monthly cap is created,
    // and the owner is emailed once that month by the real BookingCapNotifier.
    [Fact]
    public async Task CreateGuestAppointment_OverThePlansMonthlyCap_IsCreated_AndTheOwnerIsEmailedOnce()
    {
        (Studio studio, Guid artistId) = await SeedPublishedStudioWithArtist();
        await using (AppDbContext seed = fixture.CreateDbContext(Guid.Empty))
        {
            Plan plan = new() { Name = $"Free W4 {Guid.NewGuid():N}", MaxAppointmentsPerMonth = 2 };
            seed.Plans.Add(plan);
            seed.Subscriptions.Add(new Subscription
            {
                StudioId = studio.Id,
                PlanId = plan.Id,
                Status = SubscriptionStatus.Active,
                CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
                GracePeriodEnd = DateTime.UtcNow.AddDays(37),
            });
            Client existing = new()
            {
                StudioId = studio.Id,
                FirstName = "Earlier",
                LastName = "Client",
                Email = $"c-{Guid.NewGuid():N}@example.test",
            };
            seed.Clients.Add(existing);
            await seed.SaveChangesAsync();
            for (int i = 0; i < 2; i++) // already at the cap
                seed.Appointments.Add(new Appointment
                {
                    StudioId = studio.Id,
                    ArtistId = artistId,
                    ClientId = existing.Id,
                    Date = NextMondayAt(1 + i).AddDays(7),
                    EndDate = NextMondayAt(2 + i).AddDays(7),
                    DurationMinutes = 60,
                    Status = AppointmentStatus.Pending,
                    DepositStatus = DepositStatus.Pending,
                });
            await seed.SaveChangesAsync();
        }

        _appSettings.BaseUrl.Returns("https://tattooos.co");
        _emailRenderer.RenderGuestBookingWelcome(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>()).Returns("<html></html>");
        // Any cap check left on the guest path would refuse here and fail the test.
        _planLimits.EnsureWithinLimitAsync(Arg.Any<Guid>(), Arg.Any<QuotaType>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new Pena_e_Arte.Domain.Exceptions.PlanLimitExceededException("must not be checked"));
        _planLimits.EnsureWithinLimitAsync(Arg.Any<QuotaType>(), Arg.Any<CancellationToken>())
            .ThrowsAsync(new Pena_e_Arte.Domain.Exceptions.PlanLimitExceededException("must not be checked"));

        await BookAsGuest(studio, artistId, NextMondayAt(10));
        await BookAsGuest(studio, artistId, NextMondayAt(14));

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.Appointments.IgnoreQueryFilters().CountAsync(a => a.StudioId == studio.Id)).Should().Be(4);
        await _notifications.Received(1).SendEmailAsync(
            studio.OwnerEmail, BookingCapNotifier.Subject, Arg.Any<string>(), Arg.Any<CancellationToken>());
        (await verify.NotificationLogs.IgnoreQueryFilters()
            .CountAsync(n => n.StudioId == studio.Id && n.Subject == BookingCapNotifier.Subject)).Should().Be(1);
    }

    private async Task BookAsGuest(Studio studio, Guid artistId, DateTime slot)
    {
        string email = $"guest-{Guid.NewGuid():N}@example.test";
        Guid userId = Guid.NewGuid();
        _identity.GetUserIdByEmailAsync(email, Arg.Any<CancellationToken>()).Returns((Guid?)null);
        _identity.CreateUserAsync(email, Arg.Any<string>(), "client", studio.Id, "Jamie")
            .Returns((true, userId, Array.Empty<string>()));
        _identity.GeneratePasswordResetTokenAsync(email).Returns((true, "reset-token", (string?)null));
        _identity.GenerateEmailConfirmationTokenAsync(userId).Returns("confirm-token");

        CurrentTenantService tenant = new();
        await using AppDbContext db = fixture.CreateDbContext(tenant);
        BookingCapNotifier notifier = new(db, _notifications, _appSettings, TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<BookingCapNotifier>.Instance);
        CreateGuestAppointmentHandler handler = new(
            db, tenant, _identity, _locker, _jobs, _realtime, _sender, _planLimits,
            _emailRenderer, _notifications, _appSettings, _resumeTokens, TimeProvider.System,
            Microsoft.Extensions.Logging.Abstractions.NullLogger<CreateGuestAppointmentHandler>.Instance,
            Substitute.For<IPaymentProvider>(), notifier, FakeStorage.Create());

        GuestBookingAckResponse result = await handler.Handle(new CreateGuestAppointmentCommand(studio.Slug, new(
            "Jamie", "Guest", email, "+351912345678", MarketingOptIn: false,
            Booking: new CreateAppointmentRequest(artistId, Guid.Empty, slot, 60, null, "A small rose"))), default);
        result.Should().NotBeNull();
    }

    private static DateTime NextMondayAt(int hour)
    {
        DateTime date = DateTime.UtcNow.Date.AddDays(1);
        while (date.DayOfWeek != DayOfWeek.Monday) date = date.AddDays(1);
        return date.AddHours(hour);
    }
}
