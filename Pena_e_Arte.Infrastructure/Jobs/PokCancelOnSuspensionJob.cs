using Hangfire;
using Hangfire.Server;
using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// W1 S4a (S4-5): enqueued by the suspension when POK couldn't be told to cancel the studio's card subscription. Hangfire
/// retries it (its own growing delay between tries) up to <see cref="MaxRetries"/> times; the last failure logs one Error
/// with a stable message template, which the error alerting picks up, so a person cancels it in POK Business. The
/// command is idempotent: it does nothing once the studio is no longer billed on POK.
/// </summary>
[AutomaticRetry(Attempts = MaxRetries, OnAttemptsExceeded = AttemptsExceededAction.Fail)]
public class PokCancelOnSuspensionJob(
    ISender sender, IBillingProviderSettings billing, ILogger<PokCancelOnSuspensionJob> logger)
{
    public const int MaxRetries = 10;

    /// <param name="context">Filled in by Hangfire (pass null when enqueueing); gives the retry count.</param>
    public async Task ExecuteAsync(Guid studioId, PerformContext? context, CancellationToken ct = default)
    {
        if (PokJobSwitch.Skips(billing, logger, nameof(PokCancelOnSuspensionJob)))
            return;

        int retriesSoFar = context?.GetJobParameter<int>("RetryCount") ?? 0;
        try
        {
            await sender.Send(new CancelPokAfterSuspensionCommand(studioId), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException && IsLastTry(retriesSoFar))
        {
            logger.LogError(ex, "POK cancel after suspension gave up for studio {StudioId} after {Attempts} attempts; cancel it in POK Business",
                studioId, retriesSoFar + 1);
            throw;
        }
    }

    internal static bool IsLastTry(int retriesSoFar) => retriesSoFar >= MaxRetries;
}
