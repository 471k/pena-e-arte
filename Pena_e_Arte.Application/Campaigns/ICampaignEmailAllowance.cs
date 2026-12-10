namespace Pena_e_Arte.Application.Campaigns;

/// <summary>
/// CMP1: the one place that says how many campaign emails a studio has used this calendar month (UTC) and how many
/// its plan leaves. SendCampaignHandler asks before it queues a campaign (422 when too large) and SendCampaignJob
/// asks again before the first email, because time passes between the two. A campaign larger than what is left is
/// refused whole: never half-sent.
/// <para>Allowance: the plan's <c>MaxCampaignEmailsPerMonth</c>. CMP3 (RUN6): null, or no subscription or plan,
/// means 0 (fail closed; null meant unlimited before). The plan validators require a value when campaigns are on.
/// The feature gate
/// (<c>Plan.AllowMarketingCampaigns</c>) is the caller's first check and is not repeated here.</para>
/// <para>Used = what the campaigns themselves record (campaign emails write no NotificationLog row): the
/// DeliveredCount of every campaign that finished this month, plus the RecipientCount of every campaign that is
/// queued or sending now, so two campaigns sent one after the other cannot both spend the same allowance. Two
/// send clicks in the same instant can still both pass (the accepted race of PlanLimitService).</para>
/// <para>Tenant isolation: reads Campaigns through the global tenant filter and compares StudioId as well. The
/// studio must be the current tenant; a Hangfire job sets it first (as WaitlistNotificationExpiryJob does).</para>
/// </summary>
public interface ICampaignEmailAllowance
{
    /// <summary>Usage for <paramref name="studioId"/> this UTC month. <paramref name="excludeCampaignId"/> is the
    /// campaign being checked, so its own reservation (it is already Sending when the job runs) is not counted
    /// against itself.</summary>
    Task<CampaignEmailUsage> GetUsageAsync(Guid studioId, Guid? excludeCampaignId = null, CancellationToken ct = default);
}

/// <summary><paramref name="Limit"/> is always a number (CMP3: there is no "unlimited"). <paramref name="Used"/> is
/// never negative.</summary>
public sealed record CampaignEmailUsage(int Limit, int Used)
{
    /// <summary>Emails left this month. Never below zero.</summary>
    public int Remaining => Math.Max(0, Limit - Used);

    /// <summary>True when a campaign of <paramref name="emails"/> emails fits in what is left (exactly at the
    /// limit still fits).</summary>
    public bool Allows(int emails) => emails <= Remaining;

    /// <summary>The owner's message when a campaign does not fit. Counts only: no names, no addresses.</summary>
    public static string RefusalMessage(int emails, int remaining) =>
        $"This campaign would send {Emails(emails)}; your plan has {remaining} left this month.";

    private static string Emails(int count) => count == 1 ? "1 email" : $"{count} emails";
}
