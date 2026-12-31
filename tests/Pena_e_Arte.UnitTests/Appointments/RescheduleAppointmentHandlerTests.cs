using FluentAssertions;
using MediatR;
using NSubstitute;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Appointments;

public class RescheduleAppointmentHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly IRealtimeNotifier _realtime = Substitute.For<IRealtimeNotifier>();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();
    private readonly Guid _studioId = Guid.NewGuid();
    private readonly Guid _artistId = Guid.NewGuid();

    public RescheduleAppointmentHandlerTests()
    {
        _tenant.StudioId.Returns(_studioId);
        _currentUser.Role.Returns("artist");
        // The save now checks the artist is working at the new time; these tests aren't about that.
        OpenSchedule.Seed(_db, _studioId, _artistId);
    }

    private RescheduleAppointmentHandler CreateSut() => new(_db, _tenant, _currentUser, _realtime, _sender, _jobs, TimeProvider.System);

    [Fact]
    public async Task Handle_PendingAppointment_UpdatesDateAndDuration()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Pending);
        // A fixed 10:00 UTC: "now + 5 days" ran past the studio's 23:59 closing (Europe/Tirane) whenever
        // the suite ran after ~22:00 UTC.
        DateTime newDate = DateTime.UtcNow.Date.AddDays(5).AddHours(10);

        var result = await CreateSut().Handle(
            new RescheduleAppointmentCommand(id, new RescheduleAppointmentRequest(newDate, 90, null)), default);

        result.Date.Should().Be(newDate);
        result.DurationMinutes.Should().Be(90);
    }

    [Fact]
    public async Task Handle_ConfirmedAppointment_UpdatesDateAndDuration()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Confirmed);
        // A fixed 10:00 UTC: "now + 3 days" ran past the studio's 23:59 closing (Europe/Tirane) whenever
        // the suite ran after ~22:00 UTC.
        DateTime newDate = DateTime.UtcNow.Date.AddDays(3).AddHours(10);

        var result = await CreateSut().Handle(
            new RescheduleAppointmentCommand(id, new RescheduleAppointmentRequest(newDate, 60, "moved")), default);

        result.Date.Should().Be(newDate);
    }

    [Fact]
    public async Task Handle_ValidReschedule_NotifiesRealtime()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Pending);

        await CreateSut().Handle(
            new RescheduleAppointmentCommand(id,
                new RescheduleAppointmentRequest(DateTime.UtcNow.Date.AddDays(4).AddHours(10), 60, null)), default);

        await _realtime.Received(1)
            .NotifyStudioAsync(_studioId, "AppointmentUpdated", Arg.Any<object>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public void Command_ExposesAuditProperties()
    {
        Guid appointmentId = Guid.NewGuid();
        IAuditableCommand command = new RescheduleAppointmentCommand(appointmentId,
            new RescheduleAppointmentRequest(DateTime.UtcNow.Date.AddDays(1).AddHours(10), 60, null));

        command.AuditAction.Should().Be("Appointment.Rescheduled");
        command.AuditTargetType.Should().Be("Appointment");
        command.AuditTargetId.Should().Be(appointmentId);
    }

    [Fact]
    public async Task Handle_AppointmentNotFound_ThrowsNotFoundException()
    {
        Func<Task> act = () => CreateSut().Handle(
            new RescheduleAppointmentCommand(Guid.NewGuid(),
                new RescheduleAppointmentRequest(DateTime.UtcNow.Date.AddDays(1).AddHours(10), 60, null)), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_CancelledAppointment_ThrowsBusinessRuleViolationException()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Cancelled);

        Func<Task> act = () => CreateSut().Handle(
            new RescheduleAppointmentCommand(id,
                new RescheduleAppointmentRequest(DateTime.UtcNow.Date.AddDays(1).AddHours(10), 60, null)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("*Cancelled*");
    }

    [Fact]
    public async Task Handle_CompletedAppointment_ThrowsBusinessRuleViolationException()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Completed);

        Func<Task> act = () => CreateSut().Handle(
            new RescheduleAppointmentCommand(id,
                new RescheduleAppointmentRequest(DateTime.UtcNow.Date.AddDays(1).AddHours(10), 60, null)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("*Completed*");
    }

    [Fact]
    public async Task Handle_SlotConflict_ThrowsSlotAlreadyBookedException()
    {
        Guid id = await SeedAppointment(AppointmentStatus.Pending);
        DateTime conflictDate = DateTime.UtcNow.Date.AddDays(10).AddHours(10);
        await SeedConflictingAppointment(conflictDate);

        Func<Task> act = () => CreateSut().Handle(
            new RescheduleAppointmentCommand(id,
                new RescheduleAppointmentRequest(conflictDate, 60, null)), default);

        await act.Should().ThrowAsync<SlotAlreadyBookedException>();
    }

    // ── Studio-choice (unassigned) reschedule ───────────────────────────────

    private Guid SeedActiveArtistWithFullSchedule()
    {
        Artist artist = new()
        {
            StudioId = _studioId,
            FirstName = "Any",
            LastName = "Artist",
            Email = $"{Guid.NewGuid()}@artist.test",
        };
        _db.Artists.Add(artist);
        _db.SaveChanges();

        foreach (DayOfWeek day in Enum.GetValues<DayOfWeek>())
        {
            _db.ArtistSchedules.Add(new ArtistSchedule
            {
                ArtistId = artist.Id,
                StudioId = _studioId,
                DayOfWeek = day,
                StartTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromHours(23).Add(TimeSpan.FromMinutes(59)),
                IsAvailable = true,
            });

            // Studio-wide hours gate (added alongside ArtistSchedule, 2026-09-09) — same
            // wide-open-every-day seeding so it never spuriously narrows availability here.
            _db.StudioHours.Add(new StudioHours
            {
                StudioId = _studioId,
                DayOfWeek = day,
                StartTime = TimeSpan.Zero,
                EndTime = TimeSpan.FromHours(23).Add(TimeSpan.FromMinutes(59)),
                IsOpen = true,
            });
        }
        _db.SaveChanges();
        return artist.Id;
    }

    private async Task<Guid> SeedUnassignedAppointment(AppointmentStatus status, DateTime date)
    {
        Appointment appointment = new()
        {
            StudioId = _studioId,
            ArtistId = null,
            ClientId = Guid.NewGuid(),
            Date = date,
            EndDate = date.AddHours(1),
            DurationMinutes = 60,
            Status = status,
            DepositStatus = DepositStatus.Pending,
        };
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return appointment.Id;
    }

    // Fixed 09:00 times: UtcNow + N days crosses the studio's midnight late in the UTC day, and a
    // slot past midnight is refused since G-1.
    [Fact]
    public async Task Handle_UnassignedAppointment_ArtistAvailableAtNewTime_Succeeds()
    {
        SeedActiveArtistWithFullSchedule();
        Guid id = await SeedUnassignedAppointment(AppointmentStatus.Pending, DateTime.UtcNow.Date.AddDays(2).AddHours(9));
        DateTime newDate = DateTime.UtcNow.Date.AddDays(5).AddHours(9);

        var result = await CreateSut().Handle(
            new RescheduleAppointmentCommand(id, new RescheduleAppointmentRequest(newDate, 60, null)), default);

        result.Date.Should().Be(newDate);
        result.ArtistId.Should().BeNull();
    }

    [Fact]
    public async Task Handle_UnassignedAppointment_NoArtistAvailableAtNewTime_ThrowsSlotAlreadyBookedException()
    {
        // No active artist seeded at all — nothing is ever available.
        Guid id = await SeedUnassignedAppointment(AppointmentStatus.Pending, DateTime.UtcNow.Date.AddDays(2).AddHours(9));
        DateTime newDate = DateTime.UtcNow.Date.AddDays(5).AddHours(9);

        Func<Task> act = () => CreateSut().Handle(
            new RescheduleAppointmentCommand(id, new RescheduleAppointmentRequest(newDate, 60, null)), default);

        await act.Should().ThrowAsync<SlotAlreadyBookedException>();
    }

    [Fact]
    public async Task Handle_TwoUnassignedAppointmentsAtOverlappingTimes_DoNotSpuriouslyConflict()
    {
        // Regression: a.ArtistId == appointment.ArtistId (both null) must never be used as a
        // literal comparison — two different unassigned appointments overlapping in time is
        // not a real conflict, since neither has actually claimed an artist resource yet.
        SeedActiveArtistWithFullSchedule();
        DateTime date = DateTime.UtcNow.Date.AddDays(5).AddHours(9);
        Guid id = await SeedUnassignedAppointment(AppointmentStatus.Pending, DateTime.UtcNow.Date.AddDays(2).AddHours(9));
        await SeedUnassignedAppointment(AppointmentStatus.Pending, date);

        var result = await CreateSut().Handle(
            new RescheduleAppointmentCommand(id, new RescheduleAppointmentRequest(date, 60, null)), default);

        result.Date.Should().Be(date);
    }

    // ── Client self-reschedule ───────────────────────────────────────────────

    private Guid SeedClientAsCurrentUser()
    {
        Guid userId = Guid.NewGuid();
        Client client = new() { StudioId = _studioId, UserId = userId, FirstName = "A", LastName = "B", Email = "a@b.com" };
        _db.Clients.Add(client);
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
        _currentUser.Role.Returns("client");
        _currentUser.UserId.Returns(userId);
        return client.Id;
    }

    private async Task<Guid> SeedAppointmentForClient(AppointmentStatus status, Guid clientId, DateTime date)
    {
        Appointment appointment = new()
        {
            StudioId = _studioId,
            ArtistId = _artistId,
            ClientId = clientId,
            Date = date,
            EndDate = date.AddHours(2),
            DurationMinutes = 120,
            Status = status,
            DepositStatus = DepositStatus.Pending
        };
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return appointment.Id;
    }

    [Fact]
    public async Task Handle_ClientReschedulesOutsideNoticeWindow_Succeeds()
    {
        Guid clientId = SeedClientAsCurrentUser();
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddDays(5));

        var result = await CreateSut().Handle(
            new RescheduleAppointmentCommand(id,
                new RescheduleAppointmentRequest(DateTime.UtcNow.Date.AddDays(6).AddHours(10), 60, null)), default);

        result.DurationMinutes.Should().Be(60);
    }

    [Fact]
    public async Task Handle_ClientReschedulesInsideNoticeWindow_ThrowsBusinessRuleViolationException()
    {
        Guid clientId = SeedClientAsCurrentUser();
        // Only 2 hours' notice — inside the 24h platform default window.
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddHours(2));

        Func<Task> act = () => CreateSut().Handle(
            new RescheduleAppointmentCommand(id,
                new RescheduleAppointmentRequest(DateTime.UtcNow.Date.AddDays(3).AddHours(10), 60, null)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("*contact the studio directly*");
    }

    [Fact]
    public async Task Handle_ClientReschedulesInsideCustomNoticeWindow_RespectsDepositRule()
    {
        Guid clientId = SeedClientAsCurrentUser();
        _db.DepositRules.Add(new DepositRule
        {
            StudioId = _studioId,
            Name = "Strict",
            AmountFixed = 50m,
            IsActive = true,
            CancellationWindowHours = 72,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        // 48 hours' notice — outside the 24h platform default, but inside this studio's 72h rule.
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, clientId, DateTime.UtcNow.AddHours(48));

        Func<Task> act = () => CreateSut().Handle(
            new RescheduleAppointmentCommand(id,
                new RescheduleAppointmentRequest(DateTime.UtcNow.Date.AddDays(4).AddHours(10), 60, null)), default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>()
            .WithMessage("*72 hours*");
    }

    [Fact]
    public async Task Handle_ClientReschedulesAnotherClientsAppointment_ThrowsNotFoundException()
    {
        SeedClientAsCurrentUser();
        Guid id = await SeedAppointmentForClient(AppointmentStatus.Confirmed, Guid.NewGuid(), DateTime.UtcNow.AddDays(5));

        Func<Task> act = () => CreateSut().Handle(
            new RescheduleAppointmentCommand(id,
                new RescheduleAppointmentRequest(DateTime.UtcNow.Date.AddDays(6).AddHours(10), 60, null)), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_StaffReschedulesInsideClientNoticeWindow_StillSucceeds()
    {
        // Regression: staff reschedule must be completely unaffected by the client
        // notice-window check, even for an imminent appointment.
        Guid id = await SeedAppointment(AppointmentStatus.Confirmed, DateTime.UtcNow.AddHours(1));

        // Tomorrow 10:00 UTC, not "now + 3 h": that ran past the studio's 23:59 closing whenever the
        // suite ran between about 20:00 and 21:00 UTC (CI on PR #358, 12 Nov 2026).
        var result = await CreateSut().Handle(
            new RescheduleAppointmentCommand(id,
                new RescheduleAppointmentRequest(DateTime.UtcNow.Date.AddDays(1).AddHours(10), 60, null)), default);

        result.DurationMinutes.Should().Be(60);
    }

    private Task<Guid> SeedAppointment(AppointmentStatus status) =>
        SeedAppointment(status, DateTime.UtcNow.AddDays(1));

    private async Task<Guid> SeedAppointment(AppointmentStatus status, DateTime date)
    {
        Appointment appointment = new()
        {
            StudioId = _studioId,
            ArtistId = _artistId,
            ClientId = Guid.NewGuid(),
            Date = date,
            EndDate = date.AddHours(2),
            DurationMinutes = 120,
            Status = status,
            DepositStatus = DepositStatus.Pending
        };
        _db.Appointments.Add(appointment);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return appointment.Id;
    }

    private async Task SeedConflictingAppointment(DateTime date)
    {
        _db.Appointments.Add(new Appointment
        {
            StudioId = _studioId,
            ArtistId = _artistId,
            ClientId = Guid.NewGuid(),
            Date = date,
            EndDate = date.AddHours(2),
            DurationMinutes = 120,
            Status = AppointmentStatus.Confirmed,
            DepositStatus = DepositStatus.Pending
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }
}
