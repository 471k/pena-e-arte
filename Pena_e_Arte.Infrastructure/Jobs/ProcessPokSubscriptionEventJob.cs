using MediatR;
using Pena_e_Arte.Application.Billing.PokSubscriptions;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Processes one stored, verified POK subscription event (W1 S2: activation only). Enqueued by the webhook after the
/// save, so POK gets its 2xx within its 10-second window and the work happens here. The command is idempotent, so a
/// Hangfire retry or a duplicate enqueue does nothing the second time.
/// </summary>
public class ProcessPokSubscriptionEventJob(ISender sender)
{
    public Task ExecuteAsync(Guid pokSubscriptionEventId, CancellationToken ct = default) =>
        sender.Send(new ProcessPokSubscriptionEventCommand(pokSubscriptionEventId), ct);
}
