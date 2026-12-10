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
/// CMP2 + CMP3 (RUN6), claim before send, at most once: before each email the client's CampaignRecipient row is
/// written as Sending in its own save; then the email provider is called; then the row becomes Sent or Failed. A
/// re-run after a stop (crash, deploy, Hangfire retry) skips every Sending, Sent and Unknown row and tries Failed ones
/// again, so an email whose record failed after it went out, or one in flight when a deploy stopped the run, is never
/// sent a second time. A Sending row older than <see cref="StaleClaimAge"/> becomes Unknown at the start of a run;
/// at the end of a run every Sending row it did not settle becomes Unknown too. The counters come from the rows, so
/// they never double: RecipientCount = clients settled before (Sending, Sent, Unknown) plus clients to send now,
/// DeliveredCount = Sent rows. The allowance check is about the campaign's whole footprint (settled plus still to
/// send), because the allowance leaves this campaign out of "used".
///
/// CMP3: only a campaign in Sending (queued by SendCampaignHandler) is sent. A Sent campaign is never sent again by a
/// stray re-run (it would reach whoever joined the audience since); the owner duplicates it instead.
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

    /// <summary>CMP3: a claim (Sending row) older than this is from a run that stopped between the claim and the
    /// result. It becomes Unknown and is never sent again.</summary>
    public static readonly TimeSpan StaleClaimAge = TimeSpan.FromHours(1);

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

        if (campaign.Status != CampaignStatus.Sending)
        {
            // CMP3: Draft was never queued, Failed was stopped on purpose, Sent is finished: none is sent (again).
            logger.LogWarning("SendCampaignJob {CampaignId}: skipped, the campaign is {Status}, not Sending",
                campaignId, campaign.Status);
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
        int sentBefore = 0;
        int deliveredThisRun = 0;
        try
        {
            // CMP2/CMP3: this campaign's rows from earlier runs (tenant filter: the studio is set).
            List<CampaignRecipient> rows = await db.CampaignRecipients
                .Where(r => r.CampaignId == campaignId)
                .ToListAsync(ct);
            await MarkStaleClaimsUnknownAsync(campaignId, rows, ct);
            sentBefore = rows.Count(r => r.Status == CampaignRecipientStatus.Sent);
            // Sending, Sent and Unknown are settled: never sent again. Failed is tried again.
            HashSet<Guid> settled = rows
                .Where(r => r.Status != CampaignRecipientStatus.Failed)
                .Select(r => r.ClientId)
                .ToHashSet();
            Dictionary<Guid, CampaignRecipient> failedRows = rows
                .Where(r => r.Status == CampaignRecipientStatus.Failed)
                .ToDictionary(r => r.ClientId);

            List<Client> audience = await db.ResolveCampaignAudienceAsync(campaign, clock.GetUtcNow().UtcDateTime, ct);
            List<Client> toSend = audience.Where(c => !settled.Contains(c.Id)).ToList();
            campaign.RecipientCount = settled.Count + toSend.Count;

            CampaignEmailUsage usage = await allowance.GetUsageAsync(campaign.StudioId, campaign.Id, ct);
            if (!usage.Allows(campaign.RecipientCount))
            {
                int remaining = usage.Remaining;
                campaign.Status = CampaignStatus.Failed;
                // What an earlier run already sent still went out and still counts.
                campaign.DeliveredCount = sentBefore;
                campaign.FailureReason = CampaignEmailUsage.RefusalMessage(campaign.RecipientCount, remaining);
                campaign.UpdatedAt = clock.GetUtcNow().UtcDateTime;
                await db.SaveChangesAsync(ct);
                logger.LogWarning(
                    "SendCampaignJob {CampaignId}: refused, nothing sent. {Recipients} emails, {Remaining} left this month for studio {StudioId}",
                    campaignId, campaign.RecipientCount, remaining, campaign.StudioId);
                return;
            }

            if (settled.Count > 0 || failedRows.Count > 0)
                logger.LogInformation(
                    "SendCampaignJob {CampaignId}: re-run, skipping {Settled} client(s) already sent or claimed, {ToSend} to send",
                    campaignId, settled.Count, toSend.Count);

            foreach (Client client in toSend)
            {
                ct.ThrowIfCancellationRequested();
                // CMP3: the claim is saved before the provider is called. No claim (another run took this client
                // first, or the save failed): this client is not sent by this run.
                CampaignRecipient? claim = await ClaimAsync(campaign, client.Id, failedRows.GetValueOrDefault(client.Id), ct);
                if (claim is null)
                    continue;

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
                    // One recipient's failure must not block the rest of the send. The row becomes Failed, so the
                    // next run tries this client again. A stop (cancellation) is not swallowed: it ends the run, and
                    // the claim stays Sending (later Unknown): the email may have gone out, so it is not sent again.
                    logger.LogWarning(ex,
                        "SendCampaignJob: failed to send campaign {@CampaignId} to client {@ClientId}",
                        campaignId, client.Id);
                }

                if (await SettleAsync(campaign.Id, claim, sent) && sent)
                    deliveredThisRun++;

                await Task.Delay(ThrottleDelay, ct);
            }

            await MarkUnsettledClaimsUnknownAsync(campaignId);
            campaign.DeliveredCount = sentBefore + deliveredThisRun;
            campaign.Status = CampaignStatus.Sent;
            campaign.SentAt = clock.GetUtcNow().UtcDateTime;
            campaign.UpdatedAt = campaign.SentAt.Value;
        }
        catch (Exception ex)
        {
            campaign.Status = CampaignStatus.Failed;
            // CMP1: what did go out before the failure still counts against the month's allowance.
            campaign.DeliveredCount = sentBefore + deliveredThisRun;
            campaign.UpdatedAt = clock.GetUtcNow().UtcDateTime;
            logger.LogError(ex, "SendCampaignJob: campaign {@CampaignId} send run failed", campaignId);
        }

        await db.SaveChangesAsync(ct);
        logger.LogInformation(
            "SendCampaignJob {CampaignId}: {Status}, {Delivered} of {Recipients} delivered",
            campaignId, campaign.Status, campaign.DeliveredCount, campaign.RecipientCount);
    }

    /// <summary>CMP3: the claim, saved before the email provider is called: a new Sending row, or the client's Failed
    /// row from an earlier run turned back to Sending. Null when it could not be saved (for example a second run of
    /// the same campaign claimed this client first: the unique index refuses the duplicate); then this run doesn't
    /// send to the client.</summary>
    private async Task<CampaignRecipient?> ClaimAsync(
        Campaign campaign, Guid clientId, CampaignRecipient? failedRow, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        CampaignRecipient claim = failedRow ?? new CampaignRecipient
        {
            StudioId = campaign.StudioId,
            CampaignId = campaign.Id,
            ClientId = clientId,
            CreatedAt = now,
        };
        claim.Status = CampaignRecipientStatus.Sending;
        claim.SentAt = now;
        claim.UpdatedAt = now;
        if (failedRow is null)
            db.CampaignRecipients.Add(claim);
        try
        {
            await db.SaveChangesAsync(ct);
            return claim;
        }
        catch (DbUpdateException ex)
        {
            db.CampaignRecipients.Entry(claim).State = EntityState.Detached;
            logger.LogWarning(ex,
                "SendCampaignJob: campaign {CampaignId} could not claim client {ClientId}; not sent by this run",
                campaign.Id, clientId);
            return null;
        }
    }

    /// <summary>CMP3: the claim's result, Sent or Failed, in its own save. Saved without the run's cancellation token:
    /// an email that went out must be recorded even while the run is being stopped. False when the save failed; the
    /// row then stays Sending in the database and is never sent again (it becomes Unknown).</summary>
    private async Task<bool> SettleAsync(Guid campaignId, CampaignRecipient claim, bool sent)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        claim.Status = sent ? CampaignRecipientStatus.Sent : CampaignRecipientStatus.Failed;
        claim.SentAt = now;
        claim.UpdatedAt = now;
        try
        {
            await db.SaveChangesAsync(CancellationToken.None);
            return true;
        }
        catch (DbUpdateException ex)
        {
            db.CampaignRecipients.Entry(claim).State = EntityState.Detached;
            logger.LogWarning(ex,
                "SendCampaignJob: campaign {CampaignId}, client {ClientId}: the send result was not written (sent: {Sent}); it will not be sent again",
                campaignId, claim.ClientId, sent);
            return false;
        }
    }

    /// <summary>CMP3: Sending rows older than <see cref="StaleClaimAge"/> are from a run that stopped between the claim
    /// and the result: Unknown, never sent again. Younger ones may belong to a run still going; they are skipped.</summary>
    private async Task MarkStaleClaimsUnknownAsync(Guid campaignId, List<CampaignRecipient> rows, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime staleBefore = now - StaleClaimAge;
        List<CampaignRecipient> stale = rows
            .Where(r => r.Status == CampaignRecipientStatus.Sending && r.UpdatedAt < staleBefore)
            .ToList();
        if (stale.Count == 0)
            return;
        foreach (CampaignRecipient row in stale)
        {
            row.Status = CampaignRecipientStatus.Unknown;
            row.UpdatedAt = now;
        }
        await db.SaveChangesAsync(ct);
        logger.LogWarning(
            "SendCampaignJob {CampaignId}: {Count} claim(s) older than an hour marked unknown; they are not sent again",
            campaignId, stale.Count);
    }

    /// <summary>CMP3: at the end of a run, every Sending row it didn't settle (a result that couldn't be saved, or a
    /// claim left by a run that stopped less than an hour ago) becomes Unknown, so a finished campaign shows no
    /// email as still sending. Re-read from the database: a row whose save failed was detached.</summary>
    private async Task MarkUnsettledClaimsUnknownAsync(Guid campaignId)
    {
        List<CampaignRecipient> unsettled = await db.CampaignRecipients
            .Where(r => r.CampaignId == campaignId && r.Status == CampaignRecipientStatus.Sending)
            .ToListAsync(CancellationToken.None);
        if (unsettled.Count == 0)
            return;
        DateTime now = clock.GetUtcNow().UtcDateTime;
        foreach (CampaignRecipient row in unsettled)
        {
            row.Status = CampaignRecipientStatus.Unknown;
            row.UpdatedAt = now;
        }
        await db.SaveChangesAsync(CancellationToken.None);
        logger.LogWarning("SendCampaignJob {CampaignId}: {Count} email(s) with an unknown outcome; they are not sent again",
            campaignId, unsettled.Count);
    }
}
