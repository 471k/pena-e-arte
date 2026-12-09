namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// When a user last opened their notifications at one studio (RT3, 9 December 2026). The bell's unread count is the
/// number of rows in that user's own notification list created after this time, so the badge is the server's answer
/// and not a count of pushes the tab happened to receive.
///
/// Not tenant-scoped, like <see cref="UserOnboardingState"/>: it belongs to the user. Every read and write is by the
/// caller's own <see cref="UserId"/> and the studio they are signed in to (an admin's platform-wide list uses
/// <see cref="Guid.Empty"/>), so a marker never says anything about another person.
/// </summary>
public class NotificationSeenMarker
{
    private NotificationSeenMarker() { }

    public Guid Id { get; private set; } = Guid.NewGuid();
    public Guid UserId { get; private set; }
    public Guid StudioId { get; private set; }
    public DateTime SeenAt { get; private set; }

    public static NotificationSeenMarker Create(Guid userId, Guid studioId, DateTime seenAt) =>
        new() { UserId = userId, StudioId = studioId, SeenAt = seenAt };

    /// <summary>Moves the marker forward only: a slow request from another tab never brings old rows back.</summary>
    public void MarkSeen(DateTime seenAt)
    {
        if (seenAt > SeenAt)
            SeenAt = seenAt;
    }
}
