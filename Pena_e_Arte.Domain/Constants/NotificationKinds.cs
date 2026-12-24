namespace Pena_e_Arte.Domain.Constants;

/// <summary>
/// W6: what a <see cref="Entities.NotificationLog"/> row was sent for, where something counts it (the monthly summary's
/// "reminders sent"). Null on every other row and on rows written before W6.
/// </summary>
public static class NotificationKinds
{
    public const string Reminder = "Reminder";

    /// <summary>PB2: the "get ready" email. Its own kind: one per appointment, and not one of the monthly summary's
    /// "reminders sent" (those are the appointment reminders a studio's plan pays for).</summary>
    public const string ReadinessReminder = "ReadinessReminder";

    /// <summary>CASH-PLANS: the first email about an unpaid month. The admin alert reads a failed one, because the seven
    /// days only start once it was accepted.</summary>
    public const string CashPlanEnded = "CashPlanEnded";

    /// <summary>The kind for an SMS-allowance fallback email (<c>SmsFallback.Path</c>): reminders stay reminders.</summary>
    public static string? ForPath(string path) => path is "AppointmentReminder" or "ManualReminder" ? Reminder : null;
}
