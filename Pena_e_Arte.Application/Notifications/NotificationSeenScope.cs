using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Notifications;

/// <summary>
/// Which list a <see cref="Domain.Entities.NotificationSeenMarker"/> is about. A studio member's list is the studio
/// they are signed in to; an admin's list is platform-wide (every studio's admin rows), so it has one marker, keyed
/// by <see cref="Guid.Empty"/>.
/// </summary>
internal static class NotificationSeenScope
{
    public static Guid StudioKey(ICurrentUser currentUser, ICurrentTenant tenant) =>
        currentUser.Role == "admin" ? Guid.Empty : tenant.StudioId;
}
