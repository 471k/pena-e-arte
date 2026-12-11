using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

public enum PokUpgradeOutcome
{
    /// <summary>The POK subscription isn't any upgrade's checkout.</summary>
    NotAnUpgrade,

    /// <summary>POK doesn't report it active yet (still pending): nothing changed.</summary>
    NotPaidYet,

    /// <summary>The checkout ended unpaid: the upgrade is marked abandoned, nothing else changed.</summary>
    Abandoned,

    /// <summary>The studio moved to the new plan now (one revenue row, the refund owed, the old subscription cancelled).</summary>
    Completed,

    /// <summary>Another path completed it first: nothing changed.</summary>
    AlreadyCompleted,
}

/// <summary>
/// W1 S4c (D15): finishes an upgrade of a POK card plan once POK reports the new subscription active. Every path calls it:
/// the owner's return page (<see cref="FinalizePokCheckoutHandler"/>), the event job
/// (<see cref="ProcessPokSubscriptionEventHandler"/>) and so the hourly catch-up. Under the studio's subscription lock it
/// re-reads the <see cref="PokUpgrade"/> row, so two paths arriving together complete it once.
/// <para>Order: the switch first (the studio paid for the new plan, so it gets it), then the refund owed for the unused
/// part of the old charge (the amount the owner confirmed, <see cref="PokCancellation.RecordOwedRefundAsync"/>, once per
/// charge), then the old POK subscription is cancelled immediately. Because the row now holds the new subscription, the
/// old one's later <c>canceled</c> event matches no studio and changes nothing (no drop to Free, no churn row). If POK
/// doesn't answer the old cancel, <c>PokCancelReplacedSubscriptionJob</c> retries it.</para>
/// <para>Platform scope: no tenant query filter on these tables. Logs ids only (POK ids by prefix).</para>
/// </summary>
public class PokUpgradeCompletion(
    IAppDbContext db,
    IPokSubscriptionClient pok,
    PokCancellation cancellation,
    ISubscriptionAccessService subscriptionAccess,
    IJobScheduler jobs,
    TimeProvider clock,
    ILogger<PokUpgradeCompletion> logger)
{
    /// <summary>The ledger key prefix of an upgrade's Expansion row (one per upgrade).</summary>
    public const string LedgerKeyPrefix = "pok-upgrade:";

    public async Task<PokUpgradeOutcome> CompleteAsync(PokSubscriptionInfo newSubscription, string source, CancellationToken ct)
    {
        PokUpgrade? found = await db.PokUpgrades.AsNoTracking()
            .FirstOrDefaultAsync(u => u.PokSubscriptionId == newSubscription.Id, ct);
        if (found is null)
            return PokUpgradeOutcome.NotAnUpgrade;

        string prefix = PokIds.Prefix(newSubscription.Id);
        if (newSubscription.Status != PokSubscriptionSync.Active)
        {
            if (newSubscription.Status is PokSubscriptionSync.Pending or PokSubscriptionSync.Trialing)
                return PokUpgradeOutcome.NotPaidYet;
            return await AbandonAsync(found.Id, prefix, ct);
        }

        DateTime now = clock.GetUtcNow().UtcDateTime;
        PokUpgrade upgrade;
        Subscription subscription;
        await using (IBookingClaim claim = await db.ClaimSubscriptionAsync(found.StudioId, ct))
        {
            upgrade = await db.PokUpgrades.FirstAsync(u => u.Id == found.Id, ct);
            if (upgrade.Status == PokUpgradeStatus.Completed)
            {
                // The first pass may have stopped before the old subscription was cancelled: make sure the retry runs.
                if (upgrade.ReplacedCancelledAt is null)
                    jobs.EnqueuePokCancelReplacedSubscription(upgrade.Id);
                return PokUpgradeOutcome.AlreadyCompleted;
            }

            subscription = await db.Subscriptions.Include(s => s.Studio)
                .FirstAsync(s => s.Id == upgrade.SubscriptionId, ct);
            PokSubscriptionPlan plan = await db.PokSubscriptionPlans.AsNoTracking()
                .FirstAsync(p => p.Id == upgrade.PokSubscriptionPlanId, ct);

            MrrAmount mrrBefore = MrrRules.Billed(subscription);
            subscription.PokSubscriptionId = upgrade.PokSubscriptionId;
            subscription.PokMerchantId = upgrade.PokMerchantId;
            subscription.PokSubscriptionPlanId = plan.Id;
            subscription.PlanId = plan.PlanId;
            subscription.BillingInterval = plan.BillingInterval;
            subscription.BilledUnitAmount = plan.Amount;
            subscription.BilledQuantity = 1;
            subscription.BilledCurrency = plan.Currency.ToLowerInvariant();
            subscription.Status = SubscriptionStatus.Active;
            subscription.CurrentPeriodEnd = newSubscription.CurrentPeriodEnd
                ?? (plan.BillingInterval == BillingInterval.Yearly ? now.AddYears(1) : now.AddMonths(1));
            subscription.CancelAtPeriodEnd = false;
            subscription.TrialExpiresAt = null;
            subscription.PastDueSince = null;
            subscription.PokNextRetryAt = null;
            subscription.PendingPlanId = null;
            subscription.PendingBillingInterval = null;

            // An upgrade is Expansion, written even when the amount is unchanged. From a euro plan to a lek plan (or
            // back) the recorder makes it a CurrencyChange: the two amounts can't be compared.
            RevenueEventRecorder.Record(db, subscription, mrrBefore, MrrRules.Billed(subscription),
                RevenueEventType.Expansion, source, LedgerKeyPrefix + upgrade.Id, now, recordWhenUnchanged: true);

            upgrade.Status = PokUpgradeStatus.Completed;
            upgrade.CompletedAt = now;
            await db.SaveChangesAsync(ct);
            await claim.CommitAsync(ct);
        }

        await subscriptionAccess.InvalidateCacheAsync(upgrade.StudioId, ct);
        logger.LogInformation("POK upgrade {UpgradeId} completed for studio {StudioId}: now on POK subscription {PokSubscriptionPrefix} via {Source}",
            upgrade.Id, upgrade.StudioId, prefix, source);

        try
        {
            SubscriptionInvoicePayment? charge = await db.SubscriptionInvoicePayments
                .FirstOrDefaultAsync(p => p.Id == upgrade.RefundChargeId, ct);
            if (charge is null)
            {
                logger.LogError("POK upgrade {UpgradeId} for studio {StudioId}: the charge to refund is missing; refund NOT recorded, settle it by hand",
                    upgrade.Id, upgrade.StudioId);
            }
            else
            {
                await cancellation.RecordOwedRefundAsync(new OwedRefund(
                    upgrade.SubscriptionId, upgrade.StudioId, charge, upgrade.RefundAmount, upgrade.MonthsUsed,
                    upgrade.MonthlyReferencePrice, upgrade.RefundRule, upgrade.RequestedByUserId, null, ForUpgrade: true), now, ct);
            }
        }
        finally
        {
            // Whatever happened to the refund record, the owner must not keep paying for the old plan.
            if (!await CancelReplacedAsync(upgrade.Id, ct))
                jobs.EnqueuePokCancelReplacedSubscription(upgrade.Id);
        }

        return PokUpgradeOutcome.Completed;
    }

    /// <summary>
    /// Cancels the subscription an upgrade replaced, immediately (no refund from POK; the refund owed was recorded). True
    /// when it is cancelled (now or before, or POK already ended it); false when POK didn't answer or refused, so the
    /// caller retries. Idempotent.
    /// </summary>
    public async Task<bool> CancelReplacedAsync(Guid upgradeId, CancellationToken ct)
    {
        PokUpgrade? upgrade = await db.PokUpgrades.FirstOrDefaultAsync(u => u.Id == upgradeId, ct);
        if (upgrade is null || upgrade.Status != PokUpgradeStatus.Completed || upgrade.ReplacedCancelledAt is not null)
            return true;

        string prefix = PokIds.Prefix(upgrade.ReplacedPokSubscriptionId);
        try
        {
            await pok.CancelSubscriptionAsync(upgrade.ReplacedPokMerchantId, upgrade.ReplacedPokSubscriptionId, atPeriodEnd: false, ct);
        }
        catch (PokSubscriptionRequestRejectedException rejected)
        {
            // Refused: maybe it has ended already (the owner cancelled it in POK's portal). Ended counts as done.
            PokSubscriptionInfo? current;
            try
            {
                current = await pok.GetSubscriptionAsync(upgrade.ReplacedPokMerchantId, upgrade.ReplacedPokSubscriptionId, ct);
            }
            catch (ServiceUnavailableException)
            {
                return false;
            }

            if (current?.Status is not (PokSubscriptionSync.Canceled or PokSubscriptionSync.Expired or PokSubscriptionSync.Unpaid))
            {
                logger.LogWarning("POK upgrade {UpgradeId} for studio {StudioId}: POK refused to cancel the replaced subscription {PokSubscriptionPrefix} (HTTP {HttpStatus}, POK status {ServerStatusCode}); retrying",
                    upgrade.Id, upgrade.StudioId, prefix, rejected.HttpStatus, rejected.ServerStatusCode);
                return false;
            }
        }
        catch (ServiceUnavailableException) // after the refusal above, which derives from it
        {
            logger.LogWarning("POK upgrade {UpgradeId} for studio {StudioId}: POK didn't answer the cancel of the replaced subscription {PokSubscriptionPrefix}; retrying",
                upgrade.Id, upgrade.StudioId, prefix);
            return false;
        }

        upgrade.ReplacedCancelledAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("POK upgrade {UpgradeId} for studio {StudioId}: replaced subscription {PokSubscriptionPrefix} cancelled on POK",
            upgrade.Id, upgrade.StudioId, prefix);
        return true;
    }

    private async Task<PokUpgradeOutcome> AbandonAsync(Guid upgradeId, string prefix, CancellationToken ct)
    {
        PokUpgrade upgrade = await db.PokUpgrades.FirstAsync(u => u.Id == upgradeId, ct);
        if (upgrade.Status == PokUpgradeStatus.Completed)
            return PokUpgradeOutcome.AlreadyCompleted;
        if (upgrade.Status == PokUpgradeStatus.Open)
        {
            upgrade.Status = PokUpgradeStatus.Abandoned;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("POK upgrade {UpgradeId} for studio {StudioId}: checkout {PokSubscriptionPrefix} ended unpaid; nothing changed",
                upgrade.Id, upgrade.StudioId, prefix);
        }

        return PokUpgradeOutcome.Abandoned;
    }
}
