using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Entities;

/// <summary>
/// CMP2: one row per client of a campaign. CMP3 (RUN6): claim before send. SendCampaignJob writes the row as
/// <see cref="CampaignRecipientStatus.Sending"/> in its own save BEFORE calling the email provider, then marks it Sent
/// or Failed. A re-run of the job (crash, deploy, Hangfire retry) skips Sending, Sent and Unknown rows, so nobody gets
/// the same campaign twice even when the record of a send failed after the email went out; a Sending row older than
/// an hour becomes Unknown (see <see cref="CampaignRecipientStatus"/>). Unique on (CampaignId, ClientId). Ids only: no
/// email address is stored. Campaigns are email-only, so there is no channel column. Tenant-scoped through the global
/// filter like Campaign itself.
/// </summary>
public class CampaignRecipient : TenantEntity
{
    public Guid CampaignId { get; set; }
    public Guid ClientId { get; set; }

    /// <summary>CMP3: Sending (claimed), Sent, Failed or Unknown. Rows from before CMP3 are Sent.</summary>
    public CampaignRecipientStatus Status { get; set; } = CampaignRecipientStatus.Sent;

    /// <summary>When the email was handed to the email provider (job's TimeProvider, UTC). CMP3: while the row is
    /// Sending, Failed or Unknown, when it was last claimed (the column is required, and no email is known to have
    /// gone out).</summary>
    public DateTime SentAt { get; set; }
}
