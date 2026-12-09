using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Scheduled once per trial, 48 hours before the end (JobScheduler, at registration). The stored date wins over
/// the schedule (28 Nov, Phi's decision): ExtendTrialHandler moves the trial end and schedules nothing, so this
/// job can fire for an end that is no longer true. It sends only while the subscription is Trialing and its
/// stored TrialExpiresAt is still ahead and at most WarningLead + WindowTolerance away; otherwise it logs why and
/// sends nothing (no email, no NotificationLog, no bell). The date in the email is the subscription's, which is
/// the one access reads (TenantMiddleware).
/// <para>The email says what <see cref="TrialExpiryJob"/> does at the end: the studio moves to the Free plan (W1 S3).
/// W9 (9 Dec 2026): the read-only grace period sentence went with Stripe.</para>
/// </summary>
public class TrialExpiryWarningJob(
    INotificationService notifications,
    AppDbContext db,
    IRealtimeNotifier realtime,
    TimeProvider clock,
    IBillingProviderSettings billing,
    ILogger<TrialExpiryWarningJob> logger)
{
    /// <summary>What the email promises: "expires in 48 hours".</summary>
    internal static readonly TimeSpan WarningLead = TimeSpan.FromHours(48);

    /// <summary>
    /// Slack above WarningLead. Hangfire never runs a scheduled job early, so at the scheduled time the end is at
    /// most 48 hours away; the hour only absorbs clock differences between the scheduling pod and this one. A trial
    /// that was extended moves its end by at least a day (ExtendTrialValidator: 1-90 days), far outside it.
    /// </summary>
    internal static readonly TimeSpan WindowTolerance = TimeSpan.FromHours(1);

    public async Task ExecuteAsync(Guid studioId, CancellationToken ct = default)
    {
        Studio? studio = await db.Studios.FindAsync([studioId], ct);
        if (studio is null)
        {
            logger.LogWarning("Studio {@StudioId} not found for trial expiry warning job", studioId);
            return;
        }

        Subscription? subscription = await db.Subscriptions.FirstOrDefaultAsync(s => s.StudioId == studioId, ct);
        string? skipReason = SkipReason(subscription, clock.GetUtcNow().UtcDateTime);
        if (skipReason is not null)
        {
            logger.LogInformation("TrialExpiryWarningJob {StudioId}: skipped, {Reason}", studioId, skipReason);
            return;
        }

        DateTime trialEnd = subscription!.TrialExpiresAt!.Value;
        string? yearlySavingParagraph = await BuildYearlySavingParagraphAsync(ct);

        string subject = "Your TattooOS trial expires in 48 hours";
        string emailBody = BuildEmailBody(studio, trialEnd, yearlySavingParagraph);

        bool success = false;
        try
        {
            await notifications.SendEmailAsync(studio.OwnerEmail, subject, emailBody, ct);
            success = true;
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Failed to send trial expiry warning email for studio {@StudioId}", studioId);
        }

        NotificationLog log = new()
        {
            StudioId = studio.Id,
            RecipientId = studio.Id,
            RecipientType = NotificationRecipientType.Studio,
            Channel = NotificationChannel.Email,
            Subject = subject,
            Body = emailBody,
            SentAt = DateTime.UtcNow,
            IsSuccess = success
        };
        db.NotificationLogs.Add(log);

        await db.SaveChangesAsync(ct);

        await realtime.NotifyStudioAsync(
            studio.Id, "NotificationReceived", ToResponse(log, studio.Name), ct);

        logger.LogInformation("TrialExpiryWarningJob {StudioId}: warning email {Outcome}",
            studioId, success ? "sent" : "failed");
    }

    private static string? SkipReason(Subscription? subscription, DateTime now)
    {
        if (subscription is null) return "no subscription";
        if (subscription.Status != SubscriptionStatus.Trialing) return $"status is {subscription.Status}";
        if (subscription.TrialExpiresAt is not DateTime trialEnd) return "no trial end stored";
        if (trialEnd <= now) return $"trial end {trialEnd:O} has passed";
        if (trialEnd - now > WarningLead + WindowTolerance) return $"trial end moved to {trialEnd:O}";
        return null;
    }

    private static NotificationLogResponse ToResponse(NotificationLog log, string? recipientName) => new(
        log.Id, log.RecipientId, recipientName, log.Channel.ToString(),
        log.Subject, log.Body, log.SentAt, log.IsSuccess, log.CreatedAt);

    // D7 — computed from real prices, never Plan.YearlyDiscountPercent. Only a tier whose
    // Yearly price is genuinely purchasable counts: active, Monthly > 0, and (W9) a yearly POK plan
    // on sale for it on the active merchant, which is what checkout sells. A Yearly row nobody
    // can buy must not be advertised here; with no merchant (Billing:Provider = None) none is.
    private async Task<string?> BuildYearlySavingParagraphAsync(CancellationToken ct)
    {
        List<Plan> plans = await db.Plans.Include(p => p.Prices).ToListAsync(ct);
        // PokSubscriptionPlan is platform catalogue (no tenant filter). Launch-offer and founding rows don't count.
        HashSet<Guid> soldYearly = billing.Provider != BillingProvider.Pok || billing.ActiveMerchantId is not { } merchant
            ? []
            : (await db.PokSubscriptionPlans.AsNoTracking()
                .Where(p => p.PokMerchantId == merchant && p.IsActive && !p.IsFounding && !p.IsLaunchOffer
                    && p.BillingInterval == BillingInterval.Yearly)
                .Select(p => p.PlanId)
                .ToListAsync(ct)).ToHashSet();

        List<Plan> paidTiers = plans
            .Where(p => p.Prices.Any(pp =>
                pp.Interval == BillingInterval.Monthly && pp.IsActive && pp.Price > 0))
            .ToList();
        if (paidTiers.Count == 0) return null;

        List<(string Name, decimal Monthly, decimal Yearly, decimal MonthsFree)> purchasableYearly = [];
        foreach (Plan p in paidTiers)
        {
            PlanPrice monthly = p.Prices.First(pp =>
                pp.Interval == BillingInterval.Monthly && pp.IsActive && pp.Price > 0);
            PlanPrice? yearly = p.Prices.FirstOrDefault(pp =>
                pp.Interval == BillingInterval.Yearly && pp.IsActive);
            if (yearly is null || !soldYearly.Contains(p.Id)) continue;

            decimal? monthsFree = YearlySavingCalculator.MonthsFree(monthly.Price, yearly.Price);
            if (monthsFree is decimal mf)
                purchasableYearly.Add((p.Name, monthly.Price, yearly.Price, mf));
        }
        if (purchasableYearly.Count == 0) return null;

        bool everyPaidTierQualifies = purchasableYearly.Count == paidTiers.Count;
        bool allSameWholeMonths =
            purchasableYearly.Select(t => t.MonthsFree).Distinct().Count() == 1
            && purchasableYearly[0].MonthsFree == Math.Floor(purchasableYearly[0].MonthsFree);

        if (everyPaidTierQualifies && allSameWholeMonths)
        {
            int months = (int)purchasableYearly[0].MonthsFree;
            return $"<p>Pay yearly and get {months} {(months == 1 ? "month" : "months")} free.</p>";
        }

        // Only some paid tiers offer purchasable yearly billing — name them, using the
        // first qualifying tier's saving figure (every core tier is designed to the same
        // 2-months-free saving, so this only diverges for an admin-created custom plan).
        string tierNames = string.Join(", ", purchasableYearly.Select(t => t.Name));
        (string Name, decimal Monthly, decimal Yearly, decimal MonthsFree) first = purchasableYearly[0];
        string savingText = first.MonthsFree == Math.Floor(first.MonthsFree)
            ? $"{(int)first.MonthsFree} {((int)first.MonthsFree == 1 ? "month" : "months")} free"
            : YearlySavingCalculator.PercentFloor(first.Monthly, first.Yearly) is int percent
                ? $"save {percent}%"
                : $"{first.MonthsFree} months free";

        return $"<p>Yearly billing is available on {tierNames} — {savingText}.</p>";
    }

    /// <summary>A lapsed trial moves to Free at once, nothing is billed (TrialExpiryJob).</summary>
    internal const string EndsOnFreeParagraph =
        "When your trial ends, your studio moves to the Free plan. Nothing is billed and your data stays. "
        + "The Free plan has lower limits, so choose a plan now to keep everything you use today.";

    private static string BuildEmailBody(
        Studio studio, DateTime trialEnd, string? yearlySavingParagraph) =>
        $"""
        <!DOCTYPE html>
        <html>
        <body style="font-family:sans-serif;color:#222;max-width:600px;margin:auto">
          <h2 style="color:#c0392b">Your free trial ends in 48 hours</h2>
          <p>Hi {studio.Name} team,</p>
          <p>Your 14-day free trial of <strong>TattooOS</strong> expires on
             <strong>{trialEnd:dddd, dd MMMM yyyy 'at' HH:mm} UTC</strong>.</p>
          <p>{EndsOnFreeParagraph}</p>
          <p style="margin:2em 0">
            <a href="https://app.tattooos.co/billing"
               style="background:#1a1a1a;color:#fff;padding:12px 24px;text-decoration:none;border-radius:4px">
              Choose a plan →
            </a>
          </p>
          {yearlySavingParagraph}
          <hr/>
          <p style="font-size:0.85em;color:#666">TattooOS — Studio Management Platform</p>
        </body>
        </html>
        """;
}
