using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// POST /api/v1/billing/subscription/pok-checkout/finalize (OwnerOnly, W1 S2): the return page asks whether the
/// payment went through. The id in the return URL is NOT trusted: it must equal the caller's own stored
/// <c>PokSubscriptionId</c> (a mismatch answers exactly like "not found"), and the state comes from POK's GET.
/// active → activate (<see cref="PokActivation"/>); pending → "pending" (the page asks again); expired or
/// canceled → "failed"; past_due/unpaid on a subscription the studio already pays on → "current" (W1 S3).
/// <para>W1 S4c: the id may also be the caller's own open upgrade checkout (<see cref="PokUpgrade"/>): active → the
/// upgrade completes (<see cref="PokUpgradeCompletion"/>) and answers "active"; pending → "pending"; ended unpaid →
/// "failed" (nothing changed). Any other studio's upgrade answers like "not found".</para>
/// </summary>
public record FinalizePokCheckoutCommand(string SubscriptionId) : IRequest<PokCheckoutStatusResponse>;

public class FinalizePokCheckoutValidator : AbstractValidator<FinalizePokCheckoutCommand>
{
    public FinalizePokCheckoutValidator()
    {
        RuleFor(c => c.SubscriptionId).NotEmpty().MaximumLength(64);
    }
}

public class FinalizePokCheckoutHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IPokSubscriptionClient pok,
    IBillingProviderSettings settings,
    TimeProvider clock,
    PokUpgradeCompletion upgrades,
    ILogger<FinalizePokCheckoutHandler> logger)
    : IRequestHandler<FinalizePokCheckoutCommand, PokCheckoutStatusResponse>
{
    public async Task<PokCheckoutStatusResponse> Handle(FinalizePokCheckoutCommand command, CancellationToken ct)
    {
        if (settings.Provider != BillingProvider.Pok)
            throw new NotFoundException("POK checkout", "disabled");

        // AsNoTracking: PokActivation re-reads the row under its lock and must not get this copy back.
        Subscription? stored = await db.Subscriptions.AsNoTracking()
            .FirstOrDefaultAsync(s => s.StudioId == tenant.StudioId, ct);
        if (stored is not null && stored.PokSubscriptionId != command.SubscriptionId)
            return await FinalizeUpgradeAsync(stored.StudioId, command.SubscriptionId, ct);
        if (stored?.PokSubscriptionId is not { } storedId || stored.PokMerchantId is null)
            throw new NotFoundException("POK checkout", "unknown");

        PokSubscriptionInfo pokSubscription = await pok.GetSubscriptionAsync(stored.PokMerchantId, storedId, ct)
            ?? throw new NotFoundException("POK checkout", "unknown");

        switch (pokSubscription.Status)
        {
            case "active":
                PokActivationResult result = await PokActivation.ActivateAsync(
                    db, stored.StudioId, pokSubscription, clock, nameof(FinalizePokCheckoutHandler), logger, ct);
                return result.Outcome is PokActivationOutcome.Activated or PokActivationOutcome.AlreadyActive
                    ? new PokCheckoutStatusResponse("active", CreateSubscriptionHandler.Map(result.Subscription!))
                    : throw new NotFoundException("POK checkout", "unknown");

            case "pending":
                return new PokCheckoutStatusResponse("pending", null);

            case "expired" or "canceled":
                return new PokCheckoutStatusResponse("failed", null);

            case "past_due" or "unpaid" when stored.Status is SubscriptionStatus.Active or SubscriptionStatus.PastDue:
                // Not a checkout any more: the studio already pays on this subscription (the owner re-opened the return
                // page, e.g. after a failed renewal). "current" stops the page asking and sends the owner to Billing.
                return new PokCheckoutStatusResponse("current", null);

            default:
                // trialing / past_due / unpaid: not a state a fresh checkout of our (trial-less) plans ends in.
                logger.LogWarning("POK checkout {PokSubscriptionPrefix} of studio {StudioId} returned an unexpected status",
                    PokIds.Prefix(storedId), stored.StudioId);
                return new PokCheckoutStatusResponse("pending", null);
        }
    }

    private async Task<PokCheckoutStatusResponse> FinalizeUpgradeAsync(Guid studioId, string pokSubscriptionId, CancellationToken ct)
    {
        PokUpgrade upgrade = await db.PokUpgrades.AsNoTracking()
            .FirstOrDefaultAsync(u => u.StudioId == studioId && u.PokSubscriptionId == pokSubscriptionId, ct)
            ?? throw new NotFoundException("POK checkout", "unknown");

        PokSubscriptionInfo pokSubscription = await pok.GetSubscriptionAsync(upgrade.PokMerchantId, upgrade.PokSubscriptionId, ct)
            ?? throw new NotFoundException("POK checkout", "unknown");

        PokUpgradeOutcome outcome = await upgrades.CompleteAsync(pokSubscription, nameof(FinalizePokCheckoutHandler), ct);
        switch (outcome)
        {
            case PokUpgradeOutcome.Completed or PokUpgradeOutcome.AlreadyCompleted:
                Subscription after = await db.Subscriptions.AsNoTracking().FirstAsync(s => s.StudioId == studioId, ct);
                return new PokCheckoutStatusResponse("active", CreateSubscriptionHandler.Map(after));
            case PokUpgradeOutcome.Abandoned:
                return new PokCheckoutStatusResponse("failed", null);
            default:
                return new PokCheckoutStatusResponse("pending", null);
        }
    }
}
