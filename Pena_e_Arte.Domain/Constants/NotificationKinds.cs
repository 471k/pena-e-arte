namespace Pena_e_Arte.Domain.Constants;

/// <summary>
/// W6: what a <see cref="Entities.NotificationLog"/> row was sent for, where something counts it (the monthly summary's
/// "reminders sent"). Null on every other row and on rows written before W6.
/// </summary>
public static class NotificationKinds
{
    public const string Reminder = "Reminder";

    /// <summary>The kind for an SMS-allowance fallback email (<c>SmsFallback.Path</c>): reminders stay reminders.</summary>
    public static string? ForPath(string path) => path is "AppointmentReminder" or "ManualReminder" ? Reminder : null;
}
