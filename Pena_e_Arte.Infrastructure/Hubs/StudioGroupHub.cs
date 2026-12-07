using System.Security.Claims;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace Pena_e_Arte.Infrastructure.Hubs;

/// <summary>
/// Base for every hub that broadcasts to a studio. <see cref="JoinStudio"/> lives here, once, so the
/// role check in <see cref="StudioGroups.ResolveAudience"/> cannot be forgotten on one hub (the 26 July
/// tenant check had to be copied into three hubs; the role check that was missing until 7 December
/// was missing from all three).
/// <para>
/// /hubs paths are exempt from TenantMiddleware (see TenantMiddleware.ExemptPrefixes), so
/// ICurrentUser/ICurrentTenant are never populated for hub invocations; claims are read directly
/// from Context.User.
/// </para>
/// </summary>
public abstract class StudioGroupHub(ILogger logger) : Hub
{
    public async Task JoinStudio(string studioId)
    {
        if (!Guid.TryParse(studioId, out Guid requestedStudioId)) return;

        StudioAudience audience = StudioGroups.ResolveAudience(Context.User, requestedStudioId);
        switch (audience)
        {
            case StudioAudience.Staff:
                await Groups.AddToGroupAsync(Context.ConnectionId, StudioGroups.Staff(requestedStudioId));
                break;

            case StudioAudience.Client:
                await Groups.AddToGroupAsync(Context.ConnectionId, StudioGroups.ClientSignals(requestedStudioId));
                break;

            default:
                // Ids only: no name, email or role-holder detail.
                logger.LogInformation(
                    "Realtime studio group join refused on {Hub}: user_id {UserId}, tenant_id {TenantId}, requested studio {RequestedStudioId}",
                    GetType().Name,
                    Context.User?.FindFirstValue(ClaimTypes.NameIdentifier),
                    Context.User?.FindFirstValue("tenant_id"),
                    requestedStudioId);
                break;
        }
    }

    public async Task LeaveStudio(string studioId)
    {
        if (!Guid.TryParse(studioId, out Guid requestedStudioId)) return;

        // Leaving is always safe, and a connection is only ever in one of the two.
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, StudioGroups.Staff(requestedStudioId));
        await Groups.RemoveFromGroupAsync(Context.ConnectionId, StudioGroups.ClientSignals(requestedStudioId));
    }
}
