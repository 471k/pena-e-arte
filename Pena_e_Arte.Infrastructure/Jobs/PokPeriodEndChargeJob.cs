using Hangfire;
using MediatR;
using Pena_e_Arte.Application.Billing.PokSubscriptions;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// S4-auto: every 15 minutes, the saved-card charges due at a POK period end (<see cref="RunPokPeriodEndChargesCommand"/>).
/// Does nothing while <c>PokSubscriptions:SavedCardPlanChangeEnabled</c> is off.
/// </summary>
/// <remarks>Retries are off, like the other POK jobs: each charge is decided from its stored row and POK's state, so the
/// next run picks up where this one stopped, and a Hangfire retry could only repeat what the next run does.</remarks>
[AutomaticRetry(Attempts = 0)]
public class PokPeriodEndChargeJob(ISender sender)
{
    public async Task RunAsync(CancellationToken ct = default) =>
        await sender.Send(new RunPokPeriodEndChargesCommand(), ct);
}
