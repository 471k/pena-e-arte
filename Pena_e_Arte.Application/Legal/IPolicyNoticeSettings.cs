namespace Pena_e_Arte.Application.Legal;

/// <summary>
/// The switch and the pace of the notice before the Privacy Policy changes (PRIVACY-NOTICE), read from the
/// <c>PolicyNotice</c> config section. Without <see cref="EffectiveDate"/> there is no notice at all.
/// </summary>
public interface IPolicyNoticeSettings
{
    /// <summary>The day the new policy is published, a date in Tirana. Null = switched off.</summary>
    DateOnly? EffectiveDate { get; }

    /// <summary>Whether the job sends. The notice in the app doesn't wait for this.</summary>
    bool EmailsEnabled { get; }

    /// <summary>Notices in one UTC day, at least 1.</summary>
    int MaxEmailsPerDay { get; }

    /// <summary>No notice goes out once the platform's emails of that UTC day reach this. 0 = no ceiling.</summary>
    int PlatformDailyCeiling { get; }
}
