using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

public enum PokChargeOutcome
{
    Recorded,
    AlreadyRecorded,
    NotSucceeded,
    NoChargeData,
}

/// <summary>
/// Records one succeeded POK charge as a <see cref="SubscriptionInvoicePayment"/> (W1 S3, ruling R11), from the
/// <c>subscription.charged</c> event's own <c>data.charge</c>, whatever state the subscription is in now (a late charge
/// after a cancellation is still money taken). Keyed by POK's charge id: a known id is skipped, and the unique index
/// turns a concurrent duplicate into <see cref="PokChargeOutcome.AlreadyRecorded"/>. The caller saves nothing extra:
/// this method saves its own row.
/// </summary>
public static class PokChargeRecorder
{
    public const string SucceededStatus = "succeeded";
    public const string ProductionEnvironment = "production";

    public static async Task<PokChargeOutcome> RecordAsync(
        IAppDbContext db, Guid subscriptionId, Guid studioId, PokSubscriptionEvent stored, PokEventBody body,
        string pokEnvironment, ILogger logger, CancellationToken ct)
    {
        PokEventCharge? charge = body.Charge;
        if (charge?.Amount is not { } amount)
        {
            logger.LogWarning("POK charge event {PokEventPrefix} for studio {StudioId} carries no charge amount; no payment recorded",
                PokIds.Prefix(stored.EventId), studioId);
            return PokChargeOutcome.NoChargeData;
        }

        if (!string.Equals(charge.Status, SucceededStatus, StringComparison.OrdinalIgnoreCase))
            return PokChargeOutcome.NotSucceeded;

        string key = ChargeKey(charge, stored);
        if (await db.SubscriptionInvoicePayments.AnyAsync(p => p.PokChargeId == key, ct))
            return PokChargeOutcome.AlreadyRecorded;

        // Only staging's simulated charges come without an id; a real production charge always has one.
        if (string.IsNullOrWhiteSpace(charge.Id) && string.Equals(pokEnvironment, ProductionEnvironment, StringComparison.OrdinalIgnoreCase))
            logger.LogWarning("POK charge event {PokEventPrefix} for studio {StudioId} has no charge id on production POK; recorded under the event id",
                PokIds.Prefix(stored.EventId), studioId);

        PokSubscriptionPlan? plan = await db.PokSubscriptionPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.PokPlanId == stored.PokPlanId, ct);
        string currency = (charge.CurrencyCode ?? plan?.Currency ?? string.Empty).ToLowerInvariant();

        SubscriptionInvoicePayment payment = new()
        {
            SubscriptionId = subscriptionId,
            StudioId = studioId,
            PokChargeId = key,
            AmountPaid = amount,
            DiscountAmount = 0m,
            Currency = currency,
            PaidAt = stored.EventCreatedAt,
            PeriodStart = body.CurrentPeriodStart,
            MonthlyReferencePrice = await MonthlyReferencePriceAsync(db, plan, ct),
            // RUN17: what the fiscal invoice names (plan and period).
            PlanId = plan?.PlanId,
            BillingInterval = plan?.BillingInterval,
        };
        db.SubscriptionInvoicePayments.Add(payment);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Lost a race with another run recording the same charge (unique PokChargeId)? Then it's recorded.
            db.SubscriptionInvoicePayments.Remove(payment);
            if (await db.SubscriptionInvoicePayments.AsNoTracking().AnyAsync(p => p.PokChargeId == key, ct))
                return PokChargeOutcome.AlreadyRecorded;
            throw;
        }

        logger.LogInformation("POK charge {PokChargePrefix} recorded for studio {StudioId}, subscription {SubscriptionId}",
            PokIds.Prefix(key), studioId, subscriptionId);
        return PokChargeOutcome.Recorded;
    }

    /// <summary>POK's charge id; staging's simulated charges have none, so the event id stands in (never in production).</summary>
    public static string ChargeKey(PokEventCharge charge, PokSubscriptionEvent stored) =>
        string.IsNullOrWhiteSpace(charge.Id) ? "evt:" + stored.EventId : charge.Id;

    /// <summary>Yearly charges only: the matching monthly, non-founding POK price (same plan, currency and merchant, and the
    /// same kind: an offer yearly charge is measured against the offer's monthly price, R2, Phi 6 Dec, Terms §8 "monthly
    /// price at purchase"), for the yearly refund calculator. Null for monthly charges or when that row doesn't exist.</summary>
    private static async Task<decimal?> MonthlyReferencePriceAsync(IAppDbContext db, PokSubscriptionPlan? plan, CancellationToken ct)
    {
        if (plan is not { BillingInterval: BillingInterval.Yearly })
            return null;

        return await db.PokSubscriptionPlans.AsNoTracking()
            .Where(p => p.PlanId == plan.PlanId && p.Currency == plan.Currency && p.PokMerchantId == plan.PokMerchantId
                && p.BillingInterval == BillingInterval.Monthly && !p.IsFounding && p.IsLaunchOffer == plan.IsLaunchOffer)
            .OrderByDescending(p => p.IsActive).ThenByDescending(p => p.CreatedAt)
            .Select(p => (decimal?)p.Amount)
            .FirstOrDefaultAsync(ct);
    }
}
