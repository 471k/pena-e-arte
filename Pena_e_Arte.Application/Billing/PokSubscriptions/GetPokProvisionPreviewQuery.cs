using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// GET /api/v1/platform/pok/plans/provision-preview (AdminOnly, HLP in RUN6): what "Provision missing plans" would do
/// right now, so the confirmation counts only the plans it would really create. A missing plan that POK already has
/// (DUP1's reuse rule, <see cref="ProvisionPokPlansHandler.FindReusable"/>) is listed separately as "link": it is
/// recorded, not created, and gets a new webhook secret. Read only: no POK write, no secret, no row. When nothing is
/// missing it doesn't call POK at all. If POK's plan list can't be read, the call fails (503) like the run itself
/// would, rather than guessing a count.
/// </summary>
public record GetPokProvisionPreviewQuery : IRequest<PokProvisionPreviewResponse>
{
    public const string CreateAction = "create";
    public const string LinkAction = "link";
}

public class GetPokProvisionPreviewValidator : AbstractValidator<GetPokProvisionPreviewQuery>
{
    // No input: the merchant comes from configuration, the plans from PokPlanCatalog.
}

public class GetPokProvisionPreviewHandler(IAppDbContext db, IPokSubscriptionClient pok, IBillingProviderSettings settings)
    : IRequestHandler<GetPokProvisionPreviewQuery, PokProvisionPreviewResponse>
{
    public async Task<PokProvisionPreviewResponse> Handle(GetPokProvisionPreviewQuery query, CancellationToken ct)
    {
        string merchant = settings.ActiveMerchantId
            ?? throw new BusinessRuleViolationException(
                "POK subscriptions aren't set up in this environment: no active POK merchant is configured.");

        List<PokSubscriptionPlan> existing = await db.PokSubscriptionPlans.AsNoTracking()
            .Where(p => p.PokMerchantId == merchant && p.IsActive)
            .ToListAsync(ct);
        List<PokPlanDefinition> missing = PokPlanCatalog.All
            .Where(d => !existing.Any(r => ProvisionPokPlansHandler.Matches(r, d)))
            .ToList();
        if (missing.Count == 0)
            return new PokProvisionPreviewResponse(0, 0, []);

        // The same list, and the same "already recorded" set, the run reads before its first create.
        IReadOnlyList<PokPlanInfo> onPok = await pok.ListActivePlansAsync(merchant, ct);
        List<string> listedIds = onPok.Select(p => p.Id).ToList();
        HashSet<string> recorded = new(
            await db.PokSubscriptionPlans.AsNoTracking()
                .Where(p => listedIds.Contains(p.PokPlanId))
                .Select(p => p.PokPlanId)
                .ToListAsync(ct),
            StringComparer.Ordinal);

        List<PokProvisionPreviewItemResponse> items = [];
        foreach (PokPlanDefinition definition in missing)
        {
            (PokPlanInfo? reusable, int _) = ProvisionPokPlansHandler.FindReusable(onPok, definition, settings.WebhookUrl, recorded);
            if (reusable is not null)
                recorded.Add(reusable.Id); // as in the run: one POK plan is linked to one catalogue plan at most
            items.Add(new PokProvisionPreviewItemResponse(
                definition.Name, definition.Currency, definition.Interval.ToString(), definition.IsLaunchOffer,
                reusable is null ? GetPokProvisionPreviewQuery.CreateAction : GetPokProvisionPreviewQuery.LinkAction,
                reusable is null ? null : PokIds.Prefix(reusable.Id)));
        }

        int toLink = items.Count(i => i.Action == GetPokProvisionPreviewQuery.LinkAction);
        return new PokProvisionPreviewResponse(items.Count - toLink, toLink, items);
    }
}
