using Hangfire;
using MediatR;
using Pena_e_Arte.Application.Billing.PokSubscriptions;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// S5b: hourly, the move of launch-offer subscribers to the standard price (<see cref="RunLaunchOfferStepUpCommand"/>).
/// Does nothing while <c>LaunchOffer:StepUpEnabled</c> is off.
/// </summary>
[AutomaticRetry(Attempts = 0)]
public class LaunchOfferStepUpJob(ISender sender)
{
    public async Task RunAsync(CancellationToken ct = default) =>
        await sender.Send(new RunLaunchOfferStepUpCommand(), ct);
}
