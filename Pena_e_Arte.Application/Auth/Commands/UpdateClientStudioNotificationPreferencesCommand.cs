using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Auth.Commands;

/// <param name="CampaignEmails">OPT3: the campaign email switch (<c>Client.MarketingOptIn</c> on the caller's client
/// row at the studio). Null leaves it unchanged (an older open tab sends none).</param>
public record UpdateClientStudioNotificationPreferencesCommand(
    Guid StudioId,
    List<NotificationPreferenceItem> Preferences,
    bool? CampaignEmails = null)
    : IRequest<Unit>;

public class UpdateClientStudioNotificationPreferencesHandler(
    IAppDbContext db,
    IIdentityService identity,
    ICurrentUser currentUser,
    ICurrentTenant tenant,
    TimeProvider clock,
    ILogger<UpdateClientStudioNotificationPreferencesHandler> logger)
    : IRequestHandler<UpdateClientStudioNotificationPreferencesCommand, Unit>
{
    private static readonly string[] ClientTypeNames =
    [
        nameof(NotificationType.AppointmentCreated),
        nameof(NotificationType.AppointmentConfirmed),
        nameof(NotificationType.AppointmentCancelled),
        nameof(NotificationType.DepositCaptured),
        nameof(NotificationType.PaymentRefunded),
        nameof(NotificationType.AppointmentReminder),
        nameof(NotificationType.ManualReminder),
    ];

    // OPT1: the two reminder emails are Email only; the reminder SMS is not a client preference.
    private static readonly string[] EmailOnlyTypeNames =
    [
        nameof(NotificationType.AppointmentReminder),
        nameof(NotificationType.ManualReminder),
    ];

    public async Task<Unit> Handle(
        UpdateClientStudioNotificationPreferencesCommand command, CancellationToken ct)
    {
        IReadOnlyList<Guid> tenantIds = await identity.GetTenantIdsAsync(currentUser.UserId, ct);
        if (!tenantIds.Contains(command.StudioId))
            throw new NotFoundException("Studio membership", command.StudioId);

        List<ClientNotificationPreference> existing = await db
            .ClientNotificationPreferences
            .Where(p => p.UserId == currentUser.UserId && p.StudioId == command.StudioId)
            .ToListAsync(ct);

        // OPT3: every row written is stamped, so this change wins against an older row set through the email link.
        DateTime now = clock.GetUtcNow().UtcDateTime;
        foreach (NotificationPreferenceItem item in command.Preferences)
        {
            // Only persist client-facing types — ignore anything outside the allowed set.
            if (!ClientTypeNames.Contains(item.Type)) continue;
            if (EmailOnlyTypeNames.Contains(item.Type) && item.Channel != nameof(NotificationChannel.Email)) continue;

            NotificationType type = Enum.Parse<NotificationType>(item.Type);
            NotificationChannel channel = Enum.Parse<NotificationChannel>(item.Channel);

            ClientNotificationPreference? pref = existing
                .FirstOrDefault(p => p.Type == type && p.Channel == channel);

            if (pref is null)
            {
                db.ClientNotificationPreferences.Add(new ClientNotificationPreference
                {
                    UserId = currentUser.UserId,
                    StudioId = command.StudioId,
                    Type = type,
                    Channel = channel,
                    IsEnabled = item.IsEnabled,
                    UpdatedAt = now,
                });
            }
            else
            {
                pref.IsEnabled = item.IsEnabled;
                pref.UpdatedAt = now;
            }
        }

        if (command.CampaignEmails is bool campaignEmails)
        {
            // The same opt-out the email link and one-click unsubscribe set.
            Client? client = await ClientStudioRow.FindAsync(db, tenant, currentUser.UserId, command.StudioId, ct);
            if (client is null)
            {
                logger.LogInformation(
                    "Campaign email switch not saved for user {UserId} at studio {StudioId}: no client record there",
                    currentUser.UserId, command.StudioId);
            }
            else if (client.MarketingOptIn != campaignEmails)
            {
                client.MarketingOptIn = campaignEmails;
                client.UpdatedAt = now;
            }
        }

        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}

public class UpdateClientStudioNotificationPreferencesValidator
    : AbstractValidator<UpdateClientStudioNotificationPreferencesCommand>
{
    private static readonly string[] ValidTypes = Enum.GetNames<NotificationType>();

    // InApp notices have no email/SMS equivalent and aren't opted out of — only
    // these two are settable preference channels.
    private static readonly string[] ValidChannels =
        [nameof(NotificationChannel.Email), nameof(NotificationChannel.Sms)];

    public UpdateClientStudioNotificationPreferencesValidator()
    {
        RuleFor(x => x.StudioId).NotEmpty();

        RuleFor(x => x.Preferences)
            .NotNull()
            .Must(p => p.Count is > 0 and <= 64)
            .WithMessage("Preferences must contain between 1 and 64 items.");

        RuleForEach(x => x.Preferences).ChildRules(item =>
        {
            item.RuleFor(p => p.Type)
                .Must(t => ValidTypes.Contains(t))
                .WithMessage($"Type must be one of: {string.Join(", ", ValidTypes)}.");

            item.RuleFor(p => p.Channel)
                .Must(c => ValidChannels.Contains(c))
                .WithMessage($"Channel must be one of: {string.Join(", ", ValidChannels)}.");
        });
    }
}
