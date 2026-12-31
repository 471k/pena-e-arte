using FluentAssertions;
using MediatR;
using NSubstitute;
using Pena_e_Arte.Application.Appointments;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Appointments;

/// <summary>
/// STAFF-BOOKING (26 Dec 2026): no automatic reminder goes out for a time that has passed, and a moved appointment's
/// reminders move with it. Before, a booking for tomorrow planned both in the past, and Hangfire ran them at once.
/// </summary>
public class AppointmentRemindersTests
{
    private static readonly DateTime Now = new(2027, 3, 10, 12, 0, 0, DateTimeKind.Utc);

    private readonly IJobScheduler _jobs = Substitute.For<IJobScheduler>();

    public AppointmentRemindersTests() =>
        _jobs.ScheduleAppointmentReminder(default, default!, default).ReturnsForAnyArgs(call => $"job-{call.ArgAt<string>(1)}");

    [Theory]
    [InlineData(72, true, true)]
    [InlineData(49, true, true)]
    [InlineData(48, false, true)]
    [InlineData(47, false, true)]
    [InlineData(25, false, true)]
    [InlineData(24, false, false)]
    [InlineData(23, false, false)]
    [InlineData(1, false, false)]
    public void OnlyRemindersWhoseTimeIsAhead_ArePlanned(int hoursAhead, bool twoDays, bool oneDay)
    {
        Appointment appointment = new() { Date = Now.AddHours(hoursAhead) };

        AppointmentReminders.Plan(_jobs, appointment, Now);

        appointment.ReminderJobId48h.Should().Be(twoDays ? "job-48h" : null);
        appointment.ReminderJobId24h.Should().Be(oneDay ? "job-24h" : null);
        _jobs.Received(twoDays ? 1 : 0).ScheduleAppointmentReminder(appointment.Id, "48h", new DateTimeOffset(appointment.Date.AddHours(-48)));
        _jobs.Received(oneDay ? 1 : 0).ScheduleAppointmentReminder(appointment.Id, "24h", new DateTimeOffset(appointment.Date.AddHours(-24)));
        _jobs.DidNotReceiveWithAnyArgs().CancelAppointmentJobs(default, default); // nothing was planned before
    }

    [Fact]
    public void PlannedAgain_TheOldOnesAreTakenBack_AlsoWhenOnlyOneWasPlanned()
    {
        Appointment appointment = new() { Date = Now.AddHours(30), ReminderJobId24h = "old-24" };

        AppointmentReminders.Plan(_jobs, appointment, Now);

        _jobs.Received(1).CancelAppointmentJobs(null, "old-24");
        appointment.ReminderJobId24h.Should().Be("job-24h");
    }

    [Theory]
    [InlineData("48h", 47.99, ReminderTiming.Due)]
    [InlineData("48h", 30, ReminderTiming.Due)] // late after an outage: still two days for a reader
    [InlineData("48h", 24, ReminderTiming.TooLate)] // the other one takes over
    [InlineData("48h", 240, ReminderTiming.TooEarly)] // moved to a later day
    [InlineData("24h", 23.99, ReminderTiming.Due)]
    [InlineData("24h", 1, ReminderTiming.Due)]
    [InlineData("24h", 0, ReminderTiming.TooLate)]
    [InlineData("24h", -2, ReminderTiming.TooLate)]
    [InlineData("24h", 26, ReminderTiming.TooEarly)]
    public void AReminderThatRunsAtTheWrongTime_KnowsIt(string type, double hoursAhead, ReminderTiming expected) =>
        AppointmentReminders.TimingOf(type, Now.AddHours(hoursAhead), Now).Should().Be(expected);

    // ── Rescheduling ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(96, "job-48h", "job-24h")]
    [InlineData(30, null, "job-24h")]
    [InlineData(20, null, null)]
    public async Task AMovedAppointment_GetsRemindersForItsNewTime(int hoursAhead, string? twoDays, string? oneDay)
    {
        (FakeDbContext db, Guid studioId, Appointment appointment) = Seed();

        await Reschedule(db, studioId, appointment.Id, Now.AddHours(hoursAhead));

        _jobs.Received(1).CancelAppointmentJobs("old-48", "old-24");
        Appointment moved = db.Appointments.Single();
        (moved.ReminderJobId48h, moved.ReminderJobId24h).Should().Be((twoDays, oneDay));
        if (twoDays is not null)
            _jobs.Received(1).ScheduleAppointmentReminder(appointment.Id, "48h", new DateTimeOffset(Now.AddHours(hoursAhead - 48)));
    }

    [Fact]
    public async Task ARefusedMove_KeepsTheReminders()
    {
        (FakeDbContext db, Guid studioId, Appointment appointment) = Seed();
        db.StudioClosures.Add(new StudioClosure { StudioId = studioId, StartDate = Now.Date.AddDays(4), EndDate = Now.Date.AddDays(4) });
        await db.SaveChangesAsync();

        await ((Func<Task>)(() => Reschedule(db, studioId, appointment.Id, Now.AddDays(4)))).Should().ThrowAsync<BusinessRuleViolationException>();

        _jobs.DidNotReceiveWithAnyArgs().CancelAppointmentJobs(default, default);
        db.Appointments.Single().ReminderJobId48h.Should().Be("old-48");
    }

    private Task Reschedule(FakeDbContext db, Guid studioId, Guid id, DateTime start)
    {
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(studioId);
        return new RescheduleAppointmentHandler(db, tenant, FakeCurrentUser.Owner(), Substitute.For<IRealtimeNotifier>(),
                Substitute.For<ISender>(), _jobs, new FixedTimeProvider(new DateTimeOffset(Now)))
            .Handle(new RescheduleAppointmentCommand(id, new RescheduleAppointmentRequest(start, 60, null)), default);
    }

    private static (FakeDbContext Db, Guid StudioId, Appointment Appointment) Seed()
    {
        FakeDbContext db = FakeDbContext.Create();
        Guid studioId = Guid.NewGuid();
        Guid artistId = Guid.NewGuid();
        OpenSchedule.Seed(db, studioId, artistId);
        Appointment appointment = new()
        {
            StudioId = studioId,
            ArtistId = artistId,
            ClientId = Guid.NewGuid(),
            Date = Now.AddDays(10),
            EndDate = Now.AddDays(10).AddHours(1),
            DurationMinutes = 60,
            Status = AppointmentStatus.Confirmed,
            ReminderJobId48h = "old-48",
            ReminderJobId24h = "old-24",
        };
        db.Appointments.Add(appointment);
        db.SaveChanges();
        return (db, studioId, appointment);
    }
}
