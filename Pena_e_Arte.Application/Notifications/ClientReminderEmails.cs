using System.Net;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Notifications;

/// <summary>
/// OPT1 (8 Dec 2026): a client can turn off two reminder emails per studio, the automatic 48h/24h reminder
/// (<see cref="NotificationType.AppointmentReminder"/>) and the email a studio's manual reminder sends when its
/// SMS can't go (<see cref="NotificationType.ManualReminder"/>). Both are on unless the client turned them off.
/// Only these two types are read here: confirmations, cancellations, receipts and refunds always go.
/// <para><c>client_notification_preferences</c> has no tenant query filter by design (a client holds preferences
/// for studios that are not their active tenant), so the read is keyed explicitly on the client's user id and the
/// studio id of the appointment or reminder being sent. Nothing here bypasses a filter.</para>
/// </summary>
public static class ClientReminderEmails
{
    /// <summary>The two client-facing reminder email types a client can turn off. Email channel only.</summary>
    public static readonly NotificationType[] Types =
        [NotificationType.AppointmentReminder, NotificationType.ManualReminder];

    /// <summary>
    /// True when the reminder email of <paramref name="type"/> may go to this client from this studio. A client with
    /// no account (<paramref name="clientUserId"/> null: booked as a guest or added by the studio) can't hold a
    /// preference, and a client with no stored row gets the email, exactly as before OPT1.
    /// </summary>
    public static async Task<bool> IsOnAsync(
        IAppDbContext db, Guid? clientUserId, Guid studioId, NotificationType type, CancellationToken ct)
    {
        if (clientUserId is null) return true;

        bool? enabled = await db.ClientNotificationPreferences
            .AsNoTracking()
            .Where(p => p.UserId == clientUserId.Value
                        && p.StudioId == studioId
                        && p.Type == type
                        && p.Channel == NotificationChannel.Email)
            .Select(p => (bool?)p.IsEnabled)
            .FirstOrDefaultAsync(ct);

        return enabled ?? true;
    }

    /// <summary>
    /// The client's notification settings for one studio: My Studios with that studio's sheet open. A signed-out
    /// client goes through the sign-in page and comes back here (the app's <c>?redirect=</c> return-to).
    /// </summary>
    public static string PreferencesUrl(string baseUrl, Guid studioId) =>
        $"{baseUrl.TrimEnd('/')}/my-studios?notifications={studioId}";

    /// <summary>
    /// The footer line of a reminder email: a link to the client's notification settings for this studio. Empty
    /// for a client with no account, who has no settings page to sign in to.
    /// </summary>
    public static string FooterHtml(string baseUrl, Guid studioId, bool hasAccount) =>
        hasAccount
            ? $"""<p style="font-size:0.85em;color:#666">Don't want reminder emails from this studio? <a href="{WebUtility.HtmlEncode(PreferencesUrl(baseUrl, studioId))}">Change your notification settings</a>.</p>"""
            : string.Empty;
}
