using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// Records a client's opt-in/opt-out preference for a specific notification
/// type and channel from a specific studio.
/// No global query filter — scoped by (UserId, StudioId) in every query, since a
/// client may hold preferences for studios that are not their active JWT tenant.
/// </summary>
public class ClientNotificationPreference
{
    public Guid Id { get; init; } = Guid.NewGuid();

    /// <summary>
    /// Whose preference this is: the client's Identity user id. OPT2 (9 Dec 2026): a client with no account (added
    /// by the studio, so <c>Client.UserId</c> is null) can now set the two reminder emails through the signed link in
    /// their emails; their rows carry the <c>Client</c> row's id here instead. Both are random v4 Guids, so the two
    /// kinds never collide. See <c>ClientReminderEmails.PreferenceOwnerId</c>; no column was added (no migration).
    /// </summary>
    public Guid UserId { get; set; }
    public Guid StudioId { get; set; }
    public NotificationType Type { get; set; }
    public NotificationChannel Channel { get; set; }
    public bool IsEnabled { get; set; } = true;
}
