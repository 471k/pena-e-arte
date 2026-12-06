using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// POST /api/v1/billing/subscription/pok-checkout (OwnerOnly, W1 S2; 404 unless <c>Billing:Provider = Pok</c>).
/// Creates the POK subscription for the plan the owner picked and returns POK's own checkout page. The POK
/// subscription is created only now (when the owner clicks pay), because its first period starts at creation.
/// The studio is NOT activated here: activation happens on the return page or from POK's webhook
/// (<see cref="PokActivation"/>). <c>Status</c> is left alone, so a trial keeps its trial until payment.
/// <para>Refusals, in order: not a paid plan; studio currency not ALL or EUR (ruling B); a live Stripe subscription
/// (use change plan); a paid period still running (an activated POK subscription: change plan; cash: it would pay
/// twice for the overlap); the plan not provisioned on the active merchant. Founding plans are never offered here (ruling D: eligibility is S5).</para>
/// <para>W1 S5a: while the launch offer is open (<see cref="ILaunchOffer"/>) and an active offer row exists for the plan,
/// interval and currency on the active merchant, that row is sold (the price the subscribe page shows); otherwise the
/// standard row. A missing standard row never falls back to an offer row. A pending offer checkout left open past the
/// end is replaced by a standard one (<see cref="ResolveExistingCheckoutAsync"/> reuses only the same row).</para>
/// <para>At most one live checkout per studio: a still-pending one for the same plan is reused; a pending one for
/// another plan is cancelled first (and if POK won't cancel it, the new checkout is refused); an expired or
/// canceled one is replaced. A stored subscription POK already reports active (paid, confirmation in flight) is
/// never replaced, so a slow confirmation can't lead to a second charge.</para>
/// </summary>
public record CreatePokSubscriptionCheckoutCommand(CreatePokCheckoutRequest Request) : IRequest<PokCheckoutResponse>;

