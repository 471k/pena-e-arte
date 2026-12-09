using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Sessions;

/// <summary>
/// SESS1: the first line of every handler that hands new tokens to a caller who is already signed in (the studio
/// switch, the join-invite accept, starting a support view). A device that signed out keeps a valid access token for
/// a few minutes; this refuses it with 401 before the handler changes anything (a new Client row, a role swap, a
/// closed solo studio, an impersonation session). <see cref="IIdentityService.IssueTokensForTenantAsync"/> checks
/// again, so a switch or accept handler that forgets this still issues nothing, but only this check comes before the
/// handler's own writes.
/// </summary>
public static class LiveSessionGuard
{
    public static async Task EnsureCallerSessionLiveAsync(this IIdentityService identity, Guid userId, CancellationToken ct)
    {
        if (await identity.IsCallerSessionEndedAsync(userId, ct))
            throw new SessionEndedException();
    }
}
