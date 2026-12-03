using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// Processes one stored POK subscription event (W1 S2: activation only), from <c>ProcessPokSubscriptionEventJob</c>.
/// Handled: <c>subscription.created</c> with status active, and <c>subscription.charged</c> for the FIRST charge
/// (<c>cyclesCompleted == 1</c>). The event body has no <c>cyclesCompleted</c> (POK docs: data.subscription carries
/// only ids, status and period dates), so the count comes from the GET this command makes anyway. Handled events get
/// <c>ProcessedAt</c>; every other event (renewals, failures, cancellations: S3) is left unprocessed, without an
/// error, so S3 can process it later.
/// <para>Platform scope: no tenant context in a job. <see cref="Subscription"/>, <see cref="PokSubscriptionEvent"/>
/// and <see cref="PokSubscriptionPlan"/> carry no tenant query filter (like the Stripe webhook handlers' reads), so no
/// <c>IgnoreQueryFilters()</c> is needed.</para>
/// </summary>
public record ProcessPokSubscriptionEventCommand(Guid PokSubscriptionEventId) : IRequest;

public class ProcessPokSubscriptionEventValidator : AbstractValidator<ProcessPokSubscriptionEventCommand>
{
    public ProcessPokSubscriptionEventValidator()
    {
        RuleFor(c => c.PokSubscriptionEventId).NotEmpty();
    }
}

public class ProcessPokSubscriptionEventHandler(
    IAppDbContext db,
    IPokSubscriptionClient pok,
    TimeProvider clock,
    ILogger<ProcessPokSubscriptionEventHandler> logger)
    : IRequestHandler<ProcessPokSubscriptionEventCommand>
{
    public const string CreatedEvent = "subscription.created";
    public const string ChargedEvent = "subscription.charged";

    public async Task Handle(ProcessPokSubscriptionEventCommand command, CancellationToken ct)
    {
        PokSubscriptionEvent? stored = await db.PokSubscriptionEvents
            .FirstOrDefaultAsync(e => e.Id == command.PokSubscriptionEventId, ct);
        if (stored is null || stored.ProcessedAt is not null)
            return;

        bool candidate = stored.EventType == ChargedEvent
            || (stored.EventType == CreatedEvent && stored.SubscriptionStatus == "active");
        if (!candidate)
            return; // S3's events: left unprocessed on purpose.

        string pokPrefix = PokIds.Prefix(stored.PokSubscriptionId);
        Subscription? subscription = await db.Subscriptions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.PokSubscriptionId == stored.PokSubscriptionId, ct);
        if (subscription?.PokMerchantId is null)
        {
            // Not (or no longer) any studio's current POK subscription: nothing to activate.
            logger.LogWarning("POK event {EventType} for {PokSubscriptionPrefix} matches no studio; marked processed",
                stored.EventType, pokPrefix);
            await MarkProcessedAsync(stored, ct);
            return;
        }

        PokSubscriptionInfo? pokSubscription = await pok.GetSubscriptionAsync(subscription.PokMerchantId, stored.PokSubscriptionId, ct);
        if (pokSubscription is null)
        {
            logger.LogWarning("POK event {EventType}: POK no longer knows {PokSubscriptionPrefix}; marked processed",
                stored.EventType, pokPrefix);
            await MarkProcessedAsync(stored, ct);
            return;
        }

        // Only the first charge activates; a renewal charge is S3's (left unprocessed).
        if (stored.EventType == ChargedEvent && pokSubscription.CyclesCompleted != 1)
            return;

        PokActivationResult result = await PokActivation.ActivateAsync(
            db, subscription.StudioId, pokSubscription, clock, nameof(ProcessPokSubscriptionEventHandler), logger, ct);

        logger.LogInformation("POK event {EventType} for {PokSubscriptionPrefix}, studio {StudioId}, subscription {SubscriptionId}: {Outcome}",
            stored.EventType, pokPrefix, subscription.StudioId, subscription.Id, result.Outcome);
        await MarkProcessedAsync(stored, ct);
    }

    private async Task MarkProcessedAsync(PokSubscriptionEvent stored, CancellationToken ct)
    {
        stored.ProcessedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }
}
