using Microsoft.AspNetCore.Http.Connections;
using Pena_e_Arte.Infrastructure.Hubs;

namespace Pena_e_Arte.API.Extensions;

/// <summary>
/// Maps every SignalR hub, in one place, with the same connection options.
/// <para><b>RT4:</b> a hub connection used to outlive the access token it was opened with: the token is checked once,
/// at connect, so a connection stayed open (and kept receiving the studio's events) for as long as the socket lived,
/// hours after the token expired, and after the account was signed out. With
/// <see cref="HttpConnectionDispatcherOptions.CloseOnAuthenticationExpiration"/> the server closes the connection when
/// its token expires (checked once a second); the app then reconnects with its current, renewed token and joins its
/// groups again (createHubConnection's accessTokenFactory, useSignalR's re-join).</para>
/// </summary>
public static class HubEndpointExtensions
{
    public static IEndpointRouteBuilder MapAppHubs(this IEndpointRouteBuilder app)
    {
        app.MapHub<ScheduleHub>("/hubs/schedule", CloseAtTokenExpiry);
        app.MapHub<DesignHub>("/hubs/design", CloseAtTokenExpiry);
        app.MapHub<NotificationHub>("/hubs/notification", CloseAtTokenExpiry);
        app.MapHub<SupportHub>("/hubs/support", CloseAtTokenExpiry);
        app.MapHub<TrafficHub>("/hubs/traffic", CloseAtTokenExpiry);
        app.MapHub<ChatHub>("/hubs/chat", CloseAtTokenExpiry);
        return app;
    }

    /// <summary>RT4: the connection is closed when the access token it was opened with expires.</summary>
    public static void CloseAtTokenExpiry(HttpConnectionDispatcherOptions options) =>
        options.CloseOnAuthenticationExpiration = true;
}
