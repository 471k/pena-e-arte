using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Sessions;

/// <summary>PB3: the devices the caller is signed in on. Only their own, only live ones; this device first.</summary>
public record GetMySessionsQuery : IRequest<IReadOnlyList<UserSessionResponse>>;

public class GetMySessionsHandler(
    IAppDbContext db,
    ICurrentUser currentUser,
    IRequestSessionContext requestSession,
    TimeProvider time)
    : IRequestHandler<GetMySessionsQuery, IReadOnlyList<UserSessionResponse>>
{
    public async Task<IReadOnlyList<UserSessionResponse>> Handle(GetMySessionsQuery query, CancellationToken ct)
    {
        Guid userId = currentUser.UserId;
        // Someone acting as a studio has no session of their own here, and the admin's devices are not theirs to see.
        if (userId == Guid.Empty || currentUser.IsImpersonating) return [];

        DateTime now = time.GetUtcNow().UtcDateTime;
        Guid? currentSessionId = requestSession.SessionId;

        List<UserSession> sessions = await db.UserSessions
            .AsNoTracking()
            .Where(s => s.UserId == userId && s.RevokedAt == null && s.ExpiresAt > now)
            .ToListAsync(ct);

        return sessions
            .OrderByDescending(s => s.Id == currentSessionId)
            .ThenByDescending(s => s.LastUsedAt)
            .Select(s => new UserSessionResponse(
                s.Id,
                s.DeviceLabel,
                DateTime.SpecifyKind(s.CreatedAt, DateTimeKind.Utc),
                DateTime.SpecifyKind(s.LastUsedAt, DateTimeKind.Utc),
                s.Id == currentSessionId))
            .ToList();
    }
}
