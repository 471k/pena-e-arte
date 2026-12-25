namespace Pena_e_Arte.Domain.Enums;

/// <summary>Where one person's email about a legal text stands (PRIVACY-NOTICE).</summary>
public enum PolicyNoticeEmailState
{
    /// <summary>Not tried yet.</summary>
    Pending,

    /// <summary>Saved before the email provider is asked. Left like this by a run that stopped: tried again after an hour.</summary>
    Sending,

    Sent,

    /// <summary>The provider refused or didn't answer: tried again after an hour, a few times.</summary>
    Failed,

    /// <summary>No email for this person: the account is closed, or it was opened after the last email went out.</summary>
    NotNeeded,
}
