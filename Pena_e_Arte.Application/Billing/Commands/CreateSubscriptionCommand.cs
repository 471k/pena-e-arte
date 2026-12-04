using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.Commands;

public record CreateSubscriptionCommand(CreateSubscriptionRequest Request) : IRequest<SubscriptionResponse>;

public class CreateSubscriptionHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IStripeBillingService billing,
    IStripeDiscountService discounts,
    IReferralRewardService rewardService,
    ISender sender,
    ILogger<CreateSubscriptionHandler> logger)
    : IRequestHandler<CreateSubscriptionCommand, SubscriptionResponse>
{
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

        string? priceId = price.StripePriceId;

        // Resolve referral discount — re-validate at subscription time as a safety net
        string? couponId = null;
        bool discountApplied = false;
        ReferralCode? pendingCode = null;

        // A Free plan (price == 0) has nothing to discount — skip coupon creation
        // entirely rather than let it fail harmlessly into the catch block below.
        if (price.Price > 0 && subscription.Studio?.PendingReferralCodeId is Guid refCodeId)
        {
            pendingCode = await db.ReferralCodes
                .FirstOrDefaultAsync(r => r.Id == refCodeId && r.IsActive, ct);

            if (pendingCode is not null &&
                (pendingCode.ExpiresAt is null || pendingCode.ExpiresAt >= DateTime.UtcNow))
            {
                try
                {
                    // Idempotency key scoped by price, not just studio — retries don't create
                    // a second coupon for the same studio, and a studio that picks a
                    // different price doesn't collide with a prior attempt's key.
                    string idempotencyKey = $"referral-coupon-{tenant.StudioId}-{price.StripePriceId}";
                    ReferralCouponRequest request = new(
                        requestedInterval, price.StripePriceId, ReferralRewardAmount.OneMonthOf(plan),
                        idempotencyKey);
                    couponId = await discounts.CreateReferralCouponAsync(request, ct);
                    discountApplied = true;
                    logger.LogInformation(
                        "Applying referral discount via coupon for studio {@StudioId} from code {@ReferralCodeId}",
                        tenant.StudioId, refCodeId);
                }
                catch (Exception ex)
                {
                    // Discount failure is non-fatal — subscription still created
                    logger.LogWarning(ex,
                        "Failed to create referral coupon for studio {@StudioId}; continuing without discount",
                        tenant.StudioId);
                }
            }
            else
            {
                logger.LogInformation(
                    "Referral code {@ReferralCodeId} is no longer valid at subscription time; skipping discount",
                    refCodeId);
            }
        }

        // A Free plan (price == 0, no Stripe price): FreePlanState below is the one definition of "on Free".
        bool isFree = priceId is null && price.Price == 0;
        DateTime periodEnd = default;

        if (priceId is not null && subscription.Studio is not null)
        {
            if (subscription.Studio.StripeCustomerId is null)
            {
                subscription.Studio.StripeCustomerId =
                    await billing.CreateCustomerAsync(subscription.Studio.OwnerEmail, ct);
            }

            (string stripeSubId, periodEnd) = await billing.CreateSubscriptionAsync(
                subscription.Studio.StripeCustomerId!, priceId, couponId, ct);

            subscription.StripeSubscriptionId = stripeSubId;
        }
        else if (!isFree)
        {
            // Cash-billed paid plan: one month at a time (Free never expires: FreePlanState).
            periodEnd = DateTime.UtcNow.AddMonths(1);
        }

        decimal mrrBefore = RevenueEventRecorder.MrrBeforeActivation(subscription);

        if (isFree)
        {
            FreePlanState.Apply(subscription, command.Request.PlanId, DateTime.UtcNow, pokSubscriptionEnded: false);
        }
        else
        {
            subscription.PlanId = command.Request.PlanId;
            subscription.BillingInterval = requestedInterval;
            subscription.Status = SubscriptionStatus.Active;
            subscription.CurrentPeriodEnd = periodEnd;
            subscription.TrialExpiresAt = null;
            subscription.BilledUnitAmount = price.Price;
            subscription.BilledQuantity = 1;
            subscription.BilledCurrency = MrrRules.PlatformCurrency;
        }

        await RevenueEventRecorder.RecordActivationAsync(
            db, subscription, mrrBefore, MrrRules.MonthlyEquivalent(subscription),
            nameof(CreateSubscriptionHandler), ct);

        // Upgrading off the Free plan does NOT clear Studio.IsSolo. IsSolo's own doc comment
        // says "never set any other way" than RegisterSoloArtistCommand for a reason: both
        // AcceptStudioJoinInviteCommand and InviteSoloArtistToJoinCommand hard-gate on IsSolo to
        // decide whether an account is eligible to send/receive a studio-join invite. A studio
        // that's still functionally solo (one owner-artist, no formal multi-staff registration)
        // but paying for more storage or appointment quota shouldn't silently lose access to
        // that feature — see docs/claude/architecture.md Decisions Log.

        // Record redemption only when a discount was actually applied
        ReferralRedemption? newRedemption = null;
        if (pendingCode is not null && discountApplied)
        {
            newRedemption = new ReferralRedemption
            {
                ReferralCodeId = pendingCode.Id,
                NewStudioId = tenant.StudioId,
                DiscountApplied = true,
            };
            db.ReferralRedemptions.Add(newRedemption);

            if (pendingCode.IsSingleUse)
                pendingCode.IsActive = false;
        }

        // Always clear the pending code regardless of outcome
        if (subscription.Studio?.PendingReferralCodeId is not null)
            subscription.Studio.PendingReferralCodeId = null;

        await db.SaveChangesAsync(ct);

        // Reward the referrer now that the referred studio's discount is committed.
        // Non-fatal: failure is logged inside RewardReferrerAsync; subscription is not rolled back.
        if (newRedemption is not null)
            await rewardService.RewardReferrerAsync(newRedemption.Id, ct);

        // The Stripe subscription was created above but its id was only just saved, so its first
        // invoice.paid webhook may already have been dropped — record it now (best-effort, last).
        if (subscription.StripeSubscriptionId is string stripeSubscriptionId)
            await LatestInvoiceRecorder.RecordAsync(billing, sender, logger, stripeSubscriptionId, ct);

        return Map(subscription);
    }

    internal static SubscriptionResponse Map(Subscription s) => new(
        s.Id, s.StudioId, s.PlanId, s.BillingInterval.ToString(),
        s.PendingPlanId, s.PendingBillingInterval?.ToString(), s.Status.ToString(),
        s.TrialExpiresAt, s.CurrentPeriodEnd, s.GracePeriodEnd, s.StripeSubscriptionId,
        s.CancelAtPeriodEnd, PastDueSince: s.PastDueSince);
}