public class CreatePokSubscriptionCheckoutValidator : AbstractValidator<CreatePokSubscriptionCheckoutCommand>
{
    public CreatePokSubscriptionCheckoutValidator()
    {
        RuleFor(c => c.Request.PlanId).NotEmpty();
        RuleFor(c => c.Request.BillingInterval)
            .Must(i => string.Equals(i, "Monthly", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(i, "Yearly", StringComparison.OrdinalIgnoreCase))
            .WithMessage("Billing interval must be Monthly or Yearly.");
    }
}

public class CreatePokSubscriptionCheckoutHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IPokSubscriptionClient pok,
    IBillingProviderSettings settings,
    ILaunchOffer launchOffer,
    TimeProvider clock,
    ILogger<CreatePokSubscriptionCheckoutHandler> logger)
    : IRequestHandler<CreatePokSubscriptionCheckoutCommand, PokCheckoutResponse>
{
    /// <summary>How long POK keeps the checkout link (and the pending subscription) usable.</summary>
    public const int CheckoutExpiresAfterMinutes = 30;

    /// <summary>The <c>PlanKind</c> log value for a standard plan row (W1 S5a).</summary>
    public const string PlanKindStandard = "standard";

    /// <summary>The <c>PlanKind</c> log value for a launch-offer plan row (W1 S5a).</summary>
    public const string PlanKindLaunchOffer = "launch_offer";

    public async Task<PokCheckoutResponse> Handle(CreatePokSubscriptionCheckoutCommand command, CancellationToken ct)
    {
        if (settings.Provider != BillingProvider.Pok)
            throw new NotFoundException("POK checkout", "disabled");
        string merchant = settings.ActiveMerchantId
            ?? throw new BusinessRuleViolationException("Card payment isn't available right now. Please try again later.");

        BillingInterval interval = Enum.Parse<BillingInterval>(command.Request.BillingInterval, ignoreCase: true);
        Guid planId = command.Request.PlanId;

        // 1. A paid core plan (Free is activated directly, without a checkout).
        if (!PokPlanCatalog.All.Any(d => d.PlanId == planId))
            throw new BusinessRuleViolationException("This plan can't be bought by card.");

        Subscription subscription = await db.Subscriptions
            .Include(s => s.Studio)
            .FirstOrDefaultAsync(s => s.StudioId == tenant.StudioId, ct)
            ?? throw new NotFoundException(nameof(Subscription), tenant.StudioId);

        // 2. The studio's own currency decides which prices it pays (ruling B).
        string currency = PokCurrencies.ForStudio(subscription.Studio?.Currency)
            ?? throw new BusinessRuleViolationException(
                "Set your studio's currency to ALL or EUR in Studio settings before paying by card.");

        // 3. A live Stripe subscription changes plan instead (S4).
        if (subscription is { Status: SubscriptionStatus.Active, StripeSubscriptionId: not null })
            throw new BusinessRuleViolationException("Your studio already has a card subscription. Use change plan instead.");
        // W1 S3 rulings §2: Stripe is still retrying a past-due card, so a POK checkout could charge twice.
        if (subscription is { Status: SubscriptionStatus.PastDue, StripeSubscriptionId: not null })
            throw new BusinessRuleViolationException(
                "Your card payment through our previous provider is still being retried, so paying here could charge you twice. Try again once those retries have ended, or contact support.");

        // 4. A paid period still running. Free (amount 0) passes: upgrading from Free is the normal case. A stored
        // POK id alone means nothing (a pending checkout stores it too), so the paid period is the marker: an
        // activated POK subscription has one (change plan instead), and so has cash (POK charges at checkout, so
        // the overlap would be paid twice).
        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (subscription is { Status: SubscriptionStatus.Active, BilledUnitAmount: > 0 } && subscription.CurrentPeriodEnd > now)
            throw new BusinessRuleViolationException(subscription.PokSubscriptionId is not null
                ? "Your studio already has a card subscription. Use change plan instead."
                : $"Your paid period runs until {subscription.CurrentPeriodEnd:d MMM yyyy}. You can switch to card payment from that date.");

        // 5. The plan must be provisioned on the active merchant (never a founding plan here). W1 S5a: the launch-offer
        // row while the offer is open and one exists, else the standard row; never an offer row for a missing standard
        // one. The oldest row wins if a duplicate ever exists (the one provisioned first, as the public plans read it).
        List<PokSubscriptionPlan> candidates = await db.PokSubscriptionPlans.AsNoTracking()
            .Where(p => p.PokMerchantId == merchant && p.PlanId == planId && p.BillingInterval == interval
                && p.Currency == currency && !p.IsFounding && p.IsActive)
            .OrderBy(p => p.CreatedAt)
            .ToListAsync(ct);
        PokSubscriptionPlan? offerPlan = launchOffer.IsOpen(now) ? candidates.FirstOrDefault(p => p.IsLaunchOffer) : null;
        PokSubscriptionPlan plan = offerPlan
            ?? candidates.FirstOrDefault(p => !p.IsLaunchOffer)
            ?? throw new BusinessRuleViolationException("This plan isn't available yet. Please try again later or contact us.");
        string planKind = plan.IsLaunchOffer ? PlanKindLaunchOffer : PlanKindStandard;

        string? reusable = await ResolveExistingCheckoutAsync(subscription, plan, ct);
        if (reusable is not null)
            return new PokCheckoutResponse(reusable);

        PokSubscriptionInfo created = await pok.CreateSubscriptionAsync(
            merchant, plan.PokPlanId, subscription.StudioId.ToString(), CheckoutExpiresAfterMinutes, ct);
        if (string.IsNullOrWhiteSpace(created.ConfirmUrl))
            throw new ServiceUnavailableException("POK didn't return a checkout page.");

        subscription.PokSubscriptionId = created.Id;
        subscription.PokSubscriptionPlanId = plan.Id;
        subscription.PokMerchantId = merchant;
        await db.SaveChangesAsync(ct);

        logger.LogInformation(
            "POK checkout started for studio {StudioId}, subscription {SubscriptionId}, POK subscription {PokSubscriptionPrefix}, plan kind {PlanKind}",
            subscription.StudioId, subscription.Id, PokIds.Prefix(created.Id), planKind);
        return new PokCheckoutResponse(created.ConfirmUrl);
    }

    /// <summary>The confirm URL to reuse, or null when a new POK subscription should be created.</summary>
    private async Task<string?> ResolveExistingCheckoutAsync(Subscription subscription, PokSubscriptionPlan plan, CancellationToken ct)
    {
        if (subscription.PokSubscriptionId is not { } existingId)
            return null;

        string existingMerchant = subscription.PokMerchantId ?? plan.PokMerchantId;
        PokSubscriptionInfo? existing = await pok.GetSubscriptionAsync(existingMerchant, existingId, ct);
        if (existing is null)
            return null;

        switch (existing.Status)
        {
            case "pending" when subscription.PokSubscriptionPlanId == plan.Id && !string.IsNullOrWhiteSpace(existing.ConfirmUrl):
                return existing.ConfirmUrl;

            case "pending":
                // Another plan (or no link): cancel it so only one checkout can ever be paid.
                try
                {
                    await pok.CancelSubscriptionAsync(existingMerchant, existingId, atPeriodEnd: false, ct);
                }
                catch (PokSubscriptionRequestRejectedException)
                {
                    logger.LogWarning("POK refused to cancel the pending checkout {PokSubscriptionPrefix} of studio {StudioId}",
                        PokIds.Prefix(existingId), subscription.StudioId);
                    throw new BusinessRuleViolationException(
                        $"You already have an open checkout for another plan. Finish it, or wait {CheckoutExpiresAfterMinutes} minutes for it to expire, then try again.");
                }

                return null;

            case "active" or "trialing" or "past_due":
                // Paid (or being charged) and not yet confirmed here: never start a second one.
                throw new BusinessRuleViolationException(
                    "We're still confirming your last payment. Please refresh the Billing page in a minute.");

            default:
                return null; // expired, canceled, unpaid: replace it.
        }
    }
}
