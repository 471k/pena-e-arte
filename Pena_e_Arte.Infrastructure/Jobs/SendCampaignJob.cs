using System.Net;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Campaigns;
using Pena_e_Arte.Application.Notifications;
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
/// longer fits is not sent at all: Status Failed with FailureReason set to the owner's message.
///
/// CMP2: every successful send writes a CampaignRecipient row straight away (its own save), and a run skips
/// every client that already has one. A re-run after a stop (crash, deploy, Hangfire retry) therefore only
/// reaches the clients who didn't get it; a client whose send failed has no row and is tried again. The
/// counters come from the rows, so they never double: RecipientCount = clients already sent plus clients still
/// to send, DeliveredCount = rows. The allowance check is about the campaign's whole footprint (already sent plus
/// still to send), because the allowance leaves this campaign out of "used".
///
/// Tenant: the allowance and the CampaignRecipient reads go through the global tenant filter, so the
/// campaign's studio is set as the tenant once it is loaded and cleared when the run ends (as
/// WaitlistNotificationExpiryJob does).
///
/// OPT2: each email also carries the client's signed email-preferences link (IClientPreferenceLinkTokens) and goes
/// out through SendCampaignEmailAsync, which adds the RFC 8058 one-click headers (List-Unsubscribe pointing at
/// POST /api/v1/public/unsubscribe/{token}, List-Unsubscribe-Post). The visible unsubscribe link stays the
/// IMarketingOptOutSigner one, so links in emails already sent keep working.
/// </summary>
public class SendCampaignJob(
    IAppDbContext db,
    INotificationService notifications,
    IMarketingOptOutSigner unsubscribeSigner,
    IClientPreferenceLinkTokens preferenceLinks,
    IAppSettings appSettings,
    ICampaignEmailAllowance allowance,
    ICurrentTenant tenant,
    TimeProvider clock,
    ILogger<SendCampaignJob> logger)
{
    private static readonly TimeSpan ThrottleDelay = TimeSpan.FromMilliseconds(200);

    /// <summary>The footer under every campaign email: unsubscribe, and the client's preferences at this studio.</summary>
    internal static string FooterHtml(string unsubscribeUrl, string preferencesPageUrl) =>
        $"""<p style="margin-top:32px;font-size:12px;color:#888;">""" +
        $"""<a href="{WebUtility.HtmlEncode(unsubscribeUrl)}">Unsubscribe from marketing emails</a>""" +
        $""" &middot; <a href="{WebUtility.HtmlEncode(preferencesPageUrl)}">Change your email preferences</a></p>""";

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

        tenant.SetTenant(campaign.StudioId);
        try
        {
            await SendAsync(campaign, ct);
        }
        finally
        {
            tenant.ClearTenant();
        }
    }

    private async Task SendAsync(Campaign campaign, CancellationToken ct)
    {
        Guid campaignId = campaign.Id;
        HashSet<Guid> alreadySent = [];
        int deliveredThisRun = 0;
        try
        {
            // CMP2: clients an earlier run of this campaign already reached (tenant filter: the studio is set).
            List<Guid> recordedClientIds = await db.CampaignRecipients
                .Where(r => r.CampaignId == campaignId)
                .Select(r => r.ClientId)
                .ToListAsync(ct);
            alreadySent = recordedClientIds.ToHashSet();

            List<Client> audience = await db.ResolveCampaignAudienceAsync(campaign, clock.GetUtcNow().UtcDateTime, ct);
            List<Client> toSend = audience.Where(c => !alreadySent.Contains(c.Id)).ToList();
            campaign.RecipientCount = alreadySent.Count + toSend.Count;

            CampaignEmailUsage usage = await allowance.GetUsageAsync(campaign.StudioId, campaign.Id, ct);
            if (!usage.Allows(campaign.RecipientCount))
            {
                int remaining = usage.Remaining ?? 0;
                campaign.Status = CampaignStatus.Failed;
                // What an earlier run already sent still went out and still counts.
                campaign.DeliveredCount = alreadySent.Count;
                campaign.FailureReason = CampaignEmailUsage.RefusalMessage(campaign.RecipientCount, remaining);
                campaign.UpdatedAt = clock.GetUtcNow().UtcDateTime;
                await db.SaveChangesAsync(ct);
                logger.LogWarning(
                    "SendCampaignJob {CampaignId}: refused, nothing sent. {Recipients} emails, {Remaining} left this month for studio {StudioId}",
                    campaignId, campaign.RecipientCount, remaining, campaign.StudioId);
                return;
            }

            if (alreadySent.Count > 0)
                logger.LogInformation(
                    "SendCampaignJob {CampaignId}: re-run, skipping {AlreadySent} client(s) already sent, {ToSend} to send",
                    campaignId, alreadySent.Count, toSend.Count);

            foreach (Client client in toSend)
            {
                bool sent = false;
                try
                {
                    string unsubscribeToken = unsubscribeSigner.Sign(client.Id);
                    string unsubscribeUrl = ClientPreferenceLinks.UnsubscribePageUrl(appSettings.BaseUrl, unsubscribeToken);
                    // OPT2: one token for the preference page link and the RFC 8058 one-click header.
                    string preferenceToken = preferenceLinks.Issue(client.Id, campaign.StudioId);
                    string body = campaign.BodyHtml + FooterHtml(
                        unsubscribeUrl, ClientPreferenceLinks.PageUrl(appSettings.BaseUrl, preferenceToken));

                    await notifications.SendCampaignEmailAsync(
                        client.Email, campaign.Subject, body,
                        ClientPreferenceLinks.OneClickUnsubscribeUrl(appSettings.BaseUrl, preferenceToken), ct);
                    sent = true;
                }
                catch (Exception ex) when (!ct.IsCancellationRequested)
                {
                    // One recipient's failure must not block the rest of the send. No row is written, so the next
                    // run tries this client again. A stop (cancellation) is not swallowed: it ends the run.
                    logger.LogWarning(ex,
                        "SendCampaignJob: failed to send campaign {@CampaignId} to client {@ClientId}",
                        campaignId, client.Id);
                }

                if (sent && await RecordSentAsync(campaign, client.Id))
                    deliveredThisRun++;

                await Task.Delay(ThrottleDelay, ct);
            }

            campaign.DeliveredCount = alreadySent.Count + deliveredThisRun;
            campaign.Status = CampaignStatus.Sent;
            campaign.SentAt = clock.GetUtcNow().UtcDateTime;
            campaign.UpdatedAt = campaign.SentAt.Value;
        }
        catch (Exception ex)
        {
            campaign.Status = CampaignStatus.Failed;
            // CMP1: what did go out before the failure still counts against the month's allowance.
            campaign.DeliveredCount = alreadySent.Count + deliveredThisRun;
            campaign.UpdatedAt = clock.GetUtcNow().UtcDateTime;
            logger.LogError(ex, "SendCampaignJob: campaign {@CampaignId} send run failed", campaignId);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "SendCampaignJob {CampaignId}: {Status}, {Delivered} of {Recipients} delivered",
            campaignId, campaign.Status, campaign.DeliveredCount, campaign.RecipientCount);
    }

    /// <summary>CMP2: records one sent client, in its own save, straight after the send. Saved without the run's
    /// cancellation token: an email that went out must be recorded even while the run is being stopped, or the
    /// next run would send it again. False when the row could not be written (for example a second run of the
    /// same campaign recorded this client first: the unique index refuses the duplicate).</summary>
    private async Task<bool> RecordSentAsync(Campaign campaign, Guid clientId)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        CampaignRecipient record = new()
        {
            StudioId = campaign.StudioId,
            CampaignId = campaign.Id,
            ClientId = clientId,
            SentAt = now,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.CampaignRecipients.Add(record);
        try
        {
            await db.SaveChangesAsync(CancellationToken.None);
            return true;
        }
        catch (DbUpdateException ex)
        {
            db.CampaignRecipients.Entry(record).State = EntityState.Detached;
            logger.LogWarning(ex,
                "SendCampaignJob: campaign {CampaignId} sent to client {ClientId} but the send record was not written",
                campaign.Id, clientId);
            return false;
        }
    }
}
