using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Appointments;

/// <summary>What an automatic reminder that runs now should do.</summary>
public enum ReminderTiming
{
    /// <summary>Its time has come: send it.</summary>
    Due,

    /// <summary>The appointment was moved to a later time after this reminder was planned.</summary>
    TooEarly,

    /// <summary>The next reminder has taken over, or the appointment has begun.</summary>
    TooLate,
}

/// <summary>
/// The two automatic reminders of an appointment, 48 and 24 hours before it (STAFF-BOOKING, 26 Dec 2026). Booking and
/// rescheduling both plan them here. A reminder whose time has passed isn't planned at all: Hangfire runs such a job at
/// once, so a booking for tomorrow used to bring "in 48 hours" and "in 24 hours" together, minutes later.
/// </summary>
public static class AppointmentReminders
{
    public const string TwoDays = "48h";
    public const string OneDay = "24h";

    /// <summary>Room for two servers' clocks; a reminder is never planned to run early.</summary>
    private static readonly TimeSpan ClockTolerance = TimeSpan.FromMinutes(5);

    /// <summary>
    /// Plans both reminders for the appointment's present time and takes back the ones planned before. The new job ids are
    /// put on the appointment (null where the time has passed); the caller saves them.
    /// </summary>
    public static void Plan(IJobScheduler jobs, Appointment appointment, DateTime nowUtc)
    {
        if (appointment.ReminderJobId48h is not null || appointment.ReminderJobId24h is not null)
            jobs.CancelAppointmentJobs(appointment.ReminderJobId48h, appointment.ReminderJobId24h);

        PlanOne(jobs, appointment, TwoDays, nowUtc);
        PlanOne(jobs, appointment, OneDay, nowUtc);
    }

    /// <summary>Plans one of the two, or none when its time has passed. The caller saves the appointment.</summary>
    public static void PlanOne(IJobScheduler jobs, Appointment appointment, string type, DateTime nowUtc)
    {
        DateTime at = appointment.Date - LeadTime(type);
        string? jobId = at > nowUtc ? jobs.ScheduleAppointmentReminder(appointment.Id, type, at) : null;

        if (type == TwoDays) appointment.ReminderJobId48h = jobId;
        else appointment.ReminderJobId24h = jobId;
    }

    /// <summary>Asked by the job itself: a delay, or an appointment moved before rescheduling planned its reminders anew,
    /// can bring it at a time when its "in 48 hours" isn't true.</summary>
    public static ReminderTiming TimingOf(string type, DateTime appointmentDate, DateTime nowUtc)
    {
        TimeSpan ahead = appointmentDate - nowUtc;
        if (ahead > LeadTime(type) + ClockTolerance)
            return ReminderTiming.TooEarly;

        TimeSpan nextTakesOver = type == TwoDays ? LeadTime(OneDay) : TimeSpan.Zero;
        return ahead > nextTakesOver ? ReminderTiming.Due : ReminderTiming.TooLate;
    }

    private static TimeSpan LeadTime(string type) => TimeSpan.FromHours(type == TwoDays ? 48 : 24);
}
