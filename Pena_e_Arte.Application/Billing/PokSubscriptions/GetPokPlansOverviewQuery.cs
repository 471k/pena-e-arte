using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// GET /api/v1/platform/pok/plans (AdminOnly, W1 S2): the admin "POK plans" panel. Lists the 15 catalogue plans with
/// "Provisioned" or "Missing" for the active merchant (shown by prefix only), plus the billing switch. No POK call:
/// it reads our own rows, so it is cheap and works while POK is down.
/// </summary>
public record GetPokPlansOverviewQuery : IRequest<PokPlansOverviewResponse>;

public class GetPokPlansOverviewValidator : AbstractValidator<GetPokPlansOverviewQuery>
{
    // No input.
}

public class GetPokPlansOverviewHandler(IAppDbContext db, IBillingProviderSettings settings)
    : IRequestHandler<GetPokPlansOverviewQuery, PokPlansOverviewResponse>
{
    public async Task<PokPlansOverviewResponse> Handle(GetPokPlansOverviewQuery query, CancellationToken ct)
    {
        string? merchant = settings.ActiveMerchantId;
        List<PokSubscriptionPlan> rows = merchant is null
            ? []
            : await db.PokSubscriptionPlans.AsNoTracking()
                .Where(p => p.PokMerchantId == merchant && p.IsActive)
                .ToListAsync(ct);

        List<PokPlanStatusResponse> plans = PokPlanCatalog.All.Select(d =>
        {
            PokSubscriptionPlan? row = rows.FirstOrDefault(r => ProvisionPokPlansHandler.Matches(r, d));
            return new PokPlanStatusResponse(
                d.Name, d.Tier, d.PlanId, d.Interval.ToString(), d.Currency, d.Amount, d.IsFounding, d.TotalCycles,
                row is null ? "Missing" : "Provisioned", PokIds.PrefixOrNull(row?.PokPlanId));
        }).ToList();

        return new PokPlansOverviewResponse(
            settings.Provider.ToString(), PokIds.PrefixOrNull(merchant), merchant is not null, plans);
    }
}
