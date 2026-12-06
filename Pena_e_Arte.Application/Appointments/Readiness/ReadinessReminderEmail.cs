using System.Globalization;
using System.Net;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Application.Appointments.Readiness;

/// <summary>
/// PB2: the "get ready" email a client gets about two days before a confirmed appointment that still has something
/// they can do in the app. It lists only those things, each with its link.
/// </summary>
public static class ReadinessReminderEmail
{
    public static string Subject(DateTime studioLocalStart) =>
        $"Get ready for your appointment on {studioLocalStart.ToString("ddd, dd MMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture)}";

    /// <param name="outstanding">The items the client can still do, already filtered (not satisfied, available).</param>
    /// <param name="hasAccount">False for a client booked as a guest or by the studio: the links need a sign-in, so
    /// the email says how to get one.</param>
    public static string Body(
        string clientFirstName, string studioName, DateTime studioLocalStart, Guid appointmentId,
        IReadOnlyList<AppointmentReadinessItemResponse> outstanding, string baseUrl, bool hasAccount)
    {
        string appointmentUrl = $"{baseUrl}/my-appointments/{appointmentId}";
        string items = string.Concat(outstanding.Select(item =>
            $"""<li><a href="{WebUtility.HtmlEncode(baseUrl + (item.Destination ?? $"/my-appointments/{appointmentId}"))}">{WebUtility.HtmlEncode(item.ActionLabel)}</a></li>"""));
        string account = hasAccount
            ? "You'll be asked to sign in first."
            : "You'll be asked to sign in first. No account yet? Create one with this email address and your appointment will be there.";

        return $"""
            <!DOCTYPE html>
            <html>
            <body style="font-family:sans-serif;color:#222;max-width:600px;margin:auto">
              <h2 style="color:#1a1a1a">A few things before your appointment</h2>
              <p>Hi {WebUtility.HtmlEncode(clientFirstName)},</p>
              <p>Your appointment at {WebUtility.HtmlEncode(studioName)} is on
              <strong>{studioLocalStart.ToString("dddd, dd MMMM yyyy 'at' HH:mm", CultureInfo.InvariantCulture)}</strong>.
              To be ready, please:</p>
              <ul>{items}</ul>
              <p style="margin:2em 0">
                <a href="{WebUtility.HtmlEncode(appointmentUrl)}"
                   style="background:#1a1a1a;color:#fff;padding:12px 24px;text-decoration:none;border-radius:4px">
                  Open your appointment
                </a>
              </p>
              <p style="font-size:0.85em;color:#666">{account} If you've already done these, you can ignore this email.</p>
              <hr/>
              <p style="font-size:0.85em;color:#666">TattooOS — Your Tattoo Studio</p>
            </body>
            </html>
            """;
    }
}
