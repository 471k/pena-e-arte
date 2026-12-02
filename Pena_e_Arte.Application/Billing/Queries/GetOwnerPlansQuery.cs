using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Billing.Queries;

/// <summary>
/// GET /api/v1/billing/plans (OwnerOnly): the plans on sale, in the owner's shape (<see cref="OwnerPlanResponse"/>:
/// no platform-wide subscriber count, no Stripe price ids; W7, 2 Dec 2026). Retired plans are never listed. The
/// admin's full view, with counts, ids and retired plans, is <see cref="GetPlatformPlansQuery"/>.
/// </summary>
public record GetOwnerPlansQuery : IRequest<List<OwnerPlanResponse>>;

public class GetOwnerPlansValidator : AbstractValidator<GetOwnerPlansQuery>
{
    // No input: every owner sees the same catalogue of plans on sale.
}

public class GetOwnerPlansHandler(IAppDbContext db, ILogger<GetOwnerPlansHandler> logger)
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

        return plans.Select(ToResponse).ToList();
    }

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
            MrrRules.PlatformCurrency.ToUpperInvariant());
    }
}
