using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Notifications.Queries;

/// <summary>
/// The bell's badge (RT3): how many rows of the caller's own notification list were created after they last opened
/// it (<see cref="NotificationSeenMarker"/>). A realtime push only tells the app to ask again; the number is always
/// this answer, so a reload, a second tab or a missed push cannot make it wrong.
/// </summary>
public record GetUnreadNotificationCountQuery : IRequest<UnreadNotificationCountResponse>;

public class GetUnreadNotificationCountHandler(
    IAppDbContext db, ICurrentUser currentUser, ICurrentTenant tenant, TimeProvider time)
    : IRequestHandler<GetUnreadNotificationCountQuery, UnreadNotificationCountResponse>
{
    /// <summary>
    /// A user who has never opened the bell at this studio counts the last day only, so the first deploy of this
    /// count does not put a "9+" over everyone's whole history.
    /// </summary>
    internal static readonly TimeSpan NeverOpenedWindow = TimeSpan.FromDays(1);

    public async Task<UnreadNotificationCountResponse> Handle(
        GetUnreadNotificationCountQuery query, CancellationToken ct)
    {
        Guid studioKey = NotificationSeenScope.StudioKey(currentUser, tenant);

        DateTime? seenAt = await db.NotificationSeenMarkers
            .AsNoTracking()
            .Where(m => m.UserId == currentUser.UserId && m.StudioId == studioKey)
            .Select(m => (DateTime?)m.SeenAt)
            .FirstOrDefaultAsync(ct);

        DateTime since = seenAt ?? time.GetUtcNow().UtcDateTime - NeverOpenedWindow;

        IQueryable<NotificationLog> visible =
            await GetNotificationsHandler.VisibleRowsAsync(db, currentUser, recipientId: null, ct);

        int count = await visible.CountAsync(n => n.CreatedAt > since, ct);
        return new UnreadNotificationCountResponse(count);
    }
}

/// <summary>The query has no input; the caller and the studio come from the token.</summary>
public class GetUnreadNotificationCountValidator : AbstractValidator<GetUnreadNotificationCountQuery>
{
}
