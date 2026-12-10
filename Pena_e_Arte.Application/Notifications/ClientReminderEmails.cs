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
/// for studios that are not their active tenant), so the read is keyed explicitly on the client and the studio id
/// of the appointment or reminder being sent. Nothing here bypasses a filter.</para>
/// <para>OPT2 (9 Dec 2026): the signed link in each reminder email lets every client change these two, account or
/// not. A client with no account keeps their rows under the Client row's id (<see cref="PreferenceOwnerId"/>).</para>
/// </summary>
public static class ClientReminderEmails
{
    /// <summary>The two client-facing reminder email types a client can turn off. Email channel only.</summary>
    public static readonly NotificationType[] Types =
        [NotificationType.AppointmentReminder, NotificationType.ManualReminder];

    /// <summary>
    /// The id a client's preference rows are stored under: their Identity user id when they have an account (the
    /// signed-in sheet and the link then share the same rows), otherwise the Client row's id.
    /// </summary>
    public static Guid PreferenceOwnerId(Guid? clientUserId, Guid clientId) => clientUserId ?? clientId;

    /// <summary>
    /// True when the reminder email of <paramref name="type"/> may go to this client from this studio. No stored row
    /// means on, exactly as before OPT1. A client with an account who set it through the link while they had none
    /// still has that row under the client id; OPT3: when both exist, the one changed last wins (on a tie, the
    /// account's row, the rule before OPT3).
    /// </summary>
    public static async Task<bool> IsOnAsync(
        IAppDbContext db, Guid? clientUserId, Guid clientId, Guid studioId, NotificationType type, CancellationToken ct)
    {
        IReadOnlyDictionary<NotificationType, bool> state = await ReadAsync(db, clientUserId, clientId, studioId, ct);
        return state[type];
    }

    /// <summary>Both reminder emails' current state for this client at this studio (true = on).</summary>
    public static async Task<IReadOnlyDictionary<NotificationType, bool>> ReadAsync(
        IAppDbContext db, Guid? clientUserId, Guid clientId, Guid studioId, CancellationToken ct)
    {
        Guid accountOwner = PreferenceOwnerId(clientUserId, clientId);

        // Plain comparisons rather than Contains over a list: the enum is stored as a string through a converter.
        List<StoredPreference> rows = await db.ClientNotificationPreferences
            .AsNoTracking()
            .Where(p => (p.UserId == accountOwner || p.UserId == clientId)
                        && p.StudioId == studioId
                        && (p.Type == NotificationType.AppointmentReminder || p.Type == NotificationType.ManualReminder)
                        && p.Channel == NotificationChannel.Email)
            .Select(p => new StoredPreference(p.UserId, p.Type, p.IsEnabled, p.UpdatedAt))
            .ToListAsync(ct);

        Dictionary<NotificationType, bool> state = [];
        foreach (NotificationType type in Types)
        {
            StoredPreference? accountRow = clientUserId is Guid uid
                ? rows.FirstOrDefault(r => r.OwnerId == uid && r.Type == type)
                : null;
            StoredPreference? clientRow = rows.FirstOrDefault(r => r.OwnerId == clientId && r.Type == type);
            state[type] = Latest(accountRow, clientRow)?.IsEnabled ?? true;
        }

        return state;
    }

    /// <summary>OPT3: the row changed last; the account's row on a tie (and when only one exists, that one).</summary>
    private static StoredPreference? Latest(StoredPreference? accountRow, StoredPreference? clientRow)
    {
        if (accountRow is null) return clientRow;
        if (clientRow is null) return accountRow;
        return clientRow.UpdatedAt > accountRow.UpdatedAt ? clientRow : accountRow;
    }

    /// <summary>
    /// The footer line of a reminder email: the signed link to this client's email preferences at this studio
    /// (<see cref="ClientPreferenceLinks.PageUrl"/>). Works with or without an account and without signing in.
    /// </summary>
    public static string FooterHtml(string preferencesPageUrl) =>
        $"""<p style="font-size:0.85em;color:#666">Don't want reminder emails from this studio? <a href="{WebUtility.HtmlEncode(preferencesPageUrl)}">Change your email preferences</a>.</p>""";

    private sealed record StoredPreference(Guid OwnerId, NotificationType Type, bool IsEnabled, DateTime UpdatedAt);
}
