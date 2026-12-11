using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Scheduled once per subscription entering grace (JobScheduler), not recurring: see TrialExpiryJob
/// for what the outcome line does and does not prove, and for why the stored date wins over the schedule.
/// SubscriptionLifecycleSweepJob ends a grace period this job skipped or never reached, through the same
/// EndGracePeriodAsync, so both write the same churn row, and only one of them writes it.
/// <para>W1 S3 (R14): a grace period that ends drops the studio to the Free plan, keeping the churn rule (churn only if
/// it had paid). W9 (9 Dec 2026): this is the only outcome; the move to Cancelled went with Stripe. No new grace
/// period starts any more (a trial ends on Free); this job serves rows that were already in GracePeriod.</para>
/// </summary>
public class GracePeriodEndJob(
    AppDbContext db, TimeProvider clock, ILogger<GracePeriodEndJob> logger)
{
    /// <summary>What <see cref="EndGracePeriodAsync"/> did.</summary>
    internal enum GraceEndOutcome
    {
        /// <summary>Under the row lock the row was no longer in a grace period past its end: another writer (the
        /// sweep or this job on another pod) ended it first, or an admin moved it. Nothing was written.</summary>
        AlreadyMoved,
        EndedNeverPaid,
        EndedChurnRecorded,
    }

    public async Task ExecuteAsync(Guid studioId, CancellationToken ct = default)
    {
        string outcome = await EndAsync(studioId, ct);
        logger.LogInformation("GracePeriodEndJob {StudioId}: {Outcome}", studioId, outcome);
    }

    private async Task<string> EndAsync(Guid studioId, CancellationToken ct)
    {
        Subscription? subscription = await db.Subscriptions
            .FirstOrDefaultAsync(s => s.StudioId == studioId, ct);

        if (subscription is null) return "skipped, no subscription";
        if (subscription.Status != SubscriptionStatus.GracePeriod)
            return $"skipped, status is {subscription.Status}";

        if (subscription.GracePeriodEnd > clock.GetUtcNow().UtcDateTime)
            return $"skipped, grace end moved to {subscription.GracePeriodEnd:O}";

        GraceEndOutcome result = await EndGracePeriodAsync(db, subscription, nameof(GracePeriodEndJob), clock, ct);

        const string ended = "grace ended, moved to Free";
        return result switch
        {
            GraceEndOutcome.AlreadyMoved => "skipped, another run already ended this grace period",
            GraceEndOutcome.EndedChurnRecorded => $"{ended}, churn recorded",
            _ => $"{ended}, never paid so no churn",
        };
    }

    /// <summary>
    /// The one grace-end transition, shared with SubscriptionLifecycleSweepJob: GracePeriod -> Free (R14), with the
    /// churn row when the subscription ever paid (computed before the move, so the row names the plan it left).
    /// <para><b>Saves and commits itself</b>, under the studio's subscription row lock
    /// (<see cref="IAppDbContext.ClaimSubscriptionAsync"/>, READ COMMITTED + <c>SELECT ... FOR UPDATE</c>): it takes
    /// the lock, re-reads the row, and acts only if the row is still in a grace period past its end. Two writers that
    /// both read the row as GracePeriod (this job and the sweep, or two pods) therefore cannot both end it: the second
    /// waits for the lock, re-reads the row as Free and writes nothing. This closes what the ledger's own key (PB8)
    /// leaves open: a writer that acted on a stale read more than a minute after the first one saved would follow the
    /// first churn row, so its key would differ and a second churn row would be written. Anything else the caller
    /// has pending in the same context is saved with it.</para>
    /// </summary>
    internal static async Task<GraceEndOutcome> EndGracePeriodAsync(
        AppDbContext db, Subscription subscription, string source, TimeProvider clock, CancellationToken ct)
    {
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(subscription.StudioId, ct);

        // Under the lock: the row as it is now, not as the caller read it.
        await db.Entry(subscription).ReloadAsync(ct);
        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (db.Entry(subscription).State == EntityState.Detached
            || subscription.Status != SubscriptionStatus.GracePeriod
            || subscription.GracePeriodEnd > now)
            return GraceEndOutcome.AlreadyMoved; // disposing the claim rolls back: it only held the lock

        MrrAmount mrrBefore = MrrRules.Billed(subscription);

        // A subscription that never converted from trial was never billing — nothing to churn.
        bool hadPaid = await db.SubscriptionInvoicePayments.AnyAsync(p => p.SubscriptionId == subscription.Id, ct);
        if (hadPaid)
            RevenueEventRecorder.Record(db, subscription, mrrBefore, MrrAmount.None, RevenueEventType.Churn,
                source, stripeEventId: null, occurredAt: now);

        FreePlanState.Apply(subscription, await FreePlanState.FindPlanIdAsync(db, ct), now, pokSubscriptionEnded: false);

        await db.SaveChangesAsync(ct);
        await claim.CommitAsync(ct);
        return hadPaid ? GraceEndOutcome.EndedChurnRecorded : GraceEndOutcome.EndedNeverPaid;
    }
}
