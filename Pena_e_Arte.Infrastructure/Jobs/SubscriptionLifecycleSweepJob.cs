using Hangfire;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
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
/// 1. Trialing with TrialExpiresAt set and at or before now: to the Free plan (W1 S3, D12, R14: no grace period,
///    no churn: it never paid).
/// 2. GracePeriod with GracePeriodEnd at or before now: to the Free plan, through
///    GracePeriodEndJob.CancelAtGraceEndAsync, so the churn row is the job's own logic. No new grace period starts
///    any more; this serves rows that were already in GracePeriod.
/// 3. Trialing with TrialExpiresAt null: never changed, counted only (what it should mean is not decided).
/// 4. W5: a cash/transfer paid plan the owner cancelled (Active or PastDue, CancelAtPeriodEnd, no POK
///    subscription, billed above zero) whose CurrentPeriodEnd is at or before now: to the Free plan, with the churn
///    row recorded then (MRR before, 0 after). Moving it clears CancelAtPeriodEnd, so a second run finds nothing.
/// 5. (10 Dec 2026) Trialing with TrialExpiresAt ahead and at most 48 hours away, and no 48-hour warning sent for
///    that end (TrialWarningSentFor differs): the owner's warning email, through TrialExpiryWarningJob.WarnAsync,
///    which claims it so the scheduled job and this sweep never both send. This is what gives an extended trial its
///    warning for the new end. Changes no status.
/// 6. CASH-PLANS (23 Dec 2026, Phi): a cash/transfer paid plan nobody cancelled whose CurrentPeriodEnd passed with no
///    payment recorded (UnpaidCashPlan says which: not on POK, not Free, studio active, no saved-card charge open, not
///    "Exclude From Dunning"): an email to the owner, a second one three days later, and to the Free plan with a churn
///    row seven days after the first was accepted. Only from 08:00 and before 20:00 in Tirana. Each step claims its row,
///    so two runs never do it twice, and a payment recorded in between wins (UnpaidCashPlanSteps). Access never stops
///    during those days: Status stays Active.
///    CASH-MONTH-REMINDER (25 Dec 2026, Phi): and one email three days before such a month ends, in the same hours, once
///    for each end, unless a payment was recorded in the last seven days (UnpaidCashPlan.WhereCashPlanEndsSoon).
/// Every other status is untouched.
/// W9 (9 Dec 2026): the Stripe-mode outcomes (trial to GracePeriod, grace to Cancelled) are gone; the rules above are
/// the same in Pok and None mode.
///
/// **Report-only by default** (SubscriptionLifecycleSweepOptions): it writes nothing and logs one line of counts.
/// Apply makes the moves, sends the due trial warnings and unpaid-plan emails, and logs one line per moved, warned or
/// emailed studio plus the same summary. A second run on the same data
/// finds nothing past its date and says so, because each move changes the status the query selects on; an unpaid plan
/// stays in the summary's count until it is paid or moved.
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
    TrialExpiryWarningJob trialWarnings,
    UnpaidCashPlanSteps cashPlans,
    ILogger<SubscriptionLifecycleSweepJob> logger)
{
    public async Task RunAsync(CancellationToken ct = default)
    {
        bool apply = ResolveApplyMode();
        DateTime now = clock.GetUtcNow().UtcDateTime;
        Guid? freePlanId = null; // found on the first move

        int scanned = await db.Subscriptions.CountAsync(ct);

        // Only rows a rule can touch or count, with the studio's IsActive for the split. An entity inside an
        // anonymous projection is still tracked, so Apply saves the Subscription instances directly.
        var candidates = await db.Subscriptions
            .Where(s =>
                (s.Status == SubscriptionStatus.Trialing && (s.TrialExpiresAt == null || s.TrialExpiresAt <= now))
                || (s.Status == SubscriptionStatus.GracePeriod && s.GracePeriodEnd <= now)
                // Rule 4, the SQL form of CancellationQuotes.IsCashBilledPaidPlan plus "no POK subscription".
                || ((s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.PastDue)
                    && s.CancelAtPeriodEnd && s.PokSubscriptionId == null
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
                    MrrAmount mrrBefore = MrrRules.Billed(subscription); // before the move: names the plan it left
                    // Recorded even when MRR reads 0 (a snapshot in a currency that isn't counted): a paid plan ended
                    // (RevenueEventRecorder's recordWhenUnchanged).
                    RevenueEventRecorder.Record(db, subscription, mrrBefore, MrrAmount.None, RevenueEventType.Churn,
                        nameof(SubscriptionLifecycleSweepJob), stripeEventId: null, recordWhenUnchanged: true);
                    freePlanId ??= await FreePlanState.FindPlanIdAsync(db, ct);
                    FreePlanState.Apply(subscription, freePlanId.Value, now, pokSubscriptionEnded: false);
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
                if (apply)
                {
                    freePlanId ??= await FreePlanState.FindPlanIdAsync(db, ct);
                    FreePlanState.Apply(subscription, freePlanId.Value, now, pokSubscriptionEnded: false);
                    logger.LogInformation("SubscriptionLifecycleSweepJob {StudioId}: trial end passed, moved to Free",
                        subscription.StudioId);
                }
                continue; // rule 1 goes to Free, so rule 2 never follows it
            }

            // Rule 2 (only GracePeriod rows past their end are left).
            if (subscription.Status == SubscriptionStatus.GracePeriod && subscription.GracePeriodEnd <= now)
            {
                gracePast.Add(row.StudioIsActive);
                if (apply)
                {
                    // Saves and commits under the row lock (and with it anything this run has pending), so it cannot
                    // end a grace period GracePeriodEndJob ended after this run read the row.
                    GracePeriodEndJob.GraceEndOutcome result = await GracePeriodEndJob.EndGracePeriodAsync(
                        db, subscription, nameof(SubscriptionLifecycleSweepJob), clock, ct);
                    if (result == GracePeriodEndJob.GraceEndOutcome.EndedChurnRecorded) churnRecorded++;
                    logger.LogInformation("SubscriptionLifecycleSweepJob {StudioId}: {Outcome}",
                        subscription.StudioId, result switch
                        {
                            GracePeriodEndJob.GraceEndOutcome.AlreadyMoved =>
                                "grace end passed, but another run already ended it, nothing written",
                            GracePeriodEndJob.GraceEndOutcome.EndedChurnRecorded =>
                                "grace end passed, moved to Free, churn recorded",
                            _ => "grace end passed, moved to Free, never paid so no churn",
                        });
                }
            }
        }

        if (apply) await db.SaveChangesAsync(ct);

        // Rule 5, after the moves are saved (a trial that just moved to Free has no end left to warn about).
        (int warningsDue, int warningsSent) = await WarnTrialsEndingSoonAsync(apply, now, ct);

        // Rule 6, last: rule 4's rows are on Free by now.
        UnpaidCashCount cashUnpaid = await HandleUnpaidCashPlansAsync(apply, now, ct);
        churnRecorded += cashUnpaid.Moved;

        bool nothingToMove = trialPast.Total == 0 && gracePast.Total == 0 && cashCancelPast.Total == 0
            && warningsDue == 0 && cashUnpaid.Due == 0;
        logger.LogInformation(
            "SubscriptionLifecycleSweepJob ({Mode}) scanned {Scanned} subscription(s): " +
            "{TrialPast} trial(s) past end (active studio {TrialPastActive}, inactive {TrialPastInactive}), " +
            "{GracePast} grace period(s) past end (active studio {GracePastActive}, inactive {GracePastInactive}), " +
            "{NullTrialEnd} trialing with no trial end, left alone (active studio {NullTrialEndActive}, inactive {NullTrialEndInactive}), " +
            "{CashCancelPast} cancelled cash plan(s) past period end (active studio {CashCancelPastActive}, inactive {CashCancelPastInactive}), " +
            "{WarningsDue} trial(s) due a 48-hour warning ({WarningsSent} sent), " +
            "{CashEndsSoonDue} paid month(s) due an email before the end, " +
            "{CashUnpaid} unpaid cash plan(s) and {CashExcluded} excluded, " +
            "due now {CashFirstDue} first email(s), {CashReminderDue} reminder(s), {CashMoveDue} move(s) to Free " +
            "({CashEmailsSent} email(s) sent, {CashEmailsFailed} failed, {CashMoved} moved); " +
            "{Result}",
            apply ? "apply" : "report-only", scanned,
            trialPast.Total, trialPast.Active, trialPast.Inactive,
            gracePast.Total, gracePast.Active, gracePast.Inactive,
            nullTrialEnd.Total, nullTrialEnd.Active, nullTrialEnd.Inactive,
            cashCancelPast.Total, cashCancelPast.Active, cashCancelPast.Inactive,
            warningsDue, warningsSent,
            cashUnpaid.EndsSoonDue,
            cashUnpaid.Unpaid, cashUnpaid.Excluded,
            cashUnpaid.FirstEmailDue, cashUnpaid.ReminderDue, cashUnpaid.MoveDue,
            cashUnpaid.EmailsSent, cashUnpaid.EmailsFailed, cashUnpaid.Moved,
            nothingToMove ? "nothing to change"
                : apply ? $"moved, {churnRecorded} churn row(s) recorded"
                : "nothing changed (report-only)");
    }

    /// <summary>Rule 5. Report-only counts the trials due a warning and sends nothing. Apply sends each one through
    /// the warning job's claim, so a warning the scheduled job (or another pod) sent first is not sent again.</summary>
    private async Task<(int Due, int Sent)> WarnTrialsEndingSoonAsync(bool apply, DateTime now, CancellationToken ct)
    {
        DateTime warnBy = now + TrialExpiryWarningJob.WarningLead;
        List<Guid> due = await db.Subscriptions.AsNoTracking()
            .Where(s => s.Status == SubscriptionStatus.Trialing
                && s.TrialExpiresAt != null && s.TrialExpiresAt > now && s.TrialExpiresAt <= warnBy
                && s.TrialWarningSentFor != s.TrialExpiresAt)
            .Select(s => s.StudioId)
            .ToListAsync(ct);
        if (!apply) return (due.Count, 0);

        int sent = 0;
        foreach (Guid studioId in due)
        {
            TrialExpiryWarningJob.WarningResult result =
                await trialWarnings.WarnAsync(studioId, TrialExpiryWarningJob.WarningLead, ct);
            if (result.Outcome == TrialExpiryWarningJob.WarningOutcome.Sent) sent++;
            logger.LogInformation("SubscriptionLifecycleSweepJob {StudioId}: 48-hour trial warning {Outcome}",
                studioId, result.Outcome switch
                {
                    TrialExpiryWarningJob.WarningOutcome.Sent => "sent",
                    TrialExpiryWarningJob.WarningOutcome.Failed => "failed",
                    _ => $"not sent, {result.SkipReason ?? "studio not found"}",
                });
        }
        return (due.Count, sent);
    }

    /// <summary>Rule 6. Every run counts the unpaid plans; what is due now depends on the hour in Tirana. Report-only
    /// stops there. Apply runs each due step through its own claim.</summary>
    private async Task<UnpaidCashCount> HandleUnpaidCashPlansAsync(bool apply, DateTime now, CancellationToken ct)
    {
        UnpaidCashCount count = new();
        // A step under the row lock must see the row as it is then, not a copy an earlier rule left in memory.
        db.ChangeTracker.Clear();
        List<Subscription> unpaid = await db.Subscriptions.AsNoTracking()
            .WhereUnpaidCashPlan(db, now)
            .Include(s => s.Studio)
            .Include(s => s.Plan)
            .OrderBy(s => s.CurrentPeriodEnd)
            .ToListAsync(ct);
        List<Subscription> endingSoon = !UnpaidCashPlan.IsTimeToWrite(now) ? [] : await db.Subscriptions.AsNoTracking()
            .WhereCashPlanEndsSoon(db, now)
            .Include(s => s.Studio)
            .Include(s => s.Plan)
            .OrderBy(s => s.CurrentPeriodEnd)
            .ToListAsync(ct);

        foreach (Subscription subscription in endingSoon)
            await TakeStepAsync(subscription, UnpaidCashStep.EndsSoon);

        foreach (Subscription subscription in unpaid)
        {
            if (subscription.DunningExcludedManually)
            {
                count.Excluded++;
                continue;
            }

            count.Unpaid++;
            await TakeStepAsync(subscription, UnpaidCashPlan.StepDue(subscription, now));
        }

        return count;

        async Task TakeStepAsync(Subscription subscription, UnpaidCashStep step)
        {
            if (step == UnpaidCashStep.None) return;
            count.AddDue(step);
            if (!apply) return;

            UnpaidCashPlanSteps.StepOutcome outcome = await cashPlans.RunAsync(subscription, step, ct);
            count.Add(outcome);
            logger.LogInformation("SubscriptionLifecycleSweepJob {StudioId}: {Plan} cash plan, {Step}: {Outcome}",
                subscription.StudioId,
                step == UnpaidCashStep.EndsSoon ? "paid" : "unpaid",
                step switch
                {
                    UnpaidCashStep.EndsSoon => "email before the month ends",
                    UnpaidCashStep.FirstEmail => "first email",
                    UnpaidCashStep.Reminder => "reminder",
                    _ => "seven days are over",
                },
                outcome switch
                {
                    UnpaidCashPlanSteps.StepOutcome.EmailSent => "sent",
                    UnpaidCashPlanSteps.StepOutcome.EmailFailed => "failed, tried again next hour",
                    UnpaidCashPlanSteps.StepOutcome.MovedToFree => "moved to Free, churn recorded",
                    _ => "nothing to do, paid or done by another run meanwhile",
                });
        }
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

    private sealed class UnpaidCashCount
    {
        public int Unpaid { get; set; }
        public int Excluded { get; set; }
        public int EndsSoonDue { get; private set; }
        public int FirstEmailDue { get; private set; }
        public int ReminderDue { get; private set; }
        public int MoveDue { get; private set; }
        public int EmailsSent { get; private set; }
        public int EmailsFailed { get; private set; }
        public int Moved { get; private set; }
        public int Due => EndsSoonDue + FirstEmailDue + ReminderDue + MoveDue;

        public void AddDue(UnpaidCashStep step)
        {
            if (step == UnpaidCashStep.EndsSoon) EndsSoonDue++;
            else if (step == UnpaidCashStep.FirstEmail) FirstEmailDue++;
            else if (step == UnpaidCashStep.Reminder) ReminderDue++;
            else MoveDue++;
        }

        public void Add(UnpaidCashPlanSteps.StepOutcome outcome)
        {
            if (outcome == UnpaidCashPlanSteps.StepOutcome.EmailSent) EmailsSent++;
            else if (outcome == UnpaidCashPlanSteps.StepOutcome.EmailFailed) EmailsFailed++;
            else if (outcome == UnpaidCashPlanSteps.StepOutcome.MovedToFree) Moved++;
        }
    }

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
