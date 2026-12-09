using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Processes one stored, verified POK subscription event (W1 S2: activation only). Enqueued by the webhook after the
/// save, so POK gets its 2xx within its 10-second window and the work happens here. The command is idempotent, so a
/// Hangfire retry or a duplicate enqueue does nothing the second time.
/// </summary>
public class ProcessPokSubscriptionEventJob(
    ISender sender, IBillingProviderSettings billing, ILogger<ProcessPokSubscriptionEventJob> logger)
{
    public Task ExecuteAsync(Guid pokSubscriptionEventId, CancellationToken ct = default) =>
        PokJobSwitch.Skips(billing, logger, nameof(ProcessPokSubscriptionEventJob))
            ? Task.CompletedTask
            : sender.Send(new ProcessPokSubscriptionEventCommand(pokSubscriptionEventId), ct);
}
