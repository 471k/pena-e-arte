using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>One POK plan TattooOS sells: which core tier, interval, currency, price, whether it is a founding plan, and
/// whether it is a launch-offer plan (W1 S5a).</summary>
public sealed record PokPlanDefinition(
    Guid PlanId,
    string Tier,
    BillingInterval Interval,
    string Currency,
    decimal Amount,
    bool IsFounding,
    bool IsLaunchOffer,
    int? TotalCycles,
    string Name)
{
    /// <summary>POK's frequency word for <see cref="Interval"/> (docs: daily, weekly, monthly, quarterly, annually).</summary>
    public string Frequency => Interval == BillingInterval.Yearly ? "annually" : "monthly";
}

/// <summary>
/// The 24 POK plans: 12 standard (W1 S2, Desktop's prompt §2 and Phi's 2 and 3 Dec decisions; W2 dropped the founding
/// plans): 3 paid tiers × {ALL monthly, ALL yearly, EUR monthly, EUR yearly}, yearly = 10 × monthly (D6); then the same
/// 12 shapes as launch-offer plans (W1 S5a, O1/O2 + R1, Phi 4 and 6 Dec): 80% off, each amount a literal in its own
/// table (no runtime multiplication), a unit test pins every one to 20% of its standard twin. POK has no coupons, so an
/// offer is a separate frozen plan; checkout picks it only while <c>LaunchOffer:EndsAtUtc</c> is in the future.
/// Founding replaced by the launch offer, Phi 4 Dec (Q7); no new founding plans. Founding rows created before W2 stay
/// (never archived: archiving a POK plan nobody subscribed to deletes it) and are listed as retired.
/// Names are final English names (ruling C); they stay editable on POK until a plan's first subscription.
/// Core tiers are matched by fixed plan id, never by name. W2 (2026-12-05) renamed them in DataSeeder too: Starter → Solo,
/// Growth → Studio, Premium → Studio Plus (Legal &amp; Finance's map). The ids equal DataSeeder's (a unit test pins them).
/// </summary>
public static class PokPlanCatalog
{
    public static readonly Guid SoloPlanId = new("aaaa0001-0000-0000-0000-000000000000");       // DataSeeder.SoloPlanId
    public static readonly Guid StudioPlanId = new("aaaa0002-0000-0000-0000-000000000000");     // DataSeeder.StudioPlanId
    public static readonly Guid StudioPlusPlanId = new("aaaa0004-0000-0000-0000-000000000000"); // DataSeeder.StudioPlusPlanId

    /// <summary>History only: the charge count of the founding plans created before W2. Founding replaced by the launch
    /// offer, Phi 4 Dec (Q7); no new founding plans. <see cref="PokPlanDefinition.IsFounding"/> and
    /// <see cref="PokPlanDefinition.TotalCycles"/> stay because those rows exist.</summary>
    public const int FoundingCycles = 12;

    public static readonly IReadOnlyList<PokPlanDefinition> All = Build();

    /// <summary>The definition matching a stored plan row's shape, or null when the row is not one of ours.</summary>
    public static PokPlanDefinition? Find(
        Guid planId, BillingInterval interval, string currency, bool isFounding, bool isLaunchOffer) =>
        All.FirstOrDefault(d => d.PlanId == planId && d.Interval == interval && d.IsFounding == isFounding
            && d.IsLaunchOffer == isLaunchOffer
            && string.Equals(d.Currency, currency, StringComparison.OrdinalIgnoreCase));

    /// <summary>The tier name for a core tier id ("Solo", "Studio", "Studio Plus"), or null for any other plan.</summary>
    public static string? TierName(Guid planId) =>
        planId == SoloPlanId ? "Solo"
        : planId == StudioPlanId ? "Studio"
        : planId == StudioPlusPlanId ? "Studio Plus"
        : null;

    /// <summary>A display name for a stored row that matches no definition (a founding plan created before W2).</summary>
    public static string RetiredName(
        Guid planId, BillingInterval interval, bool isFounding, int? totalCycles, bool isLaunchOffer = false)
    {
        string tier = TierName(planId) ?? "plan";
        string cadence = interval == BillingInterval.Yearly ? "yearly" : "monthly";
        return isFounding
            ? $"TattooOS {tier} founding ({cadence}, {totalCycles ?? FoundingCycles} charges)"
            : isLaunchOffer
                ? $"TattooOS {tier} ({cadence}, launch offer)"
                : $"TattooOS {tier} ({cadence})";
    }

    private static List<PokPlanDefinition> Build()
    {
        (Guid Id, string Tier, decimal AllMonthly, decimal EurMonthly)[] tiers =
        [
            (SoloPlanId, "Solo", 2000m, 22m),
            (StudioPlanId, "Studio", 4500m, 49m),
            (StudioPlusPlanId, "Studio Plus", 9000m, 99m),
        ];

        // W1 S5a launch offer (O2 + R1): 80% off, yearly = 10 × the offer's monthly. Literals, so no rounding can creep in
        // (POK plans are frozen once created); PokPlanCatalogTests pins each to 20% of its standard twin.
        (Guid Id, string Tier, decimal AllMonthly, decimal AllYearly, decimal EurMonthly, decimal EurYearly)[] offers =
        [
            (SoloPlanId, "Solo", 400m, 4000m, 4.40m, 44m),
            (StudioPlanId, "Studio", 900m, 9000m, 9.80m, 98m),
            (StudioPlusPlanId, "Studio Plus", 1800m, 18000m, 19.80m, 198m),
        ];

        List<PokPlanDefinition> plans = [];
        foreach ((Guid id, string tier, decimal allMonthly, decimal eurMonthly) in tiers)
        {
            plans.Add(new(id, tier, BillingInterval.Monthly, "ALL", allMonthly, false, false, null, $"TattooOS {tier} (monthly)"));
            plans.Add(new(id, tier, BillingInterval.Yearly, "ALL", allMonthly * 10, false, false, null, $"TattooOS {tier} (yearly)"));
            plans.Add(new(id, tier, BillingInterval.Monthly, "EUR", eurMonthly, false, false, null, $"TattooOS {tier} (monthly)"));
            plans.Add(new(id, tier, BillingInterval.Yearly, "EUR", eurMonthly * 10, false, false, null, $"TattooOS {tier} (yearly)"));
        }

        foreach ((Guid id, string tier, decimal allMonthly, decimal allYearly, decimal eurMonthly, decimal eurYearly) in offers)
        {
            plans.Add(new(id, tier, BillingInterval.Monthly, "ALL", allMonthly, false, true, null, $"TattooOS {tier} (monthly, launch offer)"));
            plans.Add(new(id, tier, BillingInterval.Yearly, "ALL", allYearly, false, true, null, $"TattooOS {tier} (yearly, launch offer)"));
            plans.Add(new(id, tier, BillingInterval.Monthly, "EUR", eurMonthly, false, true, null, $"TattooOS {tier} (monthly, launch offer)"));
            plans.Add(new(id, tier, BillingInterval.Yearly, "EUR", eurYearly, false, true, null, $"TattooOS {tier} (yearly, launch offer)"));
        }

        return plans;
    }
}
