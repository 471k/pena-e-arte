namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// W6 (D27, E21): one studio's monthly summary, computed once on the 1st and stored, so the email and the app always
/// show the same recorded numbers and a later run never rewrites history (only an admin re-run overwrites, audited).
/// <see cref="Month"/> is the first day of the month in the studio's time zone. No estimates: every number is a count
/// or sum of recorded rows (definitions in <c>OwnerMonthlyReportCalculator</c> and the Help article, word for word).
/// </summary>
public class OwnerMonthlyReport : TenantEntity
{
    public DateOnly Month { get; set; }

    /// <summary>Appointments of the month whose deposit was kept (no-show or late cancellation).</summary>
    public int DepositsKeptCount { get; set; }

    /// <summary>What the studio kept of those deposits, in <see cref="Currency"/> (payments in another currency are
    /// left out and counted in <see cref="DepositsOtherCurrencyCount"/>).</summary>
    public decimal DepositsKeptAmount { get; set; }

    public string Currency { get; set; } = string.Empty;

    public int DepositsOtherCurrencyCount { get; set; }

    /// <summary>Bookings made by a client or guest while the studio was closed (outside that weekday's hours).</summary>
    public int AfterHoursBookingsCount { get; set; }

    public int RemindersSentSms { get; set; }

    public int RemindersSentEmail { get; set; }

    public DateTime GeneratedAt { get; set; }

    public DateTime? EmailedAt { get; set; }
}
