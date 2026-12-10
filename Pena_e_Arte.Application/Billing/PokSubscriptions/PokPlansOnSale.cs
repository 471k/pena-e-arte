using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// The POK plans the owner's plan list and the public pricing page show, in one currency (W9: one read for both).
/// <para><c>Billing:Provider = Pok</c>: the active rows on the active merchant, standard and launch-offer, never
/// founding: the rows checkout sells. No merchant: none.</para>
/// <para><c>Billing:Provider = None</c>: nothing can be bought, so there is no merchant to read. The standard list
/// prices come from <see cref="PokPlanCatalog"/> instead, so the pages of an environment without POK (staging, a
/// local run) still show the plans and what they cost. Never a launch-offer row: an offer is shown only where
/// checkout charges it. These rows are built in memory and never saved.</para>
/// PokSubscriptionPlan is platform catalogue: no tenant query filter.
/// </summary>
public static class PokPlansOnSale
{
    public static async Task<List<PokSubscriptionPlan>> LoadAsync(
        IAppDbContext db, IBillingProviderSettings billing, string currency, CancellationToken ct)
    {
        if (billing.Provider == BillingProvider.None)
            return ListPrices(currency);
        if (billing.ActiveMerchantId is not { } merchant)
            return [];

        return await db.PokSubscriptionPlans.AsNoTracking()
            .Where(p => p.PokMerchantId == merchant && p.Currency == currency && !p.IsFounding && p.IsActive)
            .ToListAsync(ct);
    }

    /// <summary>The catalogue's standard plans in one currency, as unsaved rows (None mode only).</summary>
    public static List<PokSubscriptionPlan> ListPrices(string currency) =>
        PokPlanCatalog.All
            .Where(d => !d.IsFounding && !d.IsLaunchOffer
                && string.Equals(d.Currency, currency, StringComparison.OrdinalIgnoreCase))
            .Select(d => new PokSubscriptionPlan
            {
                PlanId = d.PlanId,
                BillingInterval = d.Interval,
                Currency = d.Currency,
                Amount = d.Amount,
                IsActive = true,
            })
            .ToList();
}
