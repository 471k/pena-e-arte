namespace Pena_e_Arte.Contracts.Responses;

/// <param name="Preferences">The client's notification switches at the studio.</param>
/// <param name="CampaignEmails">OPT3: the campaign email switch (<c>Client.MarketingOptIn</c>, the same opt-out the email
/// link and one-click unsubscribe set). Null when the caller has no client record at this studio.</param>
public record ClientNotificationPreferencesResponse(
    List<NotificationPreferenceItem> Preferences,
    bool? CampaignEmails = null);
