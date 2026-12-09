using Hangfire;
using Hangfire.Server;
using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// W1 S4c: enqueued when an upgrade switched the studio to its new POK subscription but POK didn't cancel the one it
/// replaced (the owner would otherwise be charged for both). Hangfire retries it up to <see cref="MaxRetries"/> times
/// with its own growing delay; the last failure logs one Error with a stable message template, which the error alerting
/// picks up, so a person cancels it in POK Business. The command is idempotent.
/// </summary>
[AutomaticRetry(Attempts = MaxRetries, OnAttemptsExceeded = AttemptsExceededAction.Fail)]
public class PokCancelReplacedSubscriptionJob(
    ISender sender, IBillingProviderSettings billing, ILogger<PokCancelReplacedSubscriptionJob> logger)
{
    public const int MaxRetries = 10;

    /// <param name="context">Filled in by Hangfire (pass null when enqueueing); gives the retry count.</param>
    public async Task ExecuteAsync(Guid upgradeId, PerformContext? context, CancellationToken ct = default)
    {
        if (PokJobSwitch.Skips(billing, logger, nameof(PokCancelReplacedSubscriptionJob)))
            return;

        int retriesSoFar = context?.GetJobParameter<int>("RetryCount") ?? 0;
        try
        {
            await sender.Send(new CancelReplacedPokSubscriptionCommand(upgradeId), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && retriesSoFar >= MaxRetries)
        {
            logger.LogError(ex, "POK cancel of a replaced subscription gave up for upgrade {UpgradeId} after {Attempts} attempts; cancel it in POK Business",
                upgradeId, retriesSoFar + 1);
            throw;
        }
    }
}
