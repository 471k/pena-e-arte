using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Scheduled once per trial (JobScheduler), not recurring, so the Hangfire success heartbeat only says
/// it ran; the outcome line says what it did. SubscriptionLifecycleSweepJob is the recurring net behind it:
/// it moves a trial past its date that this job never reached (or skipped because the date moved).
///
/// The stored date wins over the schedule (28 Nov, Phi's decision (b)): ExtendTrialHandler moves
/// TrialExpiresAt and schedules nothing, so this job can fire at the OLD end. It acts only when the stored
/// trial end has really passed; otherwise it skips and the sweep acts at the new date. A null TrialExpiresAt
/// ends the trial too.
/// <para>W1 S3 (D12, R14): the trial drops to the Free plan (no read-only grace period, no churn: it never paid).
/// W9 (9 Dec 2026): this is the only outcome, in Pok and None mode alike; the move to GracePeriod went with Stripe.</para>
/// </summary>
public class TrialExpiryJob(
    AppDbContext db, TimeProvider clock, ILogger<TrialExpiryJob> logger)
{
    public async Task ExecuteAsync(Guid studioId, CancellationToken ct = default)
    {
        string outcome = await ExpireAsync(studioId, ct);
        logger.LogInformation("TrialExpiryJob {StudioId}: {Outcome}", studioId, outcome);
    }

    private async Task<string> ExpireAsync(Guid studioId, CancellationToken ct)
    {
        Subscription? subscription = await db.Subscriptions
            .FirstOrDefaultAsync(s => s.StudioId == studioId, ct);

        if (subscription is null) return "skipped, no subscription";
        if (subscription.Status != SubscriptionStatus.Trialing)
            return $"skipped, status is {subscription.Status}";

        if (subscription.TrialExpiresAt is DateTime trialEnd && trialEnd > clock.GetUtcNow().UtcDateTime)
            return $"skipped, trial end moved to {trialEnd:O}";

        Guid freePlanId = await FreePlanState.FindPlanIdAsync(db, ct);
        FreePlanState.Apply(subscription, freePlanId, clock.GetUtcNow().UtcDateTime, pokSubscriptionEnded: false);
        await db.SaveChangesAsync(ct);
        return "trial ended, moved to Free";
    }
}
