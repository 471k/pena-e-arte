using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.Contracts.Requests;

/// <param name="Preferences">The switches to save.</param>
/// <param name="CampaignEmails">OPT3: the campaign email switch. Null (an older open tab) leaves it unchanged.</param>
public record UpdateClientNotificationPreferencesRequest(
    List<NotificationPreferenceItem> Preferences,
    bool? CampaignEmails = null);
