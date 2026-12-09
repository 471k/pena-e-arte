using System.Runtime.ExceptionServices;
using Hangfire;
using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Hourly POK reconciliation (W1 S3 Phase 5): catches up missed webhooks from POK's event list and checks POK-billed
/// studios whose paid period ended over 36 hours ago. The work is <see cref="ReconcilePokSubscriptionsCommand"/>. Then
/// (W1 S4c) the reminders of scheduled plan changes (<see cref="SendPokPlanChangeRemindersCommand"/>), which run even
/// when the reconciliation failed; its error is rethrown afterwards, so the run still lands in Failed.
/// W9: with <c>Billing:Provider = None</c> the run does nothing (<see cref="PokJobSwitch"/>).
/// </summary>
/// <remarks>
/// Retries are off, like SubscriptionLifecycleSweepJob: a failed run lands in Failed where the Hangfire alert sees it,
/// and the next hourly run re-reads the same 72 hours, so nothing is lost by not retrying.
/// </remarks>
[AutomaticRetry(Attempts = 0)]
public class PokSubscriptionReconciliationJob(
    ISender sender, IBillingProviderSettings billing, ILogger<PokSubscriptionReconciliationJob> logger)
{
    public async Task RunAsync(CancellationToken ct = default)
    {
        if (PokJobSwitch.Skips(billing, logger, nameof(PokSubscriptionReconciliationJob)))
            return;

        ExceptionDispatchInfo? reconcileFailure = null;
        try
        {
            await sender.Send(new ReconcilePokSubscriptionsCommand(), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            reconcileFailure = ExceptionDispatchInfo.Capture(ex);
        }

        await sender.Send(new SendPokPlanChangeRemindersCommand(), ct);
        reconcileFailure?.Throw();
    }
}
