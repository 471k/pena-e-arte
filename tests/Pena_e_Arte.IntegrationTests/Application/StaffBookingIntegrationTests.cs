using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Appointments;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Application.Designs.Commands;
using Pena_e_Arte.Application.IntakeForms.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.Infrastructure.Services.MailKit;
using Pena_e_Arte.IntegrationTests.Infrastructure;
using Pena_e_Arte.Tests.Shared;

namespace Pena_e_Arte.IntegrationTests.Application;

/// <summary>
/// STAFF-BOOKING (26 Dec 2026) on real MySQL, with the tenant's query filters: a client of another studio is refused by
/// every command that takes a client's id from staff, and one booking sends exactly the messages it should.
/// </summary>
[Collection("Database")]
public class StaffBookingIntegrationTests(DatabaseFixture fixture)
{
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly INotificationService _notifications = Substitute.For<INotificationService>();
    private readonly List<(string To, string Subject)> _emails = [];

    [Theory]
    [InlineData("owner")]
    [InlineData("artist")]
    public async Task AnotherStudiosClient_IsNotFound_AndNothingIsWritten(string role)
    {
        Seeded ours = await Seed();
        Seeded theirs = await Seed();

        Func<Task> book = () => Book(ours, role, Request(ours) with { ClientId = theirs.ClientId });
        Func<Task> design = () => InStudio(ours, (db, tenant) => new CreateDesignHandler(db, tenant, User(ours, role))
            .Handle(new CreateDesignCommand(new CreateDesignRequest(theirs.ClientId, ours.ArtistId, "Rose", null)), default));
        Func<Task> form = () => InStudio(ours, (db, tenant) => new SubmitIntakeFormHandler(db, tenant, User(ours, role), Substitute.For<ISender>(), FakeStorage.Create())
            .Handle(new SubmitIntakeFormCommand(new SubmitIntakeFormRequest(theirs.ClientId, null, "{}", null, true)), default));

        await book.Should().ThrowAsync<NotFoundException>();
        await design.Should().ThrowAsync<NotFoundException>();
        await form.Should().ThrowAsync<NotFoundException>();
        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.Appointments.IgnoreQueryFilters().AnyAsync(a => a.StudioId == ours.StudioId)).Should().BeFalse();
        (await verify.Designs.IgnoreQueryFilters().AnyAsync(d => d.StudioId == ours.StudioId)).Should().BeFalse();
        (await verify.IntakeForms.IgnoreQueryFilters().AnyAsync(f => f.StudioId == ours.StudioId)).Should().BeFalse();
        _emails.Should().BeEmpty();
    }

    [Fact]
    public async Task AnotherStudiosArtist_IsNotFound()
    {
        Seeded ours = await Seed();
        Seeded theirs = await Seed();

        await ((Func<Task>)(() => Book(ours, "owner", Request(ours) with { ArtistId = theirs.ArtistId }))).Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task TheOwnerBooks_OneEmailToTheClient_OneToTheArtist_AndNobodyElse()
    {
        Seeded s = await Seed();

        AppointmentResponse booked = await Book(s, "owner", Request(s));

        booked.Status.Should().Be("Confirmed");
        _emails.Should().HaveCount(2);
        _emails.Should().ContainSingle(e => e.To == s.ClientEmail && e.Subject.StartsWith("Appointment Confirmed"));
        _emails.Should().ContainSingle(e => e.To == s.ArtistEmail && e.Subject == "New appointment with Cli Ent");
        (await Entries(s)).Should().BeEquivalentTo(new[]
        {
            (NotificationRecipientType.Client, NotificationChannel.Email),
            (NotificationRecipientType.Artist, NotificationChannel.Email),
        });
    }

    [Fact]
    public async Task AnArtistBooks_OneEmailToTheClient_AndAnEntryAtTheOwnersBell()
    {
        Seeded s = await Seed();

        await Book(s, "artist", Request(s));

        _emails.Should().ContainSingle(e => e.To == s.ClientEmail && e.Subject.StartsWith("Appointment Confirmed"));
        _emails.Should().ContainSingle();
        (await Entries(s)).Should().BeEquivalentTo(new[]
        {
            (NotificationRecipientType.Client, NotificationChannel.Email),
            (NotificationRecipientType.Studio, NotificationChannel.InApp),
        });
    }

    [Fact]
    public async Task AClientBooks_TheThreeEmailsAreTheOnesTheyWere()
    {
        Seeded s = await Seed();

        AppointmentResponse booked = await Book(s, "client", Request(s));

        booked.Status.Should().Be("Pending");
        _emails.Should().BeEquivalentTo(new[]
        {
            (s.ClientEmail, $"Booking request received — {s.StudioName}"),
            (s.OwnerEmail, "New booking request from Cli Ent"),
            (s.ArtistEmail, "New booking request from Cli Ent"),
        });
    }

    [Fact]
    public async Task TheSameStaffBookingTwice_IsOneAppointment_AndOneSetOfEmails()
    {
        Seeded s = await Seed();
        CreateAppointmentRequest request = Request(s);

        AppointmentResponse first = await Book(s, "owner", request);
        AppointmentResponse again = await Book(s, "owner", request);

        again.Id.Should().Be(first.Id);
        again.TattooDescription.Should().Be("A rose");
        _emails.Should().HaveCount(2);
        await using AppDbContext verify = fixture.CreateDbContext(s.StudioId);
        (await verify.Appointments.CountAsync()).Should().Be(1);
    }

    /// <summary>Two people move the same appointment at the same moment. The second waits for the artist's lock with the
    /// appointment as it was before; the reminders it takes back must be the ones the first planned.</summary>
    [Fact]
    public async Task TwoMovesAtOnce_LeaveOnePairOfReminders()
    {
        Seeded s = await Seed();
        Guid id = await SeedAppointment(s, DateTime.UtcNow.Date.AddDays(7).AddHours(10));
        await using AppDbContext first = fixture.CreateDbContext(s.StudioId);
        IBookingClaim claim = await first.ClaimArtistForBookingAsync(s.StudioId, s.ArtistId, default);

        Task<AppointmentResponse> second = InStudio(s, (db, tenant) => new RescheduleAppointmentHandler(
                db, tenant, User(s, "owner"), Substitute.For<IRealtimeNotifier>(), Substitute.For<ISender>(), _jobs, TimeProvider.System)
            .Handle(new RescheduleAppointmentCommand(id, new RescheduleAppointmentRequest(DateTime.UtcNow.Date.AddDays(8).AddHours(10), 60, null)), default));
        await Task.Delay(1500); // it has read the appointment and waits for the lock
        second.IsCompleted.Should().BeFalse();
        await first.Appointments.Where(a => a.Id == id)
            .ExecuteUpdateAsync(set => set.SetProperty(a => a.ReminderJobId48h, "first-48").SetProperty(a => a.ReminderJobId24h, "first-24"));
        await claim.CommitAsync(default);
        await claim.DisposeAsync();
        await second;

        _jobs.Received(1).CancelAppointmentJobs("first-48", "first-24");
    }

    // ── The reminder job ──────────────────────────────────────────────────

    [Theory]
    [InlineData("48h", 20)] // both ran at once for a booking for tomorrow
    [InlineData("24h", -1)] // the appointment has begun
    public async Task AReminderThatComesTooLate_SendsNothing(string type, int hoursAhead)
    {
        Seeded s = await Seed();
        Guid id = await SeedAppointment(s, DateTime.UtcNow.AddHours(hoursAhead));

        await Remind(id, type);

        _emails.Should().BeEmpty();
        _jobs.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task AReminderInTime_IsSentOnce()
    {
        Seeded s = await Seed();
        await Remind(await SeedAppointment(s, DateTime.UtcNow.AddHours(24).AddMinutes(-1)), "24h");
        _emails.Should().ContainSingle(e => e.To == s.ClientEmail && e.Subject.StartsWith("Appointment Reminder"));
    }

    [Fact]
    public async Task AReminderOfAnAppointmentThatWasMovedLater_IsPlannedForTheRightTime_AndNotSentNow()
    {
        Seeded s = await Seed();
        Guid id = await SeedAppointment(s, DateTime.UtcNow.AddDays(10));
        _jobs.ScheduleAppointmentReminder(id, "48h", Arg.Any<DateTimeOffset>()).Returns("new-48");

        await Remind(id, "48h");

        _emails.Should().BeEmpty();
        await using AppDbContext verify = fixture.CreateDbContext(s.StudioId);
        (await verify.Appointments.SingleAsync(a => a.Id == id)).ReminderJobId48h.Should().Be("new-48");
    }

    // ── helpers ───────────────────────────────────────────────────────────

    private sealed record Seeded(
        Guid StudioId, string StudioName, string OwnerEmail, Guid ArtistId, Guid ArtistUserId, string ArtistEmail,
        Guid ClientId, Guid ClientUserId, string ClientEmail);

    private static CreateAppointmentRequest Request(Seeded s) =>
        new(s.ArtistId, s.ClientId, DateTime.UtcNow.Date.AddDays(7).AddHours(10), 60, null, "A rose");

    private static ICurrentUser User(Seeded s, string role)
    {
        ICurrentUser user = Substitute.For<ICurrentUser>();
        user.Role.Returns(role);
        user.UserId.Returns(role == "artist" ? s.ArtistUserId : role == "client" ? s.ClientUserId : Guid.NewGuid());
        return user;
    }

    private async Task<T> InStudio<T>(Seeded s, Func<AppDbContext, ICurrentTenant, Task<T>> run)
    {
        CurrentTenantService tenant = new();
        tenant.SetTenant(s.StudioId);
        await using AppDbContext db = fixture.CreateDbContext(s.StudioId);
        return await run(db, tenant);
    }

    /// <summary>The real booking with the real message handlers behind it; only the mail server is a stand-in.</summary>
    private Task<AppointmentResponse> Book(Seeded s, string role, CreateAppointmentRequest request)
    {
        CaptureEmails();
        ICurrentUser user = User(s, role);
        ISlotLocker locker = Substitute.For<ISlotLocker>();
        locker.TryAcquireLockAsync(default, default, default, default).ReturnsForAnyArgs(true);
        IRealtimeNotifier realtime = Substitute.For<IRealtimeNotifier>();
        INotificationPreferenceService prefs = Substitute.For<INotificationPreferenceService>();
        prefs.IsEnabledAsync(default, default, default, default).ReturnsForAnyArgs(true);
        EmailRenderer renderer = new();

        return InStudio(s, (db, tenant) =>
        {
            ISender sender = Substitute.For<ISender>();
            sender.Send(Arg.Any<SendAppointmentConfirmationCommand>(), Arg.Any<CancellationToken>()).Returns(call =>
                new SendAppointmentConfirmationHandler(db, renderer, _notifications, prefs, new UnlimitedSmsAllowance(), realtime,
                    NullLogger<SendAppointmentConfirmationHandler>.Instance).Handle(call.Arg<SendAppointmentConfirmationCommand>(), default));
            sender.Send(Arg.Any<SendStaffBookingNotificationCommand>(), Arg.Any<CancellationToken>()).Returns(call =>
                new SendStaffBookingNotificationHandler(db, user, renderer, _notifications, prefs, realtime, TimeProvider.System,
                    NullLogger<SendStaffBookingNotificationHandler>.Instance).Handle(call.Arg<SendStaffBookingNotificationCommand>(), default));
            sender.Send(Arg.Any<SendAppointmentCreatedNotificationCommand>(), Arg.Any<CancellationToken>()).Returns(call =>
                new SendAppointmentCreatedNotificationHandler(db, renderer, _notifications, prefs, new UnlimitedSmsAllowance(), realtime,
                    NullLogger<SendAppointmentCreatedNotificationHandler>.Instance).Handle(call.Arg<SendAppointmentCreatedNotificationCommand>(), default));
            return new CreateAppointmentHandler(db, tenant, user, locker, _jobs, realtime, sender, Substitute.For<IPlanLimitService>(),
                    Substitute.For<IPaymentProvider>(), TimeProvider.System, Substitute.For<IBookingCapNotifier>())
                .Handle(new CreateAppointmentCommand(request), default);
        });
    }

    private void CaptureEmails() =>
        _notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.CompletedTask).AndDoes(call => _emails.Add((call.ArgAt<string>(0), call.ArgAt<string>(1))));

    private async Task Remind(Guid appointmentId, string type)
    {
        CaptureEmails();
        IAppSettings settings = Substitute.For<IAppSettings>();
        settings.BaseUrl.Returns("https://app.example.test");
        IClientPreferenceLinkTokens links = Substitute.For<IClientPreferenceLinkTokens>();
        links.Issue(default, default).ReturnsForAnyArgs("token");
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await new AppointmentReminderJob(_notifications, db, Substitute.For<IRealtimeNotifier>(), new UnlimitedSmsAllowance(), settings, links,
            _jobs, TimeProvider.System, NullLogger<AppointmentReminderJob>.Instance).SendReminderAsync(appointmentId, type);
    }

    private async Task<List<(NotificationRecipientType, NotificationChannel)>> Entries(Seeded s)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.StudioId);
        return (await db.NotificationLogs.ToListAsync()).Select(n => (n.RecipientType, n.Channel)).ToList();
    }

    private async Task<Guid> SeedAppointment(Seeded s, DateTime start)
    {
        await using AppDbContext db = fixture.CreateDbContext(s.StudioId);
        Appointment appointment = new()
        {
            StudioId = s.StudioId,
            ArtistId = s.ArtistId,
            ClientId = s.ClientId,
            Date = start,
            EndDate = start.AddHours(1),
            DurationMinutes = 60,
            Status = AppointmentStatus.Confirmed,
        };
        db.Appointments.Add(appointment);
        await db.SaveChangesAsync();
        return appointment.Id;
    }

    private async Task<Seeded> Seed()
    {
        string tag = Guid.NewGuid().ToString("N")[..10];
        Studio studio = new()
        {
            Name = $"Ink {tag}",
            Slug = $"ink-{tag}",
            City = "Tirana",
            OwnerEmail = $"owner-{tag}@example.test",
            CountryCode = "AL",
            Currency = "EUR",
            Timezone = "UTC",
            IsActive = true,
        };
        Artist artist = new() { StudioId = studio.Id, UserId = Guid.NewGuid(), FirstName = "Ari", LastName = "Kola", Email = $"artist-{tag}@example.test" };
        Client client = new() { StudioId = studio.Id, UserId = Guid.NewGuid(), FirstName = "Cli", LastName = "Ent", Email = $"client-{tag}@example.test" };
        await using AppDbContext seed = fixture.CreateDbContext(Guid.Empty);
        seed.Studios.Add(studio);
        seed.Artists.Add(artist);
        seed.Clients.Add(client);
        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            seed.ArtistSchedules.Add(new ArtistSchedule { StudioId = studio.Id, ArtistId = artist.Id, DayOfWeek = day, StartTime = TimeSpan.Zero, EndTime = new TimeSpan(23, 59, 0), IsAvailable = true });
            seed.StudioHours.Add(new StudioHours { StudioId = studio.Id, DayOfWeek = day, StartTime = TimeSpan.Zero, EndTime = new TimeSpan(23, 59, 0), IsOpen = true });
        }
        await seed.SaveChangesAsync();
        return new Seeded(studio.Id, studio.Name, studio.OwnerEmail!, artist.Id, artist.UserId!.Value, artist.Email,
            client.Id, client.UserId!.Value, client.Email);
    }
}
