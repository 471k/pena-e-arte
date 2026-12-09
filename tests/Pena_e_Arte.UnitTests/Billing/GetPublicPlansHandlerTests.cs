using FluentAssertions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Public;
using Pena_e_Arte.Application.Public.Queries;
using Pena_e_Arte.Contracts.Responses.Public;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Services;
using Pena_e_Arte.UnitTests.Billing.PokSubscriptions;
using Pena_e_Arte.UnitTests.ConsentForms;
using Pena_e_Arte.UnitTests.Helpers;
using Xunit;

namespace Pena_e_Arte.UnitTests.Billing;

public class GetPublicPlansHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();

    private const string Merchant = "merchant-active-0001";
    private const string OtherMerchant = "merchant-other-0002";
    private readonly CapturingLogger<GetPublicPlansHandler> _logger = new();

    // W9 (9 Dec 2026): Stripe mode is gone. The tests of the general shape (order, months free, limits) run in POK
    // mode on the active merchant: SeedPlanAsync(name, …) gives each paid PlanPrice a lek POK plan of the same amount.
    private GetPublicPlansHandler CreateSut(ILaunchOffer? offer = null, IPricingPageSettings? pricingPage = null) =>
        PokSut(Merchant, offer, pricingPage);

    // Billing:Provider = None: nothing can be bought; the page shows the catalogue's list prices.
    private GetPublicPlansHandler NoneSut(ILaunchOffer? offer = null, IPricingPageSettings? pricingPage = null) =>
        new(_db, PokTestSettings.Pok(null, BillingProvider.None), offer ?? LaunchOfferTestData.Off,
            pricingPage ?? PricingPage(), new FixedTimeProvider(PokCheckoutTestData.Now), _logger);

    // D29 step 1: the real settings class over in-memory options. No Pricing section = every switch off.
    private static IPricingPageSettings PricingPage(bool showCancelExportLine = false) =>
        new PricingPageSettings(Options.Create(new PricingPageOptions { ShowCancelExportLine = showCancelExportLine }));

    private GetPublicPlansHandler PokSut(string? merchant = Merchant, ILaunchOffer? offer = null, IPricingPageSettings? pricingPage = null) =>
        new(_db, PokTestSettings.Pok(merchant), offer ?? LaunchOfferTestData.Off,
            pricingPage ?? PricingPage(), new FixedTimeProvider(PokCheckoutTestData.Now), _logger);

    [Fact]
    public async Task Handle_NoPlans_ReturnsEmptyList()
    {
        List<PublicPlanResponse> result = await CreateSut().Handle(new GetPublicPlansQuery(), default);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_PlanWithOnlyInactivePrices_IsExcluded()
    {
        await SeedPlanAsync("Retired", new PlanPrice { Interval = BillingInterval.Monthly, Price = 99m, IsActive = false });

        List<PublicPlanResponse> result = await CreateSut().Handle(new GetPublicPlansQuery(), default);

        result.Should().BeEmpty();
    }

    [Fact]
    public async Task Handle_InactivePriceOnLivePlan_IsHiddenButActivePriceIsKept()
    {
        await SeedPlanAsync(
            "Studio",
            new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m },
            new PlanPrice { Interval = BillingInterval.Yearly, Price = 490m, IsActive = false });

        List<PublicPlanResponse> result = await CreateSut().Handle(new GetPublicPlansQuery(), default);

        PublicPlanResponse plan = result.Single();
        plan.Prices.Should().ContainSingle();
        plan.Prices.Single().Interval.Should().Be("Monthly");
        plan.Prices.Single().Price.Should().Be(49m);
    }

    [Fact]
    public async Task Handle_MultiplePlans_AreOrderedCheapestFirst()
    {
        await SeedPlanAsync("Studio Plus", new PlanPrice { Interval = BillingInterval.Monthly, Price = 99m });
        await SeedPlanAsync("Free", new PlanPrice { Interval = BillingInterval.Monthly, Price = 0m });
        await SeedPlanAsync("Solo", new PlanPrice { Interval = BillingInterval.Monthly, Price = 22m });

        List<PublicPlanResponse> result = await CreateSut().Handle(new GetPublicPlansQuery(), default);

        result.Select(p => p.Name).Should().Equal("Free", "Solo", "Studio Plus");
    }

    [Fact]
    public async Task Handle_PlansWithSamePrice_AreOrderedByName()
    {
        await SeedPlanAsync("Beta", new PlanPrice { Interval = BillingInterval.Monthly, Price = 10m });
        await SeedPlanAsync("Alpha", new PlanPrice { Interval = BillingInterval.Monthly, Price = 10m });

        List<PublicPlanResponse> result = await CreateSut().Handle(new GetPublicPlansQuery(), default);

        result.Select(p => p.Name).Should().Equal("Alpha", "Beta");
    }

    [Fact]
    public async Task Handle_Plan_ReportsLek()
    {
        await SeedPlanAsync("Solo", new PlanPrice { Interval = BillingInterval.Monthly, Price = 22m });

        List<PublicPlanResponse> result = await CreateSut().Handle(new GetPublicPlansQuery(), default);

        result.Single().Currency.Should().Be("ALL");
    }

    [Fact]
    public async Task Handle_99Monthly990Yearly_MonthsFreeIsTwo()
    {
        await SeedPlanAsync(
            "Studio Plus",
            new PlanPrice { Interval = BillingInterval.Monthly, Price = 99m },
            new PlanPrice { Interval = BillingInterval.Yearly, Price = 990m });

        List<PublicPlanResponse> result = await CreateSut().Handle(new GetPublicPlansQuery(), default);

        result.Single().YearlyMonthsFree.Should().Be(2m);
    }

    [Fact]
    public async Task Handle_MonthlyOnlyPlan_MonthsFreeIsNull()
    {
        await SeedPlanAsync("Free", new PlanPrice { Interval = BillingInterval.Monthly, Price = 0m });

        List<PublicPlanResponse> result = await CreateSut().Handle(new GetPublicPlansQuery(), default);

        result.Single().YearlyMonthsFree.Should().BeNull();
    }

    [Fact]
    public async Task Handle_YearlyThatDoesNotSave_MonthsFreeIsNull()
    {
        await SeedPlanAsync(
            "Odd",
            new PlanPrice { Interval = BillingInterval.Monthly, Price = 79m },
            new PlanPrice { Interval = BillingInterval.Yearly, Price = 1000m });

        List<PublicPlanResponse> result = await CreateSut().Handle(new GetPublicPlansQuery(), default);

        result.Single().YearlyMonthsFree.Should().BeNull();
    }

    [Fact]
    public async Task Handle_Plan_MapsFeatureFlagsAndLimits_NullMeansUnlimited()
    {
        await SeedPlanAsync(
            "Studio",
            plan =>
            {
                plan.AllowBrandingRemoval = true;
                plan.AllowMarketingCampaigns = true;
                plan.AllowApiAccess = false;
                plan.MaxArtists = 5;
                plan.MaxAppointmentsPerMonth = null;
                plan.MaxNotificationsPerMonth = 600;
                plan.MaxSmsPerMonth = 120;
                plan.MaxCampaignEmailsPerMonth = 1000;
                plan.MaxStorageGb = 50;
                plan.MaxLocations = null;
            },
            new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });

        List<PublicPlanResponse> result = await CreateSut().Handle(new GetPublicPlansQuery(), default);

        PublicPlanResponse response = result.Single();
        response.AllowBrandingRemoval.Should().BeTrue();
        response.AllowMarketingCampaigns.Should().BeTrue();
        response.AllowApiAccess.Should().BeFalse();
        response.MaxArtists.Should().Be(5);
        response.MaxAppointmentsPerMonth.Should().BeNull();
        response.MaxNotificationsPerMonth.Should().Be(600);
        response.MaxSmsPerMonth.Should().Be(120);
        response.MaxCampaignEmailsPerMonth.Should().Be(1000);
        response.MaxStorageGb.Should().Be(50);
        response.MaxLocations.Should().BeNull();
    }

    [Fact]
    public void ResponseShapes_DoNotExposeInternalFields()
    {
        string[] forbidden = ["Id", "StripePriceId", "SubscriberCount", "PrioritySupport", "IsActive", "YearlyDiscountPercent"];

        IEnumerable<string> exposed = typeof(PublicPlanResponse).GetProperties()
            .Concat(typeof(PublicPlanPriceResponse).GetProperties())
            .Select(p => p.Name);

        exposed.Should().NotContain(forbidden);
    }

    // ── W2 phase 2: POK mode, the active POK business's lek plans ──

    [Fact]
    public async Task Pok_ShowsOnlyTheActiveMerchantsNonFoundingLekAmounts()
    {
        await SeedW2CatalogueAsync();
        SeedPokCatalogue(Merchant, includeEur: true, includeFounding: true);
        SeedPokCatalogue(OtherMerchant, includeEur: false, includeFounding: false, allMultiplier: 3m);

        List<PublicPlanResponse> result = await PokSut().Handle(new GetPublicPlansQuery(), default);

        result.Select(p => p.Name).Should().Equal("Free", "Solo", "Studio", "Studio Plus");
        result.Should().OnlyContain(p => p.Currency == "ALL");
        PublicPlanResponse solo = result.Single(p => p.Name == "Solo");
        solo.Prices.Select(pp => (pp.Interval, pp.Price)).Should().Equal(("Monthly", 2000m), ("Yearly", 20000m));
        solo.YearlyMonthsFree.Should().Be(2m);
        result.Single(p => p.Name == "Studio").Prices.Select(pp => pp.Price).Should().Equal(4500m, 45000m);
        result.Single(p => p.Name == "Studio Plus").Prices.Select(pp => pp.Price).Should().Equal(9000m, 90000m);
        result.Single(p => p.Name == "Free").Prices.Select(pp => (pp.Interval, pp.Price)).Should().Equal(("Monthly", 0m));
        // Limits still come from Plan.
        result.Single(p => p.Name == "Studio").MaxArtists.Should().Be(5);
    }

    [Fact]
    public async Task Pok_TierWithInactiveLekPlans_IsLeftOut_AndLogged()
    {
        await SeedW2CatalogueAsync();
        SeedPokCatalogue(Merchant, includeEur: true, includeFounding: true);
        await _db.SaveChangesAsync();
        foreach (PokSubscriptionPlan row in _db.PokSubscriptionPlans.Where(p => p.PlanId == PokPlanCatalog.StudioPlusPlanId && p.Currency == "ALL"))
            row.IsActive = false;
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<PublicPlanResponse> result = await PokSut().Handle(new GetPublicPlansQuery(), default);

        result.Select(p => p.Name).Should().Equal("Free", "Solo", "Studio");
        _logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("left out"));
    }

    [Fact]
    public async Task Pok_NoActiveMerchant_ShowsFreeOnly_AndLogsAWarning()
    {
        await SeedW2CatalogueAsync();
        SeedPokCatalogue(Merchant, includeEur: true, includeFounding: true);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<PublicPlanResponse> result = await PokSut(merchant: null).Handle(new GetPublicPlansQuery(), default);

        result.Should().ContainSingle();
        result.Single().Name.Should().Be("Free");
        result.Single().Currency.Should().Be("ALL");
        _logger.Entries.Should().Contain(e => e.Level == LogLevel.Warning);
    }

    // ── W1 S5a: the launch offer ──

    private void SeedOfferRows(string merchant, string currency = "ALL", Guid? onlyPlan = null)
    {
        foreach (PokPlanDefinition d in PokPlanCatalog.All.Where(d => d.IsLaunchOffer && d.Currency == currency
                     && (onlyPlan is null || d.PlanId == onlyPlan)))
        {
            PokSubscriptionPlan row = PokRow(merchant, d.PlanId, d.Interval, d.Currency, d.Amount);
            row.IsLaunchOffer = true;
            _db.PokSubscriptionPlans.Add(row);
        }
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Pok_OfferOpen_EachTierWithOfferRowsCarriesTheOffer_PricesStayStandard()
    {
        await SeedW2CatalogueAsync();
        SeedPokCatalogue(Merchant, includeEur: true, includeFounding: false);
        SeedOfferRows(Merchant);
        SeedOfferRows(Merchant, "EUR");
        DateTime end = PokCheckoutTestData.UtcNow.AddDays(9);

        List<PublicPlanResponse> result = await PokSut(offer: LaunchOfferTestData.EndingAt(end)).Handle(new GetPublicPlansQuery(), default);

        PublicPlanResponse solo = result.Single(p => p.Name == "Solo");
        solo.Prices.Select(pp => pp.Price).Should().Equal(2000m, 20000m);
        solo.Offer.Should().NotBeNull();
        solo.Offer!.PercentOff.Should().Be(80);
        solo.Offer.EndsAtUtc.Should().Be(end);
        solo.Offer.Prices.Select(pp => (pp.Interval, pp.Price)).Should().Equal(("Monthly", 400m), ("Yearly", 4000m));
        result.Single(p => p.Name == "Studio Plus").Offer!.Prices.Select(pp => pp.Price).Should().Equal(1800m, 18000m);
        result.Single(p => p.Name == "Free").Offer.Should().BeNull();
    }

    [Fact]
    public async Task Pok_OfferOff_OrEnded_OrTierWithoutOfferRows_HasNoOffer()
    {
        await SeedW2CatalogueAsync();
        SeedPokCatalogue(Merchant, includeEur: false, includeFounding: false);
        SeedOfferRows(Merchant, onlyPlan: PokPlanCatalog.SoloPlanId);

        List<PublicPlanResponse> off = await PokSut().Handle(new GetPublicPlansQuery(), default);
        List<PublicPlanResponse> ended = await PokSut(offer: LaunchOfferTestData.EndingAt(PokCheckoutTestData.UtcNow))
            .Handle(new GetPublicPlansQuery(), default);
        List<PublicPlanResponse> open = await PokSut(offer: LaunchOfferTestData.EndingAt(PokCheckoutTestData.UtcNow.AddDays(1)))
            .Handle(new GetPublicPlansQuery(), default);

        off.Should().OnlyContain(p => p.Offer == null);
        ended.Should().OnlyContain(p => p.Offer == null, because: "the offer closes at its end instant");
        open.Single(p => p.Name == "Solo").Offer.Should().NotBeNull();
        open.Where(p => p.Name != "Solo").Should().OnlyContain(p => p.Offer == null);
        // Offer rows never leak into the standard prices, offer or not.
        off.Concat(open).SelectMany(p => p.Prices).Should().NotContain(pp => pp.Price == 400m || pp.Price == 4000m);
    }

    [Fact]
    public async Task Pok_OfferRowsAlone_NeverListATier()
    {
        await SeedW2CatalogueAsync();
        SeedOfferRows(Merchant);

        List<PublicPlanResponse> result = await PokSut(offer: LaunchOfferTestData.EndingAt(PokCheckoutTestData.UtcNow.AddDays(1)))
            .Handle(new GetPublicPlansQuery(), default);

        result.Select(p => p.Name).Should().Equal("Free");
    }

    [Fact]
    public async Task Pok_PricesNeverMixPlanPriceAndPokAmounts()
    {
        // Solo has only a monthly lek plan on POK: its EUR yearly PlanPrice must not fill the gap.
        await SeedW2CatalogueAsync();
        _db.PokSubscriptionPlans.Add(PokRow(Merchant, PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "ALL", 2000m));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<PublicPlanResponse> result = await PokSut().Handle(new GetPublicPlansQuery(), default);

        PublicPlanResponse solo = result.Single(p => p.Name == "Solo");
        solo.Prices.Select(pp => (pp.Interval, pp.Price)).Should().Equal(("Monthly", 2000m));
        solo.YearlyMonthsFree.Should().BeNull();
        result.SelectMany(p => p.Prices).Select(pp => pp.Price).Should().NotContain([22m, 220m, 49m, 490m, 99m, 990m]);
    }

    // ── W9: Billing:Provider = None ──

    [Fact]
    public async Task NoneMode_ShowsTheCataloguesListPrices_NotAMerchantsRows_AndNeverAnOffer()
    {
        await SeedW2CatalogueAsync();
        // Rows that must not be read: another environment's merchant, at three times the price, and offer rows.
        SeedPokCatalogue(Merchant, includeEur: true, includeFounding: true, allMultiplier: 3m);
        SeedOfferRows(Merchant);

        List<PublicPlanResponse> result = await NoneSut(LaunchOfferTestData.EndingAt(PokCheckoutTestData.UtcNow.AddDays(1)))
            .Handle(new GetPublicPlansQuery(), default);

        result.Select(p => p.Name).Should().Equal("Free", "Solo", "Studio", "Studio Plus");
        result.Should().OnlyContain(p => p.Currency == "ALL");
        result.Should().OnlyContain(p => p.Offer == null);
        result.Single(p => p.Name == "Solo").Prices.Select(pp => (pp.Interval, pp.Price))
            .Should().Equal(("Monthly", 2000m), ("Yearly", 20000m));
        result.Single(p => p.Name == "Studio").Prices.Select(pp => pp.Price).Should().Equal(4500m, 45000m);
        result.Single(p => p.Name == "Studio Plus").Prices.Select(pp => pp.Price).Should().Equal(9000m, 90000m);
        _logger.Entries.Should().NotContain(e => e.Level == LogLevel.Warning);
    }

    // W2 phase 5: trialDays = TrialPolicy.Days (14) on every paid plan, null on Free, in both modes.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TrialDays_Is14OnPaidPlans_NullOnFree(bool pokMode)
    {
        await SeedW2CatalogueAsync();
        SeedPokCatalogue(Merchant, includeEur: true, includeFounding: false);

        List<PublicPlanResponse> result = await (pokMode ? PokSut() : NoneSut()).Handle(new GetPublicPlansQuery(), default);

        result.Should().HaveCount(4);
        result.Single(p => p.Name == "Free").TrialDays.Should().BeNull();
        result.Where(p => p.Name != "Free").Should().OnlyContain(p => p.TrialDays == 14);
    }

    // LP2 (5 Dec): trialEndsOnFree said whether a lapsed trial moves to Free (R14). W9: it always does, so the field is
    // true on every plan in both modes; it stays only for browser tabs on a bundle from before W9.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task TrialEndsOnFree_IsTrueOnEveryPlan_InBothModes(bool pokMode)
    {
        await SeedW2CatalogueAsync();
        SeedPokCatalogue(Merchant, includeEur: true, includeFounding: false);

        List<PublicPlanResponse> result = await (pokMode ? PokSut() : NoneSut()).Handle(new GetPublicPlansQuery(), default);

        result.Should().HaveCount(4);
        result.Should().OnlyContain(p => p.TrialEndsOnFree);
    }

    // POK mode with no active merchant: only Free is shown (paid tiers have no lek plan), and it still says the
    // trial ends on Free, because the outcome is set by the provider, not by the catalogue.
    [Fact]
    public async Task TrialEndsOnFree_IsTrueInPokMode_EvenWithNoMerchantConfigured()
    {
        await SeedW2CatalogueAsync();

        List<PublicPlanResponse> result = await PokSut(merchant: null).Handle(new GetPublicPlansQuery(), default);

        result.Select(p => p.Name).Should().Equal("Free");
        result.Single().TrialEndsOnFree.Should().BeTrue();
    }

    // D29 step 1: showCancelExportLine is the Pricing:ShowCancelExportLine setting, the same on every plan (Free
    // included) in both billing modes. Off unless set, so the pricing page never shows the line by default.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShowCancelExportLine_IsFalseOnEveryPlan_WhenTheSettingIsNotSet(bool pokMode)
    {
        await SeedW2CatalogueAsync();
        SeedPokCatalogue(Merchant, includeEur: true, includeFounding: false);

        List<PublicPlanResponse> result = await (pokMode ? PokSut() : NoneSut()).Handle(new GetPublicPlansQuery(), default);

        result.Should().HaveCount(4);
        result.Should().OnlyContain(p => p.ShowCancelExportLine == false);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ShowCancelExportLine_IsTrueOnEveryPlan_WhenTheSettingIsOn(bool pokMode)
    {
        await SeedW2CatalogueAsync();
        SeedPokCatalogue(Merchant, includeEur: true, includeFounding: false);
        IPricingPageSettings on = PricingPage(showCancelExportLine: true);

        List<PublicPlanResponse> result = await (pokMode ? PokSut(pricingPage: on) : NoneSut(pricingPage: on))
            .Handle(new GetPublicPlansQuery(), default);

        result.Select(p => p.Name).Should().Equal("Free", "Solo", "Studio", "Studio Plus");
        result.Should().OnlyContain(p => p.ShowCancelExportLine);
    }

    // The switch changes nothing else: same plans, same order, same prices and offers with it on or off.
    [Fact]
    public async Task ShowCancelExportLine_On_ChangesNothingElseInTheResponse()
    {
        await SeedW2CatalogueAsync();
        SeedPokCatalogue(Merchant, includeEur: true, includeFounding: false);
        SeedOfferRows(Merchant);
        ILaunchOffer offer = LaunchOfferTestData.EndingAt(PokCheckoutTestData.UtcNow.AddDays(9));

        List<PublicPlanResponse> off = await PokSut(offer: offer).Handle(new GetPublicPlansQuery(), default);
        List<PublicPlanResponse> on = await PokSut(offer: offer, pricingPage: PricingPage(showCancelExportLine: true))
            .Handle(new GetPublicPlansQuery(), default);

        on.Select(p => p with { ShowCancelExportLine = false }).Should().BeEquivalentTo(off, o => o.WithStrictOrdering());
    }

    // The W2 Plan rows, under the catalogue's fixed ids, with their EUR PlanPrice rows.
    private async Task SeedW2CatalogueAsync()
    {
        await SeedPlanAsync(new Guid("aaaa0006-0000-0000-0000-000000000000"), "Free", null,
            new PlanPrice { Interval = BillingInterval.Monthly, Price = 0m });
        await SeedPlanAsync(PokPlanCatalog.SoloPlanId, "Solo", null,
            new PlanPrice { Interval = BillingInterval.Monthly, Price = 22m },
            new PlanPrice { Interval = BillingInterval.Yearly, Price = 220m });
        await SeedPlanAsync(PokPlanCatalog.StudioPlanId, "Studio", p => p.MaxArtists = 5,
            new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m },
            new PlanPrice { Interval = BillingInterval.Yearly, Price = 490m });
        await SeedPlanAsync(PokPlanCatalog.StudioPlusPlanId, "Studio Plus", null,
            new PlanPrice { Interval = BillingInterval.Monthly, Price = 99m },
            new PlanPrice { Interval = BillingInterval.Yearly, Price = 990m });
    }

    // The pre-W2 15-plan shape on one merchant: 6 ALL, optionally 6 EUR and 3 ALL founding rows. Saved by the caller
    // (or by the next SaveChangesAsync), amounts scaled by allMultiplier so another merchant's rows are recognisable.
    private void SeedPokCatalogue(string merchant, bool includeEur, bool includeFounding, decimal allMultiplier = 1m)
    {
        foreach (PokPlanDefinition d in PokPlanCatalog.All.Where(d => !d.IsFounding && !d.IsLaunchOffer && (d.Currency == "ALL" || includeEur)))
            _db.PokSubscriptionPlans.Add(PokRow(merchant, d.PlanId, d.Interval, d.Currency,
                d.Currency == "ALL" ? d.Amount * allMultiplier : d.Amount));
        if (includeFounding)
        {
            foreach ((Guid id, decimal amount) in new[] { (PokPlanCatalog.SoloPlanId, 1500m), (PokPlanCatalog.StudioPlanId, 3400m), (PokPlanCatalog.StudioPlusPlanId, 6800m) })
            {
                PokSubscriptionPlan founding = PokRow(merchant, id, BillingInterval.Monthly, "ALL", amount);
                founding.IsFounding = true;
                founding.TotalCycles = 12;
                _db.PokSubscriptionPlans.Add(founding);
            }
        }
        _db.SaveChanges();
        _db.ChangeTracker.Clear();
    }

    private static PokSubscriptionPlan PokRow(string merchant, Guid planId, BillingInterval interval, string currency, decimal amount) =>
        new()
        {
            PlanId = planId,
            BillingInterval = interval,
            Currency = currency,
            Amount = amount,
            PokMerchantId = merchant,
            PokPlanId = Guid.NewGuid().ToString(),
            WebhookSecretPath = "platform/pok-merchants/test",
            IsActive = true,
        };

    private Task<Plan> SeedPlanAsync(string name, params PlanPrice[] prices) =>
        SeedPlanAsync(name, configure: null, prices);

    /// <summary>A plan under a new id, with a lek POK plan on <see cref="Merchant"/> for each paid price: same interval,
    /// same amount, active exactly when the price is. That is what the public page shows in POK mode.</summary>
    private async Task<Plan> SeedPlanAsync(string name, Action<Plan>? configure, params PlanPrice[] prices)
    {
        Plan plan = await SeedPlanAsync(Guid.NewGuid(), name, configure, prices);
        foreach (PlanPrice price in prices.Where(pp => pp.Price > 0m))
        {
            PokSubscriptionPlan row = PokRow(Merchant, plan.Id, price.Interval, "ALL", price.Price);
            row.IsActive = price.IsActive;
            _db.PokSubscriptionPlans.Add(row);
        }
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return plan;
    }

    private async Task<Plan> SeedPlanAsync(Guid id, string name, Action<Plan>? configure, params PlanPrice[] prices)
    {
        Plan plan = new() { Id = id, Name = name };
        configure?.Invoke(plan);
        foreach (PlanPrice price in prices)
            plan.Prices.Add(price);
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return plan;
    }
}
