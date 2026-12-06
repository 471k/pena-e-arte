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

public class GetSubscriptionHandler(IAppDbContext db, ICurrentTenant tenant, IBillingProviderSettings billing, TimeProvider clock)
    : IRequestHandler<GetSubscriptionQuery, SubscriptionResponse>
{
    public async Task<SubscriptionResponse> Handle(GetSubscriptionQuery query, CancellationToken ct)
    {
        Domain.Entities.Subscription subscription = await db.Subscriptions
            .Include(s => s.Studio)
            .FirstOrDefaultAsync(s => s.StudioId == tenant.StudioId, ct)
            ?? throw new NotFoundException(nameof(Domain.Entities.Subscription), tenant.StudioId);

        SubscriptionResponse response = CreateSubscriptionHandler.Map(subscription);
        if (billing.Provider != BillingProvider.Pok)
            return response;

        Domain.Entities.PokSubscriptionPlan? plan = subscription.PokSubscriptionPlanId is { } planRowId
            ? await db.PokSubscriptionPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planRowId, ct)
            : null;
        bool pokBilled = PokSubscriptionStates.BilledBy(subscription, plan) == nameof(BillingProvider.Pok);
        return response with
        {
            BillingProvider = nameof(BillingProvider.Pok),
            PokCurrency = PokCurrencies.ForStudio(subscription.Studio?.Currency),
            PokSubscriptionState = PokSubscriptionStates.Describe(subscription, plan, clock.GetUtcNow().UtcDateTime),
            PokBilled = pokBilled,
            // W1 S5a: the amount actually billed (an offer subscriber's 400, not the 2,000 list price).
            PokBilledAmount = pokBilled ? subscription.BilledUnitAmount : null,
            PokBilledCurrency = pokBilled ? subscription.BilledCurrency?.ToUpperInvariant() : null,
            // W1 S4 (S4-8): "POK tries your card again on {date}".
            PokNextRetryAt = pokBilled && subscription.Status == SubscriptionStatus.PastDue ? subscription.PokNextRetryAt : null
        };
    }
}
