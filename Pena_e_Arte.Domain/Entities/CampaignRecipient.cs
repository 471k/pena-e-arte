namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// CMP2: one row per client a campaign email was sent to, written by SendCampaignJob right after that send
/// succeeds (never before: a failed send is retried on the next run). A re-run of the job (crash, deploy,
/// Hangfire retry) skips every client with a row, so nobody gets the same campaign twice. Unique on
/// (CampaignId, ClientId). Ids only: no email address is stored. Campaigns are email-only, so there is no
/// channel column. Tenant-scoped through the global filter like Campaign itself.
/// </summary>
public class CampaignRecipient : TenantEntity
{
    public Guid CampaignId { get; set; }
    public Guid ClientId { get; set; }

    /// <summary>When the email was handed to the email provider (job's TimeProvider, UTC).</summary>
    public DateTime SentAt { get; set; }
}
