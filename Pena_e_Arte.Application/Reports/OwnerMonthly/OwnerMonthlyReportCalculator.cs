using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Payments;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Reports.OwnerMonthly;

/// <summary>The three numbers of one studio's month, plus the activity check that decides the email.</summary>
public sealed record OwnerMonthlyFigures(
    int DepositsKeptCount,
    decimal DepositsKeptAmount,
    string Currency,
    int DepositsOtherCurrencyCount,
    int AfterHoursBookingsCount,
    int RemindersSentSms,
    int RemindersSentEmail,
    int AppointmentsInMonth);

/// <summary>
/// W6 (D27, E21): the monthly summary's definitions, recorded numbers only. The same words are in the Help article
/// <c>owner-monthly-summary</c> and the summary card's footnote:
/// <list type="bullet">
/// <item>Deposits kept: appointments dated in the month whose deposit ended Forfeited (no-show or late cancellation),
/// and what was kept of them (<c>RetainedAmount</c>, as the revenue summary sums it) in the studio currency; payments
/// in another currency are left out and counted. No forfeiture time is stored, so the appointment's date decides
/// the month.</item>
/// <item>Outside opening hours: appointments booked by a client or guest (<see cref="Appointment.BookedByClient"/>)
/// whose creation time, in the studio's time zone, falls outside that weekday's open <see cref="StudioHours"/>;
/// a closed day counts as outside. A studio with no hours set at all reads 0 (nothing to compare with).</item>
/// <item>Reminders sent: notification log rows of kind Reminder, sent successfully in the month, by channel.</item>
/// </list>
/// Every read goes through the tenant query filters: the caller sets the tenant to the studio first.
/// </summary>
public static class OwnerMonthlyReportCalculator
{
    /// <summary>The month's start and end (exclusive) as UTC instants, from the studio's local midnights.</summary>
    public static (DateTime StartUtc, DateTime EndUtc) MonthWindow(DateOnly month, string? timezone)
    {
        DateTime first = new(month.Year, month.Month, 1, 0, 0, 0, DateTimeKind.Unspecified);
        return (TimezoneUtils.StudioLocalToUtcForRules(first, timezone),
            TimezoneUtils.StudioLocalToUtcForRules(first.AddMonths(1), timezone));
    }

    /// <summary>True when no open opening-hours entry for that weekday covers the local time.</summary>
    public static bool IsOutsideOpeningHours(DateTime local, IReadOnlyCollection<StudioHours> hours)
    {
        TimeSpan time = local.TimeOfDay;
        return !hours.Any(h => h.IsOpen && h.DayOfWeek == local.DayOfWeek && time >= h.StartTime && time < h.EndTime);
    }

    public static async Task<OwnerMonthlyFigures> ComputeAsync(
        IAppDbContext db, Studio studio, DateOnly month, CancellationToken ct)
    {
        (DateTime start, DateTime end) = MonthWindow(month, studio.Timezone);

        int appointmentsInMonth = await db.Appointments
            .CountAsync(a => a.Date >= start && a.Date < end, ct);

        List<Guid> keptIds = await db.Appointments
            .Where(a => a.DepositStatus == DepositStatus.Forfeited && a.Date >= start && a.Date < end)
            .Select(a => a.Id)
            .ToListAsync(ct);

        List<Payment> keptPayments = keptIds.Count == 0
            ? []
            : await db.Payments
                .AsNoTracking()
                .Where(p => keptIds.Contains(p.AppointmentId)
                    && (p.Status == PaymentStatus.Paid || p.Status == PaymentStatus.Refunded)
                    && p.PaidAt != null)
                .ToListAsync(ct);
        string currency = studio.Currency;
        decimal keptAmount = keptPayments
            .Where(p => string.Equals(p.Currency, currency, StringComparison.OrdinalIgnoreCase))
            .Sum(p => p.RetainedAmount());
        int otherCurrency = keptPayments
            .Count(p => !string.Equals(p.Currency, currency, StringComparison.OrdinalIgnoreCase));

        List<StudioHours> hours = await db.StudioHours.AsNoTracking().ToListAsync(ct);
        List<DateTime> clientBookings = await db.Appointments
            .Where(a => a.BookedByClient && a.CreatedAt >= start && a.CreatedAt < end)
            .Select(a => a.CreatedAt)
            .ToListAsync(ct);
        int afterHours = hours.Count == 0
            ? 0
            : clientBookings.Count(c => IsOutsideOpeningHours(TimezoneUtils.ToStudioLocalForRules(c, studio.Timezone), hours));

        List<NotificationChannel> reminderChannels = await db.NotificationLogs
            .Where(n => n.Kind == NotificationKinds.Reminder && n.IsSuccess && n.SentAt >= start && n.SentAt < end)
            .Select(n => n.Channel)
            .ToListAsync(ct);

        return new OwnerMonthlyFigures(
            keptIds.Count,
            keptAmount,
            currency,
            otherCurrency,
            afterHours,
            reminderChannels.Count(c => c == NotificationChannel.Sms),
            reminderChannels.Count(c => c == NotificationChannel.Email),
            appointmentsInMonth);
    }
}
