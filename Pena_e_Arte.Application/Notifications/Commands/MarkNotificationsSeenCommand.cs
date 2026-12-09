using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Notifications.Commands;

/// <summary>
/// The caller opened their notifications (the bell's panel or the full list): everything created up to now counts
/// as seen, and the unread count (<see cref="Queries.GetUnreadNotificationCountQuery"/>) drops to zero (RT3).
/// </summary>
public record MarkNotificationsSeenCommand : IRequest;

public class MarkNotificationsSeenHandler(
    IAppDbContext db, ICurrentUser currentUser, ICurrentTenant tenant, TimeProvider time)
    : IRequestHandler<MarkNotificationsSeenCommand>
{
    public async Task Handle(MarkNotificationsSeenCommand command, CancellationToken ct)
    {
        Guid studioKey = NotificationSeenScope.StudioKey(currentUser, tenant);
        DateTime now = time.GetUtcNow().UtcDateTime;

        NotificationSeenMarker? marker = await db.NotificationSeenMarkers
            .FirstOrDefaultAsync(m => m.UserId == currentUser.UserId && m.StudioId == studioKey, ct);

        if (marker is not null)
        {
            marker.MarkSeen(now);
            await db.SaveChangesAsync(ct);
            return;
        }

        db.NotificationSeenMarkers.Add(NotificationSeenMarker.Create(currentUser.UserId, studioKey, now));
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Another tab of the same person created the marker at the same moment (unique index on user and
            // studio). Its time is as good as ours: nothing to do.
        }
    }
}

/// <summary>The command has no input; the caller and the studio come from the token.</summary>
public class MarkNotificationsSeenValidator : AbstractValidator<MarkNotificationsSeenCommand>
{
}
