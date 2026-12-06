using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

public enum PokActivationOutcome
{
    /// <summary>The studio was activated now (one revenue event recorded).</summary>
    Activated,

    /// <summary>It was already active on this POK subscription: nothing changed, no second revenue event.</summary>
    AlreadyActive,

    /// <summary>The studio's stored POK subscription is a different one (or the studio is gone): nothing changed.</summary>
    NotCurrent,

    /// <summary>POK doesn't report the subscription as active: nothing changed.</summary>
    NotActiveOnPok,
}

public sealed record PokActivationResult(PokActivationOutcome Outcome, Subscription? Subscription);

/// <summary>
/// The one activation both paths call (W1 S2): the owner's return page (<see cref="FinalizePokCheckoutCommand"/>) and
/// the webhook job (<see cref="ProcessPokSubscriptionEventCommand"/>). Modelled on the Stripe activation: plan,
/// interval, billed amount/quantity/currency, Active, period end from POK, trial cleared, one revenue event.
/// <para>Runs under <see cref="IAppDbContext.ClaimSubscriptionAsync"/> (row lock on the studio's subscription), and
/// re-reads the row inside it, so when both paths arrive together the second one waits, sees the first one's
/// commit and returns <see cref="PokActivationOutcome.AlreadyActive"/>. Callers must not have the subscription
/// tracked already (read it with AsNoTracking), or the re-read would return their stale copy.</para>
/// <para>Referral redemptions are not touched: POK has no coupon, so nothing was discounted (PR note).</para>
/// </summary>
public static class PokActivation
{
    public static async Task<PokActivationResult> ActivateAsync(
        IAppDbContext db, Guid studioId, PokSubscriptionInfo pokSubscription, TimeProvider clock, string source,
        ILogger logger, CancellationToken ct)
    {
        if (pokSubscription.Status != "active")
            return new PokActivationResult(PokActivationOutcome.NotActiveOnPok, null);

        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, ct);

        Subscription? subscription = await db.Subscriptions
            .Include(s => s.Studio)
            .FirstOrDefaultAsync(s => s.StudioId == studioId, ct);
        if (subscription is null || subscription.PokSubscriptionId != pokSubscription.Id)
        {
            logger.LogWarning("POK activation skipped for studio {StudioId}: POK subscription {PokSubscriptionPrefix} is not the stored one",
                studioId, PokIds.Prefix(pokSubscription.Id));
            return new PokActivationResult(PokActivationOutcome.NotCurrent, subscription);
        }

        PokSubscriptionPlan? plan = subscription.PokSubscriptionPlanId is { } planRowId
            ? await db.PokSubscriptionPlans.FirstOrDefaultAsync(p => p.Id == planRowId, ct)
            : null;
        if (plan is null)
        {
            logger.LogError("POK activation skipped for studio {StudioId}: the stored POK plan row is missing", studioId);
            return new PokActivationResult(PokActivationOutcome.NotCurrent, subscription);
        }

        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (IsActivated(subscription, plan, now))
            return new PokActivationResult(PokActivationOutcome.AlreadyActive, subscription);

        decimal mrrBefore = RevenueEventRecorder.MrrBeforeActivation(subscription);

        subscription.PlanId = plan.PlanId;
        subscription.BillingInterval = plan.BillingInterval;
        subscription.BilledUnitAmount = plan.Amount;
        subscription.BilledQuantity = 1;
        subscription.BilledCurrency = plan.Currency.ToLowerInvariant();
        subscription.Status = SubscriptionStatus.Active;
        subscription.CurrentPeriodEnd = pokSubscription.CurrentPeriodEnd ?? DefaultPeriodEnd(now, plan.BillingInterval);
        subscription.TrialExpiresAt = null;
        // W1 S4c: the plan a scheduled change waited for is now bought (or the owner chose another): nothing pending.
        subscription.PendingPlanId = null;
        subscription.PendingBillingInterval = null;

        await RevenueEventRecorder.RecordActivationAsync(
            db, subscription, mrrBefore, MrrRules.MonthlyEquivalent(subscription), source, ct);

        await db.SaveChangesAsync(ct);
        await claim.CommitAsync(ct);

        logger.LogInformation("POK subscription {PokSubscriptionPrefix} activated studio {StudioId}, subscription {SubscriptionId} via {Source}",
            PokIds.Prefix(pokSubscription.Id), studioId, subscription.Id, source);
        return new PokActivationResult(PokActivationOutcome.Activated, subscription);
    }

    /// <summary>
    /// Already activated on this plan row. The period end must be in the future, so a cash studio whose period just
    /// ended and who buys the same plan by card (same plan, amount and currency) is activated, not skipped.
    /// </summary>
    internal static bool IsActivated(Subscription subscription, PokSubscriptionPlan plan, DateTime now) =>
        subscription.Status == SubscriptionStatus.Active
        && subscription.PlanId == plan.PlanId
        && subscription.BillingInterval == plan.BillingInterval
        && subscription.BilledUnitAmount == plan.Amount
        && string.Equals(subscription.BilledCurrency, plan.Currency, StringComparison.OrdinalIgnoreCase)
        && subscription.CurrentPeriodEnd > now;

    // POK always sends currentPeriodEnd for an active subscription; this only keeps a null from leaving the studio
    // without an end date.
    private static DateTime DefaultPeriodEnd(DateTime now, BillingInterval interval) =>
        interval == BillingInterval.Yearly ? now.AddYears(1) : now.AddMonths(1);
}
