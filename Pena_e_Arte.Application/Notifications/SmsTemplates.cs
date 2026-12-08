using System.Globalization;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Notifications;

/// <summary>
/// Every text message the app writes itself, in one place, so one guard test
/// (<c>SmsTemplateSegmentTests</c>) renders each real template and checks that it stays inside one SMS
/// segment: GSM-7 characters only, at most 160 of them. One character outside GSM-7 (an em dash, an en
/// dash, a curly quote) turns the whole message into Unicode at 70 characters a segment, and the SMS
/// provider bills two or three segments for what looks like one message. The owner's own free text (a
/// manual reminder) is not a template and is not here.
/// </summary>
public static class SmsTemplates
{
    private const string LongDate = "dddd, dd MMMM yyyy 'at' HH:mm";
    private const string ShortDate = "ddd dd MMM 'at' HH:mm";

    /// <param name="timeLabel">"48 hours" or "24 hours".</param>
    /// <param name="localDate">The appointment in the studio's wall-clock time.</param>
    public static string AppointmentReminder(string timeLabel, DateTime localDate) =>
        $"Reminder: Your tattoo session is in {timeLabel}, {localDate.ToString(ShortDate, CultureInfo.InvariantCulture)}. Reply STOP to opt out.";

    /// <summary>What a manual reminder says when its sender wrote no text of their own. The sender's own
    /// text is theirs and is not a template.</summary>
    /// <param name="localAppointmentDate">The linked appointment in the studio's wall-clock time, or null
    /// for a reminder with no appointment.</param>
    public static string ManualReminderDefaultText(
        string recipientName, string studioName, DateTime? localAppointmentDate) =>
        localAppointmentDate is DateTime localDate
            ? $"Hi {recipientName}, reminder from {studioName}: your appointment is " +
              localDate.ToString(ShortDate, CultureInfo.InvariantCulture) + "."
            : $"Hi {recipientName}, this is a reminder from {studioName}.";

    /// <summary>The opt-out notice every manual reminder carries as an SMS, whoever wrote its text. (An
    /// email sent in place of the SMS carries the message without it.)</summary>
    public static string WithOptOutNotice(string message) => $"{message} Reply STOP to opt out.";

    public static string Aftercare(string clientFirstName, string studioName) =>
        $"Hi {clientFirstName}, thanks for your session at {studioName}! " +
        "Keep it covered 2-4h, wash gently, moisturise twice daily, avoid sun/water for 2 weeks.";

    public static string AppointmentCancelled(
        CancellationReason? reason, string clientFirstName, string studioName, DateTime localDate)
    {
        string dateText = localDate.ToString(LongDate, CultureInfo.InvariantCulture);
        return reason switch
        {
            CancellationReason.StudioDeclined =>
                $"Hi {clientFirstName}, sorry, {studioName} can't take your booking request for {dateText}.",
            CancellationReason.ClientCancelled =>
                $"Hi {clientFirstName}, your cancellation is confirmed: your appointment at {studioName} on {dateText} has been cancelled.",
            _ =>
                $"Hi {clientFirstName}, your appointment at {studioName} on {dateText} has been cancelled.",
        };
    }

    public static string AppointmentConfirmed(string clientFirstName, string studioName, DateTime localDate) =>
        $"Hi {clientFirstName}, your tattoo appointment at " +
        $"{studioName} on {localDate:dd MMM yyyy 'at' HH:mm} is confirmed. " +
        $"See you soon!";

    public static string AppointmentCreated(string clientFirstName, string studioName, DateTime localDate) =>
        $"Hi {clientFirstName}, your booking request at {studioName} " +
        $"on {localDate.ToString(LongDate, CultureInfo.InvariantCulture)} has been received and is pending confirmation.";

    /// <param name="awaitingConfirmation">True while the appointment is still a request the studio has not
    /// confirmed.</param>
    /// <param name="amountFormatted"><c>MoneyText.FormatWithReference</c>: "100.00 EUR", or
    /// "100.00 EUR (9,074 ALL)" for an Albanian EUR studio.</param>
    /// <remarks>"your request", not "your appointment request": with the lek in brackets and a long date
    /// the longer wording took 167 places, two segments.</remarks>
    public static string DepositCaptured(
        bool awaitingConfirmation, string clientFirstName, string amountFormatted, DateTime localDate)
    {
        string appointmentDate = localDate.ToString(LongDate, CultureInfo.InvariantCulture);
        return awaitingConfirmation
            ? $"Hi {clientFirstName}, your deposit of {amountFormatted} for your request " +
              $"on {appointmentDate} has been received. The studio will confirm soon."
            : $"Hi {clientFirstName}, your deposit of {amountFormatted} " +
              $"for your appointment on {appointmentDate} has been received. See you soon!";
    }

    /// <param name="amountFormatted"><c>MoneyText.FormatWithReference</c>, as in
    /// <see cref="DepositCaptured"/>.</param>
    public static string PaymentRefunded(string clientFirstName, string amountFormatted) =>
        $"Hi {clientFirstName}, a refund of {amountFormatted} " +
        $"has been processed. Allow 3-5 business days for it to appear.";
}
