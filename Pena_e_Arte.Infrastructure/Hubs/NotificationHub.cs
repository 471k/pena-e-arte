using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.SignalR;
using Microsoft.Extensions.Logging;

namespace Pena_e_Arte.Infrastructure.Hubs;

// In-app notifications for one studio. Who may join which group is decided once, in
// StudioGroupHub.JoinStudio / StudioGroups.ResolveAudience: the owner gets the notification row; the
// studio's artists and clients get its id and time only (see RealtimeNotifier) and ask the API
// whether the row is theirs.
[Authorize]
public class NotificationHub(ILogger<NotificationHub> logger) : StudioGroupHub(logger)
{
    /// <summary>Platform-wide notices for admins (not per studio).</summary>
    public const string AdminNotificationsGroup = "platform:admin-notifications";

    // Every role joins a studio group explicitly via JoinStudio, but an admin has no single
    // tenant studio to key a platform-wide notice off — so an admin connection auto-joins a
    // fixed group here, the same way TrafficHub's every connection auto-joins
    // "platform:traffic". No OnDisconnectedAsync override needed — SignalR removes a
    // disconnected connection from all of its groups automatically.
    public override async Task OnConnectedAsync()
    {
        string role = Context.User?.FindFirstValue(ClaimTypes.Role) ?? string.Empty;
        if (string.Equals(role, "admin", StringComparison.OrdinalIgnoreCase))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, AdminNotificationsGroup);
        }

        await base.OnConnectedAsync();
    }
}
