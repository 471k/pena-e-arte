namespace Pena_e_Arte.Contracts.Responses;

/// <summary>
/// OPT2: what the public email-preferences page shows. <see cref="Status"/> is one of
/// <see cref="EmailPreferencesLinkStates"/>. An expired link gets the studio's name and nothing else: the three
/// switches are null.
/// </summary>
public record EmailPreferencesByLinkResponse(
    string Status,
    string StudioName,
    bool? AutomaticReminderEmails,
    bool? StudioReminderEmails,
    bool? CampaignEmails);

public static class EmailPreferencesLinkStates
{
    public const string Active = "Active";
    public const string Expired = "Expired";
}
