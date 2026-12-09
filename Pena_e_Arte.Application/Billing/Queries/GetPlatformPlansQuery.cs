using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Application.Billing.Queries;

/// <summary>
/// GET /api/v1/platform/plans (AdminOnly): every plan, retired ones included (no active price), with the
/// platform-wide subscriber count and each price's Stripe price id, for the admin's plan screens. Owners read
/// <see cref="GetOwnerPlansQuery"/> instead, which has neither (W7, 2 Dec 2026).
/// </summary>
public record GetPlatformPlansQuery : IRequest<List<PlanResponse>>;

public class GetPlatformPlansValidator : AbstractValidator<GetPlatformPlansQuery>
{
    // No input: the admin always sees the whole catalogue, retired plans included.
}

public class GetPlatformPlansHandler(IAppDbContext db, ILogger<GetPlatformPlansHandler> logger)
    : IRequestHandler<GetPlatformPlansQuery, List<PlanResponse>>
{
    public async Task<List<PlanResponse>> Handle(GetPlatformPlansQuery query, CancellationToken ct)
    {
        IQueryable<Plan> plans = db.Plans.Include(p => p.Prices);

        List<PlanResponse> results = await plans
            .OrderBy(p => p.Prices.Min(pp => pp.Price))
            .Select(p => new PlanResponse(
                p.Id,
                p.Name,
                p.YearlyDiscountPercent,
                p.AllowBrandingRemoval,
                db.Subscriptions.Count(s => s.PlanId == p.Id),
                p.MaxArtists,
                p.MaxAppointmentsPerMonth,
                p.MaxNotificationsPerMonth,
                p.MaxStorageGb,
                p.MaxLocations,
                p.AllowApiAccess,
                p.PrioritySupport,
                p.AllowMarketingCampaigns,
                p.Prices.Select(pp => new PlanPriceResponse(
                    pp.Id, pp.Interval.ToString(), pp.Price, pp.StripePriceId, pp.IsActive)).ToList(),
                null,
                null,
                MrrRules.PlatformCurrency.ToUpperInvariant(),
                p.MaxSmsPerMonth,
                p.MaxCampaignEmailsPerMonth))
            .ToListAsync(ct);

        // D7 — the yearly saving is computed here, from the materialised active
        // Monthly/Yearly prices, rather than in the query above: it needs conditional
        // logic (a warning log for a non-positive saving) that doesn't belong in SQL.
        for (int i = 0; i < results.Count; i++)
            results[i] = WithYearlySaving(results[i]);

        return results;
    }

    private PlanResponse WithYearlySaving(PlanResponse plan)
    {
        PlanPriceResponse? monthly = plan.Prices.FirstOrDefault(p => p.Interval == "Monthly" && p.IsActive);
        PlanPriceResponse? yearly = plan.Prices.FirstOrDefault(p => p.Interval == "Yearly" && p.IsActive);
        (decimal? savingAmount, decimal? monthsFree) = PlanYearlySaving.For(plan.Id, monthly?.Price, yearly?.Price, logger);
        return savingAmount is null ? plan : plan with { YearlySavingAmount = savingAmount, YearlyMonthsFree = monthsFree };
    }
}
