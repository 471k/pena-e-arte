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
    /// The events whose full payload the studio's artists receive: the ones the artist screens
    /// listened for on 8 December 2026 (frontend useSignalR: schedule, payment and design events).
    /// Every other event reaches the artists' group as its name only, so a new event tells artists
    /// nothing about anyone until it is added here on purpose. The handlers added later
    /// (AppointmentUpdated, AppointmentArtistAssigned, PaymentIntentCreated, RT3) only refetch, so
    /// the name is enough and they are not here. "NotificationReceived" must never be added:
    /// a notification row is addressed to one person (see <see cref="NotificationSignal"/>).
    /// </summary>
    private static readonly HashSet<string> ArtistPayloadEvents =
    [
        "AppointmentCreated", "AppointmentConfirmed", "AppointmentCompleted", "AppointmentNoShow",
        "AppointmentCancelled",
        "DepositCaptured", "PaymentAuthorized", "PaymentRefunded",
        "DesignUploaded", "DesignReviewed", "DesignRevisionExpired"
    ];

    /// <summary>
    /// What an artist's or a client's connection is told about a new notification row: enough to ask
    /// the API "is this row in my list?" (GET /notifications scopes an artist and a client to their
    /// own rows), and nothing that describes anyone. Serialised as <c>{ id, sentAt }</c>.
    /// </summary>
    public sealed record NotificationSignal(Guid Id, DateTime? SentAt);

    public async Task NotifyStudioAsync(Guid studioId, string eventName, object payload, CancellationToken ct)
    {
        IHubClients hub = eventName switch
        {
            NotificationReceived => notificationHub.Clients,
            _ when DesignEvents.Contains(eventName) => designHub.Clients,
            _ => scheduleHub.Clients
        };

        // Owner and admin: the full payload of every event.
        await hub.Group(StudioGroups.Owners(studioId)).SendAsync(eventName, payload, ct);

        // Everyone else gets, at most, this: the event name, so their app refetches its own data
        // through the API, and for a notification the row's id and time. Never the payload, which is
        // about whoever the event concerns (a client's name, appointment, payment or design).
        NotificationSignal? signal = eventName == NotificationReceived && payload is NotificationLogResponse row
            ? new NotificationSignal(row.Id, row.SentAt)
            : null;

        // The studio's artists: the payload of the events their screens use, the signal for the rest.
        // The notification check comes first so that no edit of the list can send them a row.
        IClientProxy artists = hub.Group(StudioGroups.Artists(studioId));
        if (eventName != NotificationReceived && ArtistPayloadEvents.Contains(eventName))
            await artists.SendAsync(eventName, payload, ct);
        else
            await SendSignalAsync(artists, eventName, signal, ct);

        // The studio's clients: the signal, always. See StudioGroups.
        await SendSignalAsync(hub.Group(StudioGroups.ClientSignals(studioId)), eventName, signal, ct);
    }

    private static Task SendSignalAsync(
        IClientProxy audience, string eventName, NotificationSignal? signal, CancellationToken ct) =>
        signal is null
            ? audience.SendAsync(eventName, ct)
            : audience.SendAsync(eventName, signal, ct);

    public async Task NotifyTicketAsync(Guid feedbackReportId, string eventName, object payload, CancellationToken ct) =>
        await supportHub.Clients.Group($"ticket:{feedbackReportId}").SendAsync(eventName, payload, ct);

    public async Task NotifyUserAsync(Guid userId, string eventName, object payload, CancellationToken ct) =>
        await chatHub.Clients.Group($"user:{userId}").SendAsync(eventName, payload, ct);

    public async Task NotifyAdminsAsync(string eventName, object payload, CancellationToken ct) =>
        await notificationHub.Clients.Group(NotificationHub.AdminNotificationsGroup).SendAsync(eventName, payload, ct);
}
