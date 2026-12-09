using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.Queries;
using Pena_e_Arte.UnitTests.Billing.PokSubscriptions;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using Xunit;

namespace Pena_e_Arte.UnitTests.Billing;

// W7 (2 Dec 2026): the owner's plan catalogue. No platform-wide subscriber count, no Stripe price ids, no retired
// plans; IsPurchasable answers what the subscribe page used to read the Stripe id for. The JSON-level check (the
// keys are absent on the wire) is PlanCatalogueEndpointTests.
// W9 (9 Dec 2026): only an active free price is purchasable from its own row; a paid tier is bought at its POK price.
public class GetOwnerPlansHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();

    private GetOwnerPlansHandler CreateSut() => new(
        _db, Substitute.For<ICurrentTenant>(), Substitute.For<IBillingProviderSettings>(), LaunchOfferTestData.Off,
        new FixedTimeProvider(PokCheckoutTestData.Now), NullLogger<GetOwnerPlansHandler>.Instance);

    [Fact]
    public void TheOwnerShape_HasNoSubscriberCount_AndItsPricesHaveNoStripeId()
    {
        typeof(OwnerPlanResponse).GetProperties().Select(p => p.Name).Should().NotContain("SubscriberCount");
        typeof(OwnerPlanPriceResponse).GetProperties().Select(p => p.Name).Should().NotContain("StripePriceId");
    }

    [Fact]
    public async Task TheSmsAllowance_IsListed()
    {
        Plan plan = new() { Id = Guid.NewGuid(), Name = "Studio", YearlyDiscountPercent = 0, MaxSmsPerMonth = 120 };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<OwnerPlanResponse> result = await CreateSut().Handle(new GetOwnerPlansQuery(), default);

        result.Single().MaxSmsPerMonth.Should().Be(120);
    }

    [Fact]
    public async Task TheCampaignEmailAllowance_IsListed()
    {
        Plan plan = new() { Id = Guid.NewGuid(), Name = "Studio", YearlyDiscountPercent = 0, MaxCampaignEmailsPerMonth = 1000 };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<OwnerPlanResponse> result = await CreateSut().Handle(new GetOwnerPlansQuery(), default);

        result.Single().MaxCampaignEmailsPerMonth.Should().Be(1000);
    }

    [Fact]
    public async Task ARetiredPlan_IsNotListed()
    {
        Plan retired = new() { Id = Guid.NewGuid(), Name = "Retired", YearlyDiscountPercent = 0 };
        retired.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 99m, IsActive = false });
        Plan onSale = new() { Id = Guid.NewGuid(), Name = "On sale", YearlyDiscountPercent = 0 };
        onSale.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        _db.Plans.AddRange(retired, onSale);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<OwnerPlanResponse> result = await CreateSut().Handle(new GetOwnerPlansQuery(), default);

        result.Select(r => r.Name).Should().Equal("On sale");
    }

    [Theory]
    [InlineData(0, null, true, true)]                    // free: activated from this row
    [InlineData(49, "price_test_stored", true, false)]   // paid: never from this row, whatever Stripe id is stored on it
    [InlineData(49, null, true, false)]                  // paid
    [InlineData(49, "price_test_stored", false, false)]  // paid and switched off
    [InlineData(0, null, false, false)]                  // free but switched off
    public async Task IsPurchasable_IsActiveAndFree_AStoredStripePriceIdChangesNothing(
        int price, string? stripePriceId, bool isActive, bool expected)
    {
        Plan plan = new() { Id = Guid.NewGuid(), Name = "Plan", YearlyDiscountPercent = 0 };
        // An active Monthly price keeps the plan listed, so the Yearly price under test can be inactive.
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 10m, StripePriceId = "price_test_keep" });
        plan.Prices.Add(new PlanPrice
        {
            Interval = BillingInterval.Yearly,
            Price = price,
            StripePriceId = stripePriceId,
            IsActive = isActive,
        });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<OwnerPlanResponse> result = await CreateSut().Handle(new GetOwnerPlansQuery(), default);

        OwnerPlanPriceResponse yearly = result.Single().Prices.Single(p => p.Interval == "Yearly");
        yearly.IsActive.Should().Be(isActive);
        yearly.IsPurchasable.Should().Be(expected);
    }

    [Fact]
    public async Task TheYearlySaving_AndTheOrder_AreTheAdminsOwn()
    {
        Plan premium = new() { Id = Guid.NewGuid(), Name = "Premium", YearlyDiscountPercent = 17 };
        premium.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 79m });
        premium.Prices.Add(new PlanPrice { Interval = BillingInterval.Yearly, Price = 790m });
        Plan starter = new() { Id = Guid.NewGuid(), Name = "Starter", YearlyDiscountPercent = 17 };
        starter.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 29m });
        _db.Plans.AddRange(premium, starter);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<OwnerPlanResponse> owner = await CreateSut().Handle(new GetOwnerPlansQuery(), default);
        List<PlanResponse> admin = await new GetPlatformPlansHandler(_db, NullLogger<GetPlatformPlansHandler>.Instance)
            .Handle(new GetPlatformPlansQuery(), default);

        owner.Select(p => p.Id).Should().Equal(admin.Select(p => p.Id));
        OwnerPlanResponse ownerPremium = owner.Single(p => p.Name == "Premium");
        ownerPremium.YearlySavingAmount.Should().Be(158m);
        ownerPremium.YearlyMonthsFree.Should().Be(2m);
        ownerPremium.YearlySavingAmount.Should().Be(admin.Single(p => p.Name == "Premium").YearlySavingAmount);
        owner.Single(p => p.Name == "Starter").YearlySavingAmount.Should().BeNull();
        owner.Should().OnlyContain(p => p.Currency == admin[0].Currency);
    }
}
