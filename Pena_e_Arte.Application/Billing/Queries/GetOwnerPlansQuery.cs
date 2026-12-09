using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.Queries;

/// <summary>
/// GET /api/v1/billing/plans (OwnerOnly): the plans on sale, in the owner's shape (<see cref="OwnerPlanResponse"/>:
/// no platform-wide subscriber count, no Stripe price ids; W7, 2 Dec 2026). Retired plans are never listed. The
/// admin's full view, with counts, ids and retired plans, is <see cref="GetPlatformPlansQuery"/>.
/// W1 S5a: in Pok mode, <see cref="OwnerPlanResponse.PokPrices"/> are the standard POK prices and
/// <see cref="OwnerPlanResponse.PokOffer"/> the launch offer, set only while it is open on a tier with an active offer plan
/// in the studio's currency (the same row checkout then sells).
/// </summary>
public record GetOwnerPlansQuery : IRequest<List<OwnerPlanResponse>>;

public class GetOwnerPlansValidator : AbstractValidator<GetOwnerPlansQuery>
{
    // No input: every owner sees the same catalogue of plans on sale.
}

public class GetOwnerPlansHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IBillingProviderSettings billing,
    ILaunchOffer launchOffer,
    TimeProvider clock,
    ILogger<GetOwnerPlansHandler> logger)
    : IRequestHandler<GetOwnerPlansQuery, List<OwnerPlanResponse>>
{
    public async Task<List<OwnerPlanResponse>> Handle(GetOwnerPlansQuery query, CancellationToken ct)
    {
        // Plan and PlanPrice are platform-wide catalogue entities with no tenant query filter (not TenantEntity),
        // so no IgnoreQueryFilters() is needed. Same order as the admin's list: cheapest price first.
        List<Plan> plans = await db.Plans
            .AsNoTracking()
            .Include(p => p.Prices)
            .Where(p => p.Prices.Any(pp => pp.IsActive))
            .OrderBy(p => p.Prices.Min(pp => pp.Price))
            .ToListAsync(ct);

        List<OwnerPlanResponse> responses = plans.Select(ToResponse).ToList();
        if (billing.Provider != BillingProvider.Pok)
            return responses;

        // W1 S2: POK prices for the studio's own currency (ruling B), active merchant only, never founding (ruling D).
        // PokSubscriptionPlan and Studio carry no tenant query filter; the studio is the caller's own.
        string? studioCurrency = await db.Studios.AsNoTracking()
            .Where(s => s.Id == tenant.StudioId)
            .Select(s => s.Currency)
            .FirstOrDefaultAsync(ct);
        string? currency = PokCurrencies.ForStudio(studioCurrency);
        List<PokSubscriptionPlan> rows = currency is null || billing.ActiveMerchantId is not { } merchant
            ? []
            : await db.PokSubscriptionPlans.AsNoTracking()
                .Where(p => p.PokMerchantId == merchant && p.Currency == currency && !p.IsFounding && p.IsActive)
                .ToListAsync(ct);
        List<PokSubscriptionPlan> pokPlans = rows.Where(p => !p.IsLaunchOffer).ToList();
        DateTime? offerEndsAtUtc = launchOffer.IsOpen(clock.GetUtcNow().UtcDateTime) ? launchOffer.EndsAtUtc : null;
        List<PokSubscriptionPlan> offerPlans = offerEndsAtUtc is null ? [] : rows.Where(p => p.IsLaunchOffer).ToList();

        return responses.Select(r =>
        {
            List<OwnerPokPriceResponse> offerPrices = PokPricesFor(offerPlans, r.Id);
            return r with
            {
                PokPrices = PokPricesFor(pokPlans, r.Id),
                PokOffer = offerEndsAtUtc is { } endsAtUtc && offerPrices.Count > 0
                    ? new OwnerPokOfferResponse(launchOffer.PercentOff, endsAtUtc, offerPrices)
                    : null
            };
        }).ToList();
    }

    /// <summary>One price per interval (the oldest row if a duplicate ever exists, as checkout picks it).</summary>
    private static List<OwnerPokPriceResponse> PokPricesFor(List<PokSubscriptionPlan> rows, Guid planId) =>
        rows
            .Where(p => p.PlanId == planId)
            .OrderBy(p => p.CreatedAt)
            .GroupBy(p => p.BillingInterval)
            .OrderBy(g => g.Key)
            .Select(g => new OwnerPokPriceResponse(g.Key.ToString(), g.First().Amount, g.First().Currency))
            .ToList();

    /// <summary>
    /// The subscribe page offers a price only when this is true: it is on sale, and either free or linked to a
    /// Stripe price (checkout refuses an unlinked paid price: "This plan is not available for online checkout").
    /// </summary>
    public static bool IsPurchasable(PlanPrice price) =>
        price.IsActive && (price.Price == 0 || price.StripePriceId is not null);

    private OwnerPlanResponse ToResponse(Plan plan)
    {
        PlanPrice? monthly = plan.Prices.FirstOrDefault(pp => pp.Interval == BillingInterval.Monthly && pp.IsActive);
        PlanPrice? yearly = plan.Prices.FirstOrDefault(pp => pp.Interval == BillingInterval.Yearly && pp.IsActive);
        (decimal? savingAmount, decimal? monthsFree) = PlanYearlySaving.For(plan.Id, monthly?.Price, yearly?.Price, logger);

        return new OwnerPlanResponse(
            plan.Id,
            plan.Name,
            plan.YearlyDiscountPercent,
            plan.AllowBrandingRemoval,
            plan.MaxArtists,
            plan.MaxAppointmentsPerMonth,
            plan.MaxNotificationsPerMonth,
            plan.MaxStorageGb,
            plan.MaxLocations,
            plan.AllowApiAccess,
            plan.PrioritySupport,
            plan.AllowMarketingCampaigns,
            plan.Prices
                .Select(pp => new OwnerPlanPriceResponse(pp.Id, pp.Interval.ToString(), pp.Price, pp.IsActive, IsPurchasable(pp)))
                .ToList(),
            savingAmount,
            monthsFree,
            MrrRules.PlatformCurrency.ToUpperInvariant(),
            MaxSmsPerMonth: plan.MaxSmsPerMonth,
            MaxCampaignEmailsPerMonth: plan.MaxCampaignEmailsPerMonth);
    }
}
