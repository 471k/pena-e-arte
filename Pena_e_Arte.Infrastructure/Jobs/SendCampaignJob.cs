using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Campaigns;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Fan-out for one campaign send — enqueued once per SendCampaignCommand call (not a
/// recurring/cron job). Re-resolves the audience at send time (not the RecipientCount
/// snapshot SendCampaignHandler wrote) so a client who opts out between the send click and
/// this job actually running is never emailed. Every email carries a per-client signed
/// unsubscribe link (IMarketingOptOutSigner) — clicking it flips Client.MarketingOptIn to
/// false via WithdrawMarketingOptInCommand.
///
/// Verified against NotificationService/EmailRenderer: this codebase's Resend integration
/// has no client-side throttle of its own (one EmailSendAsync call per SendEmailAsync, no
/// batching wrapper) — the small per-recipient delay below is this job's own pacing, not a
/// pre-existing primitive being reused.
///
/// CMP1: before the first email, the plan's monthly campaign-email allowance is checked again
/// (ICampaignEmailAllowance; SendCampaignHandler checked it when the owner clicked Send, but time passes
/// before this runs: the month can end, the plan can change, the audience can grow). A campaign that no
/// longer fits is not sent at all: Status Failed with FailureReason set to the owner's message. The check
/// reads Campaigns through the tenant filter, so the campaign's studio is set as the tenant for that one
/// read and cleared straight after (as WaitlistNotificationExpiryJob does).
/// </summary>
public class SendCampaignJob(
    IAppDbContext db,
    INotificationService notifications,
    IMarketingOptOutSigner unsubscribeSigner,
    ICampaignEmailAllowance allowance,
    ICurrentTenant tenant,
    TimeProvider clock,
    ILogger<SendCampaignJob> logger)
{
    private static readonly TimeSpan ThrottleDelay = TimeSpan.FromMilliseconds(200);

    public async Task RunAsync(Guid campaignId, CancellationToken ct = default)
    {
        // IgnoreQueryFilters(): Hangfire job, no ambient tenant scope. The bypass drops the soft-delete half of
        // the filter too, so DeletedAt == null is restated: a deleted scheduled campaign must not go out. No
        // code deletes a campaign yet (17 Nov 2026); every ordinary read is covered by the global filter, so
        // this is the one read that would have been missed the day campaign delete is added.
        Campaign? campaign = await db.Campaigns.IgnoreQueryFilters()
            .FirstOrDefaultAsync(c => c.Id == campaignId && c.DeletedAt == null, ct);

        if (campaign is null)
        {
            logger.LogWarning("SendCampaignJob {CampaignId}: skipped, campaign not found or deleted", campaignId);
            return;
        }

        int delivered = 0;
        try
        {
            List<Client> audience = await db.ResolveCampaignAudienceAsync(campaign, ct);
            campaign.RecipientCount = audience.Count;

            CampaignEmailUsage usage;
            tenant.SetTenant(campaign.StudioId);
            try
            {
                usage = await allowance.GetUsageAsync(campaign.StudioId, campaign.Id, ct);
            }
            finally
            {
                tenant.ClearTenant();
            }

            if (!usage.Allows(audience.Count))
            {
                int remaining = usage.Remaining ?? 0;
                campaign.Status = CampaignStatus.Failed;
                campaign.DeliveredCount = 0;
                campaign.FailureReason = CampaignEmailUsage.RefusalMessage(audience.Count, remaining);
                campaign.UpdatedAt = clock.GetUtcNow().UtcDateTime;
                await db.SaveChangesAsync(ct);
                logger.LogWarning(
                    "SendCampaignJob {CampaignId}: refused, nothing sent. {Recipients} emails, {Remaining} left this month for studio {StudioId}",
                    campaignId, audience.Count, remaining, campaign.StudioId);
                return;
            }

            foreach (Client client in audience)
            {
                try
                {
                    string unsubscribeToken = unsubscribeSigner.Sign(client.Id);
                    string unsubscribeUrl = $"https://tattooos.co/unsubscribe?token={unsubscribeToken}";
                    string body = campaign.BodyHtml +
                        $"""<p style="margin-top:32px;font-size:12px;color:#888;">""" +
                        $"""<a href="{unsubscribeUrl}">Unsubscribe from marketing emails</a></p>""";

                    await notifications.SendEmailAsync(client.Email, campaign.Subject, body, ct);
                    delivered++;
                }
                catch (Exception ex)
                {
                    // One recipient's failure must not block the rest of the send.
                    logger.LogWarning(ex,
                        "SendCampaignJob: failed to send campaign {@CampaignId} to client {@ClientId}",
                        campaignId, client.Id);
                }

                await Task.Delay(ThrottleDelay, ct);
            }

            campaign.DeliveredCount = delivered;
            campaign.Status = CampaignStatus.Sent;
            campaign.SentAt = clock.GetUtcNow().UtcDateTime;
            campaign.UpdatedAt = campaign.SentAt.Value;
        }
        catch (Exception ex)
        {
            campaign.Status = CampaignStatus.Failed;
            // CMP1: what did go out before the failure still counts against the month's allowance.
            campaign.DeliveredCount = delivered;
            campaign.UpdatedAt = clock.GetUtcNow().UtcDateTime;
            logger.LogError(ex, "SendCampaignJob: campaign {@CampaignId} send run failed", campaignId);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "SendCampaignJob {CampaignId}: {Status}, {Delivered} of {Recipients} delivered",
            campaignId, campaign.Status, campaign.DeliveredCount, campaign.RecipientCount);
    }
}
