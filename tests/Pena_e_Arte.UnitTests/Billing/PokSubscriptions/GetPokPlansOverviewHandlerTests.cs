using FluentAssertions;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.UnitTests.Helpers;
using Xunit;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W2 phase 3: the admin "POK plans" panel lists the 12 catalogue plans, then any live row no longer in the catalogue
// (the founding plans created before W2) as "Retired", which never counts as missing.
public class GetPokPlansOverviewHandlerTests
{
    private const string Merchant = "ceea1214-test-merchant";

    private readonly FakeDbContext _db = FakeDbContext.Create();

    private GetPokPlansOverviewHandler Sut(string? merchant = Merchant) => new(_db, PokTestSettings.Pok(merchant));

    [Fact]
    public async Task An_empty_merchant_shows_the_24_catalogue_plans_missing()
    {
        PokPlansOverviewResponse result = await Sut().Handle(new GetPokPlansOverviewQuery(), default);

        result.IsConfigured.Should().BeTrue();
        result.Plans.Should().HaveCount(24).And.OnlyContain(p => p.State == "Missing" && !p.IsFounding);
        // W1 S5a: the 12 standard plans first, then the 12 launch-offer plans, flagged for the admin panel's badge.
        result.Plans.Take(12).Should().OnlyContain(p => !p.IsLaunchOffer);
        result.Plans.Skip(12).Should().OnlyContain(p => p.IsLaunchOffer && p.Name.EndsWith(", launch offer)"));
    }

    [Fact]
    public async Task The_old_15_plus_the_offer_plans_show_24_provisioned_then_3_founding_rows_retired_none_missing()
    {
        foreach (PokPlanDefinition d in PokPlanCatalog.All)
        {
            PokSubscriptionPlan row = Row(d.PlanId, d.Interval, d.Currency, d.Amount, isFounding: false);
            row.IsLaunchOffer = d.IsLaunchOffer;
            _db.PokSubscriptionPlans.Add(row);
        }
        _db.PokSubscriptionPlans.Add(Row(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "ALL", 1500m, isFounding: true));
        _db.PokSubscriptionPlans.Add(Row(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly, "ALL", 3400m, isFounding: true));
        _db.PokSubscriptionPlans.Add(Row(PokPlanCatalog.StudioPlusPlanId, BillingInterval.Monthly, "ALL", 6800m, isFounding: true));
        await _db.SaveChangesAsync();

        PokPlansOverviewResponse result = await Sut().Handle(new GetPokPlansOverviewQuery(), default);

        result.Plans.Should().HaveCount(27);
        result.Plans.Take(24).Should().OnlyContain(p => p.State == "Provisioned");
        result.Plans.Should().NotContain(p => p.State == "Missing");
        List<PokPlanStatusResponse> retired = result.Plans.Skip(24).ToList();
        retired.Should().OnlyContain(p => p.State == "Retired" && p.IsFounding && p.TotalCycles == 12 && p.PokPlanIdPrefix != null);
        retired.Select(p => p.Name).Should().BeEquivalentTo(
            "TattooOS Solo founding (monthly, 12 charges)",
            "TattooOS Studio founding (monthly, 12 charges)",
            "TattooOS Studio Plus founding (monthly, 12 charges)");
        retired.Select(p => p.Amount).Should().BeEquivalentTo([1500m, 3400m, 6800m]);
    }

    [Fact]
    public async Task Another_merchants_rows_and_archived_rows_are_not_listed()
    {
        PokSubscriptionPlan other = Row(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "ALL", 1500m, isFounding: true);
        other.PokMerchantId = "another-merchant";
        PokSubscriptionPlan archived = Row(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly, "ALL", 3400m, isFounding: true);
        archived.IsActive = false;
        _db.PokSubscriptionPlans.AddRange(other, archived);
        await _db.SaveChangesAsync();

        PokPlansOverviewResponse result = await Sut().Handle(new GetPokPlansOverviewQuery(), default);

        result.Plans.Should().HaveCount(24).And.NotContain(p => p.State == "Retired");
    }

    private static PokSubscriptionPlan Row(Guid planId, BillingInterval interval, string currency, decimal amount, bool isFounding) => new()
    {
        PlanId = planId,
        BillingInterval = interval,
        Currency = currency,
        Amount = amount,
        IsFounding = isFounding,
        TotalCycles = isFounding ? PokPlanCatalog.FoundingCycles : null,
        PokMerchantId = Merchant,
        PokPlanId = $"pokplan-{Guid.NewGuid():N}",
        WebhookSecretPath = "platform/pok-merchants/test",
        IsActive = true,
    };
}
