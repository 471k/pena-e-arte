namespace Pena_e_Arte.Contracts.Requests;

/// <summary>OPT2: reads the email-preferences page. The token travels in the body, never in a URL the server logs.</summary>
public record EmailPreferencesLinkRequest(string Token);

/// <summary>
/// OPT2: saves the email-preferences page. Each switch is true for "send me these". Only these three exist on the
/// page: confirmations, changes, cancellations and receipts always go and are not a preference.
/// </summary>
public record UpdateEmailPreferencesByLinkRequest(
    string Token,
    bool AutomaticReminderEmails,
    bool StudioReminderEmails,
    bool CampaignEmails);
