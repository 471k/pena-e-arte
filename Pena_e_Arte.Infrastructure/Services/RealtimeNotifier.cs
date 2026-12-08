using Microsoft.AspNetCore.SignalR;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Hubs;

namespace Pena_e_Arte.Infrastructure.Services;

public class RealtimeNotifier(
    IHubContext<ScheduleHub> scheduleHub,
    IHubContext<DesignHub> designHub,
    IHubContext<NotificationHub> notificationHub,
    IHubContext<SupportHub> supportHub,
    IHubContext<ChatHub> chatHub) : IRealtimeNotifier
{
    private const string NotificationReceived = "NotificationReceived";

    private static readonly HashSet<string> DesignEvents =
    [
        "DesignUploaded", "DesignReviewed", "DesignRevisionExpired"
    ];

    /// <summary>
    /// What a client's connection is told about a new notification row: enough to ask the API
    /// "is this row in my list?" (GET /notifications scopes a client to their own rows), and nothing
    /// that describes anyone. Serialised as <c>{ id, sentAt }</c>.
    /// </summary>
    public sealed record ClientNotificationSignal(Guid Id, DateTime? SentAt);

    public async Task NotifyStudioAsync(Guid studioId, string eventName, object payload, CancellationToken ct)
    {
        IHubClients hub = eventName switch
        {
            NotificationReceived => notificationHub.Clients,
            _ when DesignEvents.Contains(eventName) => designHub.Clients,
            _ => scheduleHub.Clients
        };

        // Staff (owner, artist, admin): the full payload.
        await hub.Group(StudioGroups.Staff(studioId)).SendAsync(eventName, payload, ct);

        // The studio's clients: the event name, so their app refetches its own data through the API,
        // and never the payload, which is about whoever the event concerns (another client's name,
        // appointment, payment or design). See StudioGroups.
        IClientProxy clients = hub.Group(StudioGroups.ClientSignals(studioId));
        if (eventName == NotificationReceived && payload is NotificationLogResponse row)
            await clients.SendAsync(eventName, new ClientNotificationSignal(row.Id, row.SentAt), ct);
        else
            await clients.SendAsync(eventName, ct);
    }

    public async Task NotifyTicketAsync(Guid feedbackReportId, string eventName, object payload, CancellationToken ct) =>
        await supportHub.Clients.Group($"ticket:{feedbackReportId}").SendAsync(eventName, payload, ct);

    public async Task NotifyUserAsync(Guid userId, string eventName, object payload, CancellationToken ct) =>
        await chatHub.Clients.Group($"user:{userId}").SendAsync(eventName, payload, ct);

    public async Task NotifyAdminsAsync(string eventName, object payload, CancellationToken ct) =>
        await notificationHub.Clients.Group(NotificationHub.AdminNotificationsGroup).SendAsync(eventName, payload, ct);
}
