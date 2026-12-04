using Hangfire;
using MediatR;
using Pena_e_Arte.Application.Billing.PokSubscriptions;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Hourly POK reconciliation (W1 S3 Phase 5): catches up missed webhooks from POK's event list and checks POK-billed
/// studios whose paid period ended over 36 hours ago. The work is <see cref="ReconcilePokSubscriptionsCommand"/>.
/// </summary>
/// <remarks>
/// Retries are off, like SubscriptionLifecycleSweepJob: a failed run lands in Failed where the Hangfire alert sees it,
/// and the next hourly run re-reads the same 72 hours, so nothing is lost by not retrying.
/// </remarks>
[AutomaticRetry(Attempts = 0)]
public class PokSubscriptionReconciliationJob(ISender sender)
{
    public Task RunAsync(CancellationToken ct = default) => sender.Send(new ReconcilePokSubscriptionsCommand(), ct);
}
