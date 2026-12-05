using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Public.Queries;

/// <summary>
/// GET /api/v1/public/plans (anonymous): the tiers on sale, for the marketing pricing page. With billing on Stripe the
/// prices are the EUR <see cref="PlanPrice"/> rows. With billing on POK (W2, 2026-12-05) they are the active POK
/// business's lek plans, the amounts checkout really charges: a paid tier with no active ALL POK plan is left out, and
/// Free is always shown at 0. The limits and feature flags always come from <see cref="Plan"/>.
/// <see cref="PublicPlanResponse.TrialEndsOnFree"/> is true on every plan exactly when billing runs on POK: the same
/// switch that sends a lapsed trial to Free (R14); on Stripe it lapses into the grace period instead.
/// </summary>
public record GetPublicPlansQuery : IRequest<List<PublicPlanResponse>>;

public class GetPublicPlansHandler(IAppDbContext db, IBillingProviderSettings billing, ILogger<GetPublicPlansHandler> logger)
    : IRequestHandler<GetPublicPlansQuery, List<PublicPlanResponse>>
{
    /// <summary>The currency of the public catalogue in POK mode (D5): Albanian lek.</summary>
    public const string PokCatalogueCurrency = "ALL";

    public async Task<List<PublicPlanResponse>> Handle(GetPublicPlansQuery query, CancellationToken ct)
    {
        // Plan and PlanPrice are platform-wide catalogue entities with no tenant query filter
        // (they are not TenantEntity), so no IgnoreQueryFilters() is needed here — this is
        // the same read GetPlansHandler does, minus everything not meant for an anonymous
        // visitor. A tier with no active price is retired and never shown.
        List<Plan> plans = await db.Plans
            .AsNoTracking()
            .Include(p => p.Prices)
            .Where(p => p.Prices.Any(pp => pp.IsActive))
            .ToListAsync(ct);

        // R14: a lapsed trial moves to Free only with billing on POK; the page states whichever outcome is live.
        bool trialEndsOnFree = billing.Provider == BillingProvider.Pok;

        List<PublicPlanResponse> responses = billing.Provider == BillingProvider.Pok
            ? await PokResponsesAsync(plans, trialEndsOnFree, ct)
            : plans.Select(p => StripeResponse(p, trialEndsOnFree)).ToList();

        // Ordered in memory (cheapest tier first, name as the tie-break) so the order is
        // deterministic regardless of the database provider's collation.
        return responses
            .OrderBy(p => p.Prices.Min(pp => pp.Price))
            .ThenBy(p => p.Name, StringComparer.Ordinal)
            .ToList();
    }

    private static PublicPlanResponse StripeResponse(Plan plan, bool trialEndsOnFree)
    {
        List<PublicPlanPriceResponse> prices = plan.Prices
            .Where(pp => pp.IsActive)
            .OrderBy(pp => pp.Interval)
            .Select(pp => new PublicPlanPriceResponse(pp.Interval.ToString(), pp.Price))
            .ToList();
        return ToResponse(plan, MrrRules.PlatformCurrency.ToUpperInvariant(), prices, trialEndsOnFree);
    }

    private async Task<List<PublicPlanResponse>> PokResponsesAsync(List<Plan> plans, bool trialEndsOnFree, CancellationToken ct)
    {
        // PokSubscriptionPlan is platform catalogue too (no tenant filter), the same read GetOwnerPlansQuery does,
        // narrowed to lek (D5) and never a founding plan (D4).
        List<PokSubscriptionPlan> pokPlans = billing.ActiveMerchantId is not { } merchant
            ? []
            : await db.PokSubscriptionPlans.AsNoTracking()
                .Where(p => p.PokMerchantId == merchant && p.IsActive && !p.IsFounding && p.Currency == PokCatalogueCurrency)
                .ToListAsync(ct);

        List<PublicPlanResponse> responses = [];
        List<Guid> leftOut = [];
        foreach (Plan plan in plans)
        {
            if (IsFree(plan))
            {
                responses.Add(ToResponse(plan, PokCatalogueCurrency,
                    [new PublicPlanPriceResponse(BillingInterval.Monthly.ToString(), 0m)], trialEndsOnFree));
                continue;
            }

            // One price per interval; if a duplicate row ever exists, the oldest wins (the one provisioned first).
            List<PublicPlanPriceResponse> prices = pokPlans
                .Where(p => p.PlanId == plan.Id)
                .OrderBy(p => p.CreatedAt)
                .GroupBy(p => p.BillingInterval)
                .OrderBy(g => g.Key)
                .Select(g => new PublicPlanPriceResponse(g.Key.ToString(), g.First().Amount))
                .ToList();

            if (prices.Count == 0)
                leftOut.Add(plan.Id); // the page never shows a price checkout can't charge
            else
                responses.Add(ToResponse(plan, PokCatalogueCurrency, prices, trialEndsOnFree));
        }

        if (leftOut.Count > 0)
        {
            logger.LogWarning(
                "Public plans on POK: {Count} paid tier(s) left out, no active lek POK plan on the active merchant "
                + "(merchant configured: {MerchantConfigured}); plan ids {PlanIds}",
                leftOut.Count, billing.ActiveMerchantId is not null, leftOut);
        }

        return responses;
    }

    /// <summary>Free = every active price is 0 (the prompt's rule; not keyed on the display name).</summary>
    private static bool IsFree(Plan plan) => plan.Prices.Where(pp => pp.IsActive).All(pp => pp.Price == 0m);

    private static PublicPlanResponse ToResponse(
        Plan plan, string currency, List<PublicPlanPriceResponse> prices, bool trialEndsOnFree)
    {
        decimal? monthly = prices.FirstOrDefault(pp => pp.Interval == nameof(BillingInterval.Monthly))?.Price;
        decimal? yearly = prices.FirstOrDefault(pp => pp.Interval == nameof(BillingInterval.Yearly))?.Price;
        decimal? monthsFree = monthly is { } m && yearly is { } y
            ? YearlySavingCalculator.MonthsFree(m, y)
            : null;

        return new PublicPlanResponse(
            plan.Name,
            currency,
            prices,
            monthsFree,
            plan.AllowBrandingRemoval,
            plan.AllowMarketingCampaigns,
            plan.AllowApiAccess,
            plan.MaxArtists,
            plan.MaxAppointmentsPerMonth,
            plan.MaxNotificationsPerMonth,
            plan.MaxStorageGb,
            plan.MaxLocations,
            IsFree(plan) ? null : TrialPolicy.Days,
            trialEndsOnFree,
            plan.MaxSmsPerMonth);
    }
}
