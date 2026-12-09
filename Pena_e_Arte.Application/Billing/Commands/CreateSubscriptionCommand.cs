using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.Commands;

/// <summary>
/// POST /api/v1/billing/subscription (OwnerOnly): the owner puts the studio on the Free plan, with no checkout.
/// <para>W9 (9 Dec 2026): Free is the only plan this activates. A paid plan is bought through POK's checkout
/// (<c>CreatePokSubscriptionCheckoutCommand</c>) or activated by the TattooOS team after a cash or transfer payment
/// (<c>ActivateSubscriptionManuallyCommand</c>); asking for one here is refused. Before W9 this command also created
/// a Stripe subscription for a Stripe-linked price, and activated a paid price with no Stripe link for a month
/// without any payment.</para>
/// </summary>
public record CreateSubscriptionCommand(CreateSubscriptionRequest Request) : IRequest<SubscriptionResponse>;

public class CreateSubscriptionHandler(
    IAppDbContext db,
    ICurrentTenant tenant)
    : IRequestHandler<CreateSubscriptionCommand, SubscriptionResponse>
{
    public const string PaidPlanMessage =
        "This plan is paid by card. Choose it on the Billing page and continue to the payment page.";

    public async Task<SubscriptionResponse> Handle(CreateSubscriptionCommand command, CancellationToken ct)
    {
        Domain.Entities.Plan plan = await db.Plans
            .Include(p => p.Prices)
            .FirstOrDefaultAsync(p => p.Id == command.Request.PlanId, ct)
            ?? throw new NotFoundException(nameof(Domain.Entities.Plan), command.Request.PlanId);

        Subscription subscription = await db.Subscriptions
            .Include(s => s.Studio)
            .FirstOrDefaultAsync(s => s.StudioId == tenant.StudioId, ct)
            ?? throw new NotFoundException(nameof(Subscription), tenant.StudioId);

        if (subscription.Status == SubscriptionStatus.Active)
            throw new BusinessRuleViolationException("Studio already has an active subscription.");

        BillingInterval requestedInterval =
            Enum.Parse<BillingInterval>(command.Request.BillingInterval, ignoreCase: true);

        PlanPrice price = await db.PlanPrices
            .FirstOrDefaultAsync(pp => pp.PlanId == plan.Id && pp.Interval == requestedInterval && pp.IsActive, ct)
            ?? throw new BusinessRuleViolationException(
                "This plan is not available at that billing interval. Please contact the platform.");

        // Only the Free plan (price 0) is activated here; FreePlanState is the one definition of "on Free".
        if (price.Price != 0)
            throw new BusinessRuleViolationException(PaidPlanMessage);

        // MRR 0 before and after, so no revenue event: the Free plan is never billed.
        FreePlanState.Apply(subscription, command.Request.PlanId, DateTime.UtcNow, pokSubscriptionEnded: false);

        // Choosing Free does NOT clear Studio.IsSolo. IsSolo's own doc comment says "never set any other way" than
        // RegisterSoloArtistCommand for a reason: both AcceptStudioJoinInviteCommand and
        // InviteSoloArtistToJoinCommand hard-gate on IsSolo to decide whether an account is eligible to send or
        // receive a studio-join invite. See docs/claude/architecture.md Decisions Log.

        // The pending referral code is cleared at the studio's first plan choice, as before (nothing is discounted
        // on Free, so no redemption is recorded).
        if (subscription.Studio?.PendingReferralCodeId is not null)
            subscription.Studio.PendingReferralCodeId = null;

        await db.SaveChangesAsync(ct);

        return Map(subscription);
    }

    // StripeSubscriptionId: always null since W9. The field stays in the response for browser tabs still running a
    // bundle from before W9 (it read a missing value as "paid by card through Stripe"); it can go after one release.
    internal static SubscriptionResponse Map(Subscription s) => new(
        s.Id, s.StudioId, s.PlanId, s.BillingInterval.ToString(),
        s.PendingPlanId, s.PendingBillingInterval?.ToString(), s.Status.ToString(),
        s.TrialExpiresAt, s.CurrentPeriodEnd, s.GracePeriodEnd, StripeSubscriptionId: null,
        s.CancelAtPeriodEnd, PastDueSince: s.PastDueSince);
}
