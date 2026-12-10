using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Queries;

public record GetClientStudioNotificationPreferencesQuery(Guid StudioId)
    : IRequest<ClientNotificationPreferencesResponse>;

public class GetClientStudioNotificationPreferencesHandler(
    IAppDbContext db,
    IIdentityService identity,
    ICurrentUser currentUser,
    ICurrentTenant tenant)
    : IRequestHandler<GetClientStudioNotificationPreferencesQuery, ClientNotificationPreferencesResponse>
{
    // InApp notices (e.g. an admin generating a referral code) have no email/SMS
    // equivalent and aren't opted out of — only these two are toggleable.
    private static readonly NotificationChannel[] PreferenceChannels =
        [NotificationChannel.Email, NotificationChannel.Sms];

    private static readonly NotificationChannel[] EmailOnly = [NotificationChannel.Email];

    // Only the notification types actually sent to clients — excludes owner-facing
    // types like IntakeFormSubmitted, ConsentFormSigned, DesignReviewed. The two reminder
    // emails (OPT1) are Email only: the reminder SMS is not a client preference.
    private static readonly (NotificationType Type, NotificationChannel[] Channels)[] ClientTypes =
    [
        (NotificationType.AppointmentCreated, PreferenceChannels),
        (NotificationType.AppointmentConfirmed, PreferenceChannels),
        (NotificationType.AppointmentCancelled, PreferenceChannels),
        (NotificationType.DepositCaptured, PreferenceChannels),
        (NotificationType.PaymentRefunded, PreferenceChannels),
        (NotificationType.AppointmentReminder, EmailOnly),
        (NotificationType.ManualReminder, EmailOnly),
    ];

    public async Task<ClientNotificationPreferencesResponse> Handle(
        GetClientStudioNotificationPreferencesQuery query, CancellationToken ct)
    {
        IReadOnlyList<Guid> tenantIds = await identity.GetTenantIdsAsync(currentUser.UserId, ct);
        if (!tenantIds.Contains(query.StudioId))
            throw new NotFoundException("Studio membership", query.StudioId);

        List<ClientNotificationPreference> saved = await db
            .ClientNotificationPreferences
            .Where(p => p.UserId == currentUser.UserId && p.StudioId == query.StudioId)
            .ToListAsync(ct);

        // OPT3: the sheet shows what the email link shows. The two reminder emails are read the way the reminder jobs
        // and the link page read them (a row the client set by link before they had an account counts; the latest
        // change wins), and the campaign switch is the Client row's MarketingOptIn.
        Client? client = await ClientStudioRow.FindAsync(db, tenant, currentUser.UserId, query.StudioId, ct);
        IReadOnlyDictionary<NotificationType, bool> reminders = await ClientReminderEmails.ReadAsync(
            db, currentUser.UserId, client?.Id ?? currentUser.UserId, query.StudioId, ct);

        List<NotificationPreferenceItem> items = [];
        foreach ((NotificationType type, NotificationChannel[] channels) in ClientTypes)
            foreach (NotificationChannel channel in channels)
            {
                bool isEnabled = reminders.TryGetValue(type, out bool reminderOn) && channel == NotificationChannel.Email
                    ? reminderOn
                    : saved.FirstOrDefault(p => p.Type == type && p.Channel == channel)?.IsEnabled ?? true;

                items.Add(new NotificationPreferenceItem(type.ToString(), channel.ToString(), isEnabled));
            }

        return new ClientNotificationPreferencesResponse(items, client?.MarketingOptIn);
    }
}
