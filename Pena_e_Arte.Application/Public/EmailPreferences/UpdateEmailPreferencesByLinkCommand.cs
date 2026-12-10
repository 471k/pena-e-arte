using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Public.EmailPreferences;

/// <summary>
/// OPT2: saves the public email-preferences page. Writes exactly three things for the token's client at the token's
/// studio: the two reminder email rows (stored where the signed-in sheet reads them, see
/// <see cref="ClientReminderEmails.PreferenceOwnerId"/>) and <c>Client.MarketingOptIn</c>. An expired link saves
/// nothing (410).
/// </summary>
public record UpdateEmailPreferencesByLinkCommand(
    string Token,
    bool AutomaticReminderEmails,
    bool StudioReminderEmails,
    bool CampaignEmails) : IRequest;

public class UpdateEmailPreferencesByLinkHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IClientPreferenceLinkTokens tokens,
    TimeProvider clock,
    ILogger<UpdateEmailPreferencesByLinkHandler> logger)
    : IRequestHandler<UpdateEmailPreferencesByLinkCommand>
{
    public async Task Handle(UpdateEmailPreferencesByLinkCommand command, CancellationToken ct)
    {
        ClientPreferenceLinkCheck link = PreferenceLinkAccess.Verify(tokens, command.Token, logger);
        if (link.Status == ClientPreferenceLinkStatus.Expired)
        {
            logger.LogInformation(
                "Preference link expired for client {ClientId} at studio {StudioId}: nothing saved", link.ClientId, link.StudioId);
            throw new PreferenceLinkExpiredException();
        }

        Client? client = await PreferenceLinkAccess.FindClientAsync(db, tenant, link, ct);
        if (client is null)
        {
            logger.LogInformation(
                "Preference link for client {ClientId} at studio {StudioId}: client not found", link.ClientId, link.StudioId);
            throw new NotFoundException("Email preferences", "link");
        }

        Guid ownerId = ClientReminderEmails.PreferenceOwnerId(client.UserId, client.Id);
        List<ClientNotificationPreference> stored = await db.ClientNotificationPreferences
            .Where(p => p.UserId == ownerId
                        && p.StudioId == link.StudioId
                        && (p.Type == NotificationType.AppointmentReminder || p.Type == NotificationType.ManualReminder)
                        && p.Channel == NotificationChannel.Email)
            .ToListAsync(ct);

        DateTime now = clock.GetUtcNow().UtcDateTime;
        Set(stored, ownerId, link.StudioId, NotificationType.AppointmentReminder, command.AutomaticReminderEmails, now);
        Set(stored, ownerId, link.StudioId, NotificationType.ManualReminder, command.StudioReminderEmails, now);

        client.MarketingOptIn = command.CampaignEmails;
        client.UpdatedAt = now;

        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "Email preferences saved through the preference link for client {ClientId} at studio {StudioId}",
            client.Id, link.StudioId);
    }

    private void Set(
        List<ClientNotificationPreference> stored, Guid ownerId, Guid studioId, NotificationType type, bool enabled,
        DateTime now)
    {
        // OPT3: every save stamps UpdatedAt, so the latest change wins against a row under the client's other id.
        ClientNotificationPreference? row = stored.FirstOrDefault(p => p.Type == type);
        if (row is not null)
        {
            row.IsEnabled = enabled;
            row.UpdatedAt = now;
            return;
        }

        db.ClientNotificationPreferences.Add(new ClientNotificationPreference
        {
            UserId = ownerId,
            StudioId = studioId,
            Type = type,
            Channel = NotificationChannel.Email,
            IsEnabled = enabled,
            UpdatedAt = now,
        });
    }
}

public class UpdateEmailPreferencesByLinkValidator : AbstractValidator<UpdateEmailPreferencesByLinkCommand>
{
    public UpdateEmailPreferencesByLinkValidator()
    {
        RuleFor(x => x.Token).PreferenceLinkToken();
    }
}
