using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.Queries;

public record GetSubscriptionQuery : IRequest<SubscriptionResponse>;

public class GetSubscriptionHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IBillingProviderSettings billing,
    TimeProvider clock,
    ISavedCardPlanChange? savedCard = null,
    ILaunchOfferStepUpSwitch? stepUp = null)
    : IRequestHandler<GetSubscriptionQuery, SubscriptionResponse>
{
    public async Task<SubscriptionResponse> Handle(GetSubscriptionQuery query, CancellationToken ct)
    {
        Domain.Entities.Subscription subscription = await db.Subscriptions
            .Include(s => s.Studio)
            .FirstOrDefaultAsync(s => s.StudioId == tenant.StudioId, ct)
            ?? throw new NotFoundException(nameof(Domain.Entities.Subscription), tenant.StudioId);

        // W9: one shape in both modes. In None mode a stored POK subscription (a database copied from an environment
        // that had one) is still described; only the actions that call POK are refused.
        SubscriptionResponse response = CreateSubscriptionHandler.Map(subscription);

        Domain.Entities.PokSubscriptionPlan? plan = subscription.PokSubscriptionPlanId is { } planRowId
            ? await db.PokSubscriptionPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planRowId, ct)
            : null;
        bool pokBilled = PokSubscriptionStates.BilledBy(subscription, plan) == nameof(BillingProvider.Pok);

        // W1 S4b: refunds owed by bank transfer (after the studio left its card plan, so read whatever it is on now).
        List<OwedRow> owed = await db.SubscriptionRefunds.AsNoTracking()
            .Where(r => r.StudioId == tenant.StudioId && r.Method == RefundMethod.BankTransfer
                && r.Status == RefundStatus.Pending && r.Amount > 0m)
            .OrderByDescending(r => r.CreatedAt)
            .Select(r => new OwedRow(r.Amount, r.Currency))
            .ToListAsync(ct);
        string? owedCurrency = owed.Count > 0 ? owed[0].Currency : null;

        // S4-auto / S5b: rows exist only while a switch was on; shown only while it still is. Platform scope, read by
        // the caller's own studio id.
        Domain.Entities.PokPeriodEndCharge? open = savedCard?.Enabled == true
            ? await db.PokPeriodEndCharges.AsNoTracking()
                .Where(c => c.StudioId == tenant.StudioId
                    && (c.Status == PokPeriodEndChargeStatus.Scheduled || c.Status == PokPeriodEndChargeStatus.Retrying))
                .OrderByDescending(c => c.CreatedAt)
                .FirstOrDefaultAsync(ct)
            : null;
        // #596 (a)/(b): past the period end the plan is kept for the charge (or its retries); before it, the charge is
        // only scheduled. A studio already paying on POK again shows neither.
        bool held = open is not null && !pokBilled
            && (open.Status == PokPeriodEndChargeStatus.Retrying || open.PlanKeptAt is not null);
        Domain.Entities.PokPeriodEndCharge? charge = open is { Status: PokPeriodEndChargeStatus.Scheduled, PlanKeptAt: null } ? open : null;
        DateTime? keptUntil = !held ? null
            : open!.Status == PokPeriodEndChargeStatus.Retrying
                ? PokPeriodEndCharger.KeptUntil(open.FailedAt ?? open.DueAt)
                : open.DueAt.AddHours(PokPeriodEndCharger.OverdueAfterHours);
        bool cardTriedAgain = held && open!.Status == PokPeriodEndChargeStatus.Retrying
            && open.Outcome is not ("PriceChanged" or "OfferEnded") && open.RetryCount < PokPeriodEndCharger.RetryDays.Count;
        Domain.Entities.LaunchOfferStepUp? stepUpRow = stepUp?.Enabled == true
            ? await db.LaunchOfferStepUps.AsNoTracking()
                .FirstOrDefaultAsync(s => s.StudioId == tenant.StudioId && s.SubscriptionId == subscription.Id
                    && (s.State == LaunchOfferStepUpState.Notified || s.State == LaunchOfferStepUpState.Scheduled), ct)
            : null;

        // CASH-PLANS: the month paid by hand is over and nothing is recorded. An excluded plan says nothing: it stays.
        DateTime now = clock.GetUtcNow().UtcDateTime;
        bool cashUnpaid = UnpaidCashPlan.MayBeUnpaid(subscription, now)
            && await db.Subscriptions.WhereUnpaidCashPlanMovesToFree(db, now).AnyAsync(s => s.Id == subscription.Id, ct);

        return response with
        {
            BillingProvider = billing.Provider.ToString(),
            PokCurrency = PokCurrencies.ForStudio(subscription.Studio?.Currency),
            PokSubscriptionState = PokSubscriptionStates.Describe(subscription, plan, now),
            PokBilled = pokBilled,
            // W1 S5a: the amount actually billed (an offer subscriber's 400, not the 2,000 list price).
            PokBilledAmount = pokBilled ? subscription.BilledUnitAmount : null,
            PokBilledCurrency = pokBilled ? subscription.BilledCurrency?.ToUpperInvariant() : null,
            // W1 S4 (S4-8): "POK tries your card again on {date}".
            PokNextRetryAt = pokBilled && subscription.Status == SubscriptionStatus.PastDue ? subscription.PokNextRetryAt : null,
            RefundOwedAmount = owedCurrency is null ? null : owed.Where(o => o.Currency == owedCurrency).Sum(o => o.Amount),
            RefundOwedCurrency = owedCurrency?.ToUpperInvariant(),
            PokScheduledChargeKind = charge is null ? null
                : charge.Kind == PokPeriodEndChargeKind.StepUp ? "step_up" : "downgrade",
            PokScheduledChargeAmount = charge?.Amount,
            PokScheduledChargeCurrency = charge?.Currency.ToUpperInvariant(),
            PokScheduledChargeAt = charge?.DueAt,
            PokScheduledChargeStoppable = charge is { ChargeAttemptedAt: null },
            LaunchOfferStepUpAmount = stepUpRow?.StandardAmount,
            LaunchOfferStepUpCurrency = stepUpRow?.Currency.ToUpperInvariant(),
            LaunchOfferStepUpFrom = stepUpRow?.NotBefore,
            PokChargeHold = !held ? null : open!.Status == PokPeriodEndChargeStatus.Retrying ? "retrying" : "charging",
            PokPlanKeptUntil = keptUntil,
            PokChargeNextTryAt = cardTriedAgain ? open!.NextRetryAt : null,
            CashUnpaidSince = cashUnpaid ? subscription.CurrentPeriodEnd : null,
            CashMovesToFreeOn = cashUnpaid ? UnpaidCashPlan.MovesToFreeOn(subscription, now) : null,
        };
    }

    private sealed record OwedRow(decimal Amount, string Currency);
}
