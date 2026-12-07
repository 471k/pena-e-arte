using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Billing;

/// <summary>
/// D6 — a referral reward is always worth one month of the tier's monthly price,
/// regardless of which interval the referred/referrer studio is actually billed on.
/// See architecture.md Decisions Log — "Referral coupon fix".
/// </summary>
public static class ReferralRewardAmount
{
    // A PlanPrice carries no currency of its own: Plan.Prices is the euro catalogue.
    private const string CatalogueCurrency = "EUR";

    public static decimal OneMonthOf(Plan plan)
    {
        PlanPrice? monthly = plan.Prices.FirstOrDefault(p => p.Interval == BillingInterval.Monthly);
        if (monthly is not null) return monthly.Price;

        PlanPrice? yearly = plan.Prices.FirstOrDefault(p => p.Interval == BillingInterval.Yearly);
        // The app's money rule: half rounds away from zero, never to the even digit (CurrencyCatalog.Round).
        return yearly is not null ? CurrencyCatalog.Round(yearly.Price / 12m, CatalogueCurrency) : 0m;
    }
}
