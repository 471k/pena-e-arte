using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Studios.Commands;

public record SuspendStudioCommand(Guid StudioId) : IRequest<SuspendStudioResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.StudioSuspended;
    public string AuditTargetType => AuditTargetTypes.Studio;
    public Guid AuditTargetId => StudioId;
    public Guid? AuditStudioId => StudioId;
}

public class SuspendStudioHandler(
    IAppDbContext db,
    ISubscriptionAccessService subscriptionAccess,
    IStripeBillingService stripe,
    PokCancellation pokCancellation,
    IJobScheduler jobs,
    ILogger<SuspendStudioHandler> logger)
    : IRequestHandler<SuspendStudioCommand, SuspendStudioResponse>
{
    public async Task<SuspendStudioResponse> Handle(SuspendStudioCommand command, CancellationToken ct)
    {
        Studio studio = await db.Studios
            .FirstOrDefaultAsync(s => s.Id == command.StudioId, ct)
            ?? throw new NotFoundException(nameof(Studio), command.StudioId);

        // Read untracked: a POK-billed studio's row is re-read by PokSubscriptionSync below, which must not find it
        // tracked (W1 S4a). Nothing here writes to the subscription itself.
        Subscription? subscription = await db.Subscriptions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.StudioId == command.StudioId, ct);

        studio.IsActive = false;

        // Only a subscription that is actually billing pauses, and only once — a second suspend,
        // or a PastDue/Cancelled/never-billed subscription, has nothing to pause. Same
        // transaction as the IsActive flip below.
        if (subscription is { Status: SubscriptionStatus.Active } activeSubscription)
        {
            decimal mrr = MrrRules.MonthlyEquivalent(activeSubscription);
            RevenueEventType? latestType = await RevenueEventRecorder.LatestTypeAsync(db, activeSubscription.Id, ct);
            if (mrr > 0m && latestType != RevenueEventType.Paused)
                RevenueEventRecorder.Record(db, activeSubscription, mrr, mrr, RevenueEventType.Paused,
                    nameof(SuspendStudioHandler), stripeEventId: null);
        }

        await db.SaveChangesAsync(ct);
        await subscriptionAccess.InvalidateCacheAsync(command.StudioId, ct);

        // W1 S4a (S4-5): suspending a studio that pays by card through POK cancels its POK subscription at once, with no
        // refund (Terms §8(e)); the studio moves to Free and subscribes again after an unsuspension. The suspension
        // stands whatever POK answers: if POK can't be told now, a job keeps telling it (Hangfire retries, then an
        // Error log at the cap for the alerting).
        bool pokCancelPending = false;
        if (await PokBilledSubscription.TryLoadAsync(db, command.StudioId, ct) is { BilledOnPok: true } billed)
        {
            try
            {
                await pokCancellation.CancelAsync(billed, atPeriodEnd: false, nameof(SuspendStudioHandler), ct);
            }
            catch (Exception ex) when (ex is ServiceUnavailableException or ConflictException)
            {
                logger.LogError(ex, "POK cancel on suspension failed for studio {StudioId}; the suspension stands and a job retries",
                    command.StudioId);
                jobs.EnqueuePokCancelOnSuspension(command.StudioId);
                pokCancelPending = true;
            }
        }

        // D6 — suspension blocks every login, so continuing to charge the card would bill a
        // studio that cannot use the product. Best-effort, same pattern as
        // CancelSubscriptionHandler: the DB change stands regardless of Stripe's outcome.
        string? stripeSubscriptionId = subscription?.StripeSubscriptionId;
        if (stripeSubscriptionId is not null && subscription!.Status != SubscriptionStatus.Cancelled)
        {
            try
            {
                await stripe.PauseCollectionAsync(stripeSubscriptionId, ct);
            }
            catch (Exception ex)
            {
                logger.LogError(ex,
                    "Failed to pause Stripe collection for subscription {StripeSubscriptionId} "
                    + "(studio {StudioId}) — manual Stripe action required",
                    stripeSubscriptionId, studio.Id);
            }
        }

        return new SuspendStudioResponse(pokCancelPending);
    }
}

public class SuspendStudioValidator : AbstractValidator<SuspendStudioCommand>
{
    public SuspendStudioValidator()
    {
        RuleFor(x => x.StudioId).NotEmpty();
    }
}
