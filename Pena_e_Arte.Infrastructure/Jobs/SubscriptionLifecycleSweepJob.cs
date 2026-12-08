using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Moves subscriptions by their stored dates, hourly (28 Nov spec, Phi's decision (c)). TrialExpiryJob and
/// GracePeriodEndJob are one-shot jobs created at registration; ExtendTrialHandler moves the dates and schedules
/// nothing, and a one-shot job that never ran leaves its row behind for good. Access already follows the dates
/// (TenantMiddleware), so this only brings Status in line with them, at most an hour late.
///
/// Rules, in this order, on every Subscription row whatever Studio.IsActive says (access follows the
/// subscription, so the counts are split by IsActive instead of filtered by it):
/// 1. Trialing with TrialExpiresAt set and at or before now: to GracePeriod.
/// 2. Then GracePeriod (including a row rule 1 just moved) with GracePeriodEnd at or before now: to Cancelled,
///    through GracePeriodEndJob.CancelAtGraceEndAsync, so the churn row is the job's own logic.
/// 3. Trialing with TrialExpiresAt null: never changed, counted only (what it should mean is not decided).
/// 4. W5: a cash/transfer paid plan the owner cancelled (Active or PastDue, CancelAtPeriodEnd, no Stripe or POK
///    subscription, billed above zero) whose CurrentPeriodEnd is at or before now: to the Free plan, with the churn
///    row recorded then (MRR before, 0 after), in both billing modes. Moving it clears CancelAtPeriodEnd, so a
///    second run finds nothing.
/// Every other status is untouched.
/// W1 S3 (D12, R14): with <c>Billing:Provider = Pok</c>, rule 1 moves the trial to the Free plan instead (no grace
/// period, so rule 2 doesn't follow, no churn: it never paid), and rule 2 moves a grace row to Free instead of
/// Cancelled (same churn rule). Stripe mode is unchanged.
///
/// **Report-only by default** (SubscriptionLifecycleSweepOptions): it writes nothing and logs one line of counts.
/// Apply makes the moves and logs one line per moved studio plus the same summary. A second run on the same data
/// finds nothing past its date and says so, because each move changes the status the query selects on.
///
/// Subscription and Studio carry no tenant query filter (AppDbContext lists none for them), so this reads across
/// studios the way TrialExpiryJob and GracePeriodEndJob already do, with no IgnoreQueryFilters().
/// Logs counts and studio ids only, never a name or an email.
/// </summary>
/// <remarks>
/// Retries are off, like OrphanedObjectSweepJob: a failed run lands in Failed where the Hangfire alert sees it,
/// and the next hourly run re-reads the same rows, so nothing is lost by not retrying.
/// </remarks>
[AutomaticRetry(Attempts = 0)]
public class SubscriptionLifecycleSweepJob(
    AppDbContext db,
    TimeProvider clock,
    IOptions<SubscriptionLifecycleSweepOptions> options,
    IBillingProviderSettings billing,
    ILogger<SubscriptionLifecycleSweepJob> logger)
{
    public async Task RunAsync(CancellationToken ct = default)
    {
        bool apply = ResolveApplyMode();
        bool toFree = billing.Provider == BillingProvider.Pok;
        DateTime now = clock.GetUtcNow().UtcDateTime;
        Guid? freePlanId = toFree && apply ? await FreePlanState.FindPlanIdAsync(db, ct) : null;
        Guid? cashFreePlanId = null; // rule 4's, found on its first move (it runs in both modes)

        int scanned = await db.Subscriptions.CountAsync(ct);

        // Only rows a rule can touch or count, with the studio's IsActive for the split. An entity inside an
        // anonymous projection is still tracked, so Apply saves the Subscription instances directly.
        var candidates = await db.Subscriptions
            .Where(s =>
                (s.Status == SubscriptionStatus.Trialing && (s.TrialExpiresAt == null || s.TrialExpiresAt <= now))
                || (s.Status == SubscriptionStatus.GracePeriod && s.GracePeriodEnd <= now)
                // Rule 4, the SQL form of CancellationQuotes.IsCashBilledPaidPlan plus "no POK subscription".
                || ((s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.PastDue)
                    && s.CancelAtPeriodEnd && s.StripeSubscriptionId == null && s.PokSubscriptionId == null
                    && s.BilledUnitAmount > 0m && s.CurrentPeriodEnd <= now))
            .Select(s => new { Subscription = s, StudioIsActive = s.Studio.IsActive })
            .ToListAsync(ct);
        List<SweepRow> rows = candidates.Select(c => new SweepRow(c.Subscription, c.StudioIsActive)).ToList();

        SplitCount trialPast = new(), gracePast = new(), nullTrialEnd = new(), cashCancelPast = new();
        int churnRecorded = 0;

        foreach (SweepRow row in rows)
        {
            Subscription subscription = row.Subscription;

            if (subscription.Status is SubscriptionStatus.Active or SubscriptionStatus.PastDue)
            {
                // Rule 4 (only rule-4 rows are selected with these statuses).
                cashCancelPast.Add(row.StudioIsActive);
                if (apply)
                {
                    decimal mrrBefore = MrrRules.MonthlyEquivalent(subscription); // before the move: names the plan it left
                    // Recorded even when MRR reads 0 (a non-EUR snapshot): a paid plan ended, so it counts as churn,
                    // as for a POK plan billed in ALL (RevenueEventRecorder's recordWhenUnchanged).
                    RevenueEventRecorder.Record(db, subscription, mrrBefore, 0m, RevenueEventType.Churn,
                        nameof(SubscriptionLifecycleSweepJob), stripeEventId: null, recordWhenUnchanged: true);
                    cashFreePlanId ??= await FreePlanState.FindPlanIdAsync(db, ct);
                    FreePlanState.Apply(subscription, cashFreePlanId.Value, now, pokSubscriptionEnded: false);
                    churnRecorded++;
                    logger.LogInformation(
                        "SubscriptionLifecycleSweepJob {StudioId}: cancelled cash plan reached its period end, moved to Free, churn recorded",
                        subscription.StudioId);
                }
                continue;
            }

            if (subscription.Status == SubscriptionStatus.Trialing && subscription.TrialExpiresAt is null)
            {
                nullTrialEnd.Add(row.StudioIsActive);
                continue;
            }

            if (subscription.Status == SubscriptionStatus.Trialing)
            {
                trialPast.Add(row.StudioIsActive);
                if (apply && toFree)
                {
                    FreePlanState.Apply(subscription, freePlanId!.Value, now, pokSubscriptionEnded: false);
                    logger.LogInformation("SubscriptionLifecycleSweepJob {StudioId}: trial end passed, moved to Free (Pok mode)",
                        subscription.StudioId);
                }
                else if (apply)
                {
                    subscription.Status = SubscriptionStatus.GracePeriod;
                    logger.LogInformation("SubscriptionLifecycleSweepJob {StudioId}: trial end passed, moved to GracePeriod",
                        subscription.StudioId);
                }
            }

            // Rule 2 sees the row rule 1 just moved when Apply is on; report-only predicts the same cascade. In Pok
            // mode rule 1 goes to Free, so there is no cascade to predict.
            bool inGrace = subscription.Status == SubscriptionStatus.GracePeriod
                || (!apply && !toFree && subscription.Status == SubscriptionStatus.Trialing);
            if (inGrace && subscription.GracePeriodEnd <= now)
            {
                gracePast.Add(row.StudioIsActive);
                if (apply)
                {
                    bool hadPaid = await GracePeriodEndJob.CancelAtGraceEndAsync(
                        db, subscription, nameof(SubscriptionLifecycleSweepJob), toFree, clock, ct);
                    if (hadPaid) churnRecorded++;
                    logger.LogInformation("SubscriptionLifecycleSweepJob {StudioId}: grace end passed, {Ended}, {Churn}",
                        subscription.StudioId, toFree ? "moved to Free (Pok mode)" : "cancelled",
                        hadPaid ? "churn recorded" : "never paid so no churn");
                }
            }
        }

        if (apply) await db.SaveChangesAsync(ct);

        bool nothingToMove = trialPast.Total == 0 && gracePast.Total == 0 && cashCancelPast.Total == 0;
        logger.LogInformation(
            "SubscriptionLifecycleSweepJob ({Mode}) scanned {Scanned} subscription(s): " +
            "{TrialPast} trial(s) past end (active studio {TrialPastActive}, inactive {TrialPastInactive}), " +
            "{GracePast} grace period(s) past end (active studio {GracePastActive}, inactive {GracePastInactive}), " +
            "{NullTrialEnd} trialing with no trial end, left alone (active studio {NullTrialEndActive}, inactive {NullTrialEndInactive}), " +
            "{CashCancelPast} cancelled cash plan(s) past period end (active studio {CashCancelPastActive}, inactive {CashCancelPastInactive}); " +
            "{Result}",
            apply ? "apply" : "report-only", scanned,
            trialPast.Total, trialPast.Active, trialPast.Inactive,
            gracePast.Total, gracePast.Active, gracePast.Inactive,
            nullTrialEnd.Total, nullTrialEnd.Active, nullTrialEnd.Inactive,
            cashCancelPast.Total, cashCancelPast.Active, cashCancelPast.Inactive,
            nothingToMove ? "nothing to change"
                : apply ? $"moved, {churnRecorded} churn row(s) recorded"
                : "nothing changed (report-only)");
    }

    private bool ResolveApplyMode()
    {
        string? mode = options.Value.Mode;
        if (string.IsNullOrWhiteSpace(mode) || string.Equals(mode, "ReportOnly", StringComparison.OrdinalIgnoreCase)) return false;
        if (string.Equals(mode, "Apply", StringComparison.OrdinalIgnoreCase)) return true;
        logger.LogWarning(
            "SubscriptionLifecycleSweepJob: {Setting} is '{Mode}', which is not a mode (ReportOnly, Apply); running report-only",
            SubscriptionLifecycleSweepOptions.Section + ":Mode", mode);
        return false;
    }

    private sealed record SweepRow(Subscription Subscription, bool StudioIsActive);

    private sealed class SplitCount
    {
        public int Active { get; private set; }
        public int Inactive { get; private set; }
        public int Total => Active + Inactive;

        public void Add(bool studioIsActive)
        {
            if (studioIsActive) Active++;
            else Inactive++;
        }
    }
}
