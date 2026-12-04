using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Scheduled once per subscription entering grace (JobScheduler), not recurring: see TrialExpiryJob
/// for what the outcome line does and does not prove, and for why the stored date wins over the schedule.
/// SubscriptionLifecycleSweepJob ends a grace period this job skipped or never reached, through the same
/// CancelAtGraceEndAsync, so both write the same churn row.
/// <para>W1 S3 (R14): with <c>Billing:Provider = Pok</c> a grace period that ends drops the studio to the Free plan instead
/// of Cancelled, keeping the churn rule (churn only if it had paid). Stripe mode is unchanged.</para>
/// </summary>
public class GracePeriodEndJob(
    AppDbContext db, TimeProvider clock, IBillingProviderSettings billing, ILogger<GracePeriodEndJob> logger)
{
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

        bool toFree = billing.Provider == BillingProvider.Pok;
        bool hadPaid = await CancelAtGraceEndAsync(db, subscription, nameof(GracePeriodEndJob), toFree, clock, ct);

        await db.SaveChangesAsync(ct);
        string ended = toFree ? "grace ended, moved to Free (Pok mode)" : "grace ended, cancelled";
        return hadPaid ? $"{ended}, churn recorded" : $"{ended}, never paid so no churn";
    }

    /// <summary>
    /// The one grace-end transition, shared with SubscriptionLifecycleSweepJob: GracePeriod -> Cancelled, or -> Free when
    /// <paramref name="toFree"/> (Pok mode, R14). Adds the churn row when the subscription ever paid (before the move,
    /// so the row names the plan it left); the caller saves. Returns whether it had paid.
    /// </summary>
    internal static async Task<bool> CancelAtGraceEndAsync(
        AppDbContext db, Subscription subscription, string source, bool toFree, TimeProvider clock, CancellationToken ct)
    {
        decimal mrrBefore = MrrRules.MonthlyEquivalent(subscription);

        // A subscription that never converted from trial was never billing — nothing to churn.
        bool hadPaid = await db.SubscriptionInvoicePayments.AnyAsync(p => p.SubscriptionId == subscription.Id, ct);
        if (hadPaid)
            RevenueEventRecorder.Record(db, subscription, mrrBefore, 0m, RevenueEventType.Churn,
                source, stripeEventId: null);

        if (toFree)
            FreePlanState.Apply(subscription, await FreePlanState.FindPlanIdAsync(db, ct), clock.GetUtcNow().UtcDateTime,
                pokSubscriptionEnded: false);
        else
            subscription.Status = SubscriptionStatus.Cancelled;

        return hadPaid;
    }
}
