using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Persistence.Seed;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Infrastructure;

public class DataSeederPlanReconciliationTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();

    [Fact]
    public async Task ReconcileCoreTiersAsync_EmptyDatabase_InsertsFourCanonicalPlansNoPro()
    {
        await DataSeeder.ReconcileCoreTiersAsync(_db);

        _db.Plans.Should().HaveCount(4);
        _db.Plans.Select(p => p.Name).Should()
            .BeEquivalentTo(["Free", "Solo", "Studio", "Studio Plus"]);
        _db.Plans.Select(p => p.Name).Should().NotContain("Pro");
        _db.Plans.Any(p => p.Id == DataSeeder.ProPlanId).Should().BeFalse();
    }

    [Fact]
    public async Task ReconcileCoreTiersAsync_EmptyDatabase_InsertsSevenPlanPriceRows()
    {
        // Free 1, Solo 2, Studio 2, Studio Plus 2 = 7.
        await DataSeeder.ReconcileCoreTiersAsync(_db);

        _db.PlanPrices.Should().HaveCount(7);
        _db.PlanPrices.Count(pp => pp.PlanId == DataSeeder.FreePlanId).Should().Be(1);
        _db.PlanPrices.Count(pp => pp.PlanId == DataSeeder.SoloPlanId).Should().Be(2);
        _db.PlanPrices.Count(pp => pp.PlanId == DataSeeder.StudioPlanId).Should().Be(2);
        _db.PlanPrices.Count(pp => pp.PlanId == DataSeeder.StudioPlusPlanId).Should().Be(2);
    }

    [Fact]
    public async Task ReconcileCoreTiersAsync_EmptyDatabase_StudioPlusHasUnlimitedArtistsAndApiAccess()
    {
        await DataSeeder.ReconcileCoreTiersAsync(_db);

        Plan studioPlus = _db.Plans.Single(p => p.Id == DataSeeder.StudioPlusPlanId);
        studioPlus.Name.Should().Be("Studio Plus");
        studioPlus.MaxArtists.Should().BeNull();
        studioPlus.MaxAppointmentsPerMonth.Should().BeNull();
        studioPlus.MaxNotificationsPerMonth.Should().BeNull(); // retired in W3
        studioPlus.MaxSmsPerMonth.Should().Be(250);
        studioPlus.MaxStorageGb.Should().Be(100);
        studioPlus.MaxLocations.Should().BeNull();
        studioPlus.AllowApiAccess.Should().BeTrue();
        studioPlus.AllowMarketingCampaigns.Should().BeTrue();
        studioPlus.AllowBrandingRemoval.Should().BeTrue();
        studioPlus.PrioritySupport.Should().BeFalse();
    }

    // W2 (D3/D34): every limit and flag of the four tiers, and their EUR list prices in PlanPrice.
    [Theory]
    // tier, name, branding, api, campaigns, artists, appointments, SMS a month (W3, D7), storage GB,
    // campaign emails a month (CMP1, provisional)
    [InlineData("free", "Free", false, false, false, 1, 20, 0, 1, 0)]
    [InlineData("solo", "Solo", true, false, false, 1, null, 50, 10, 0)]
    [InlineData("studio", "Studio", true, false, true, 5, null, 120, 50, 1000)]
    [InlineData("studioPlus", "Studio Plus", true, true, true, null, null, 250, 100, 3000)]
    public async Task ReconcileCoreTiersAsync_EmptyDatabase_SetsW2LimitsAndFlags(
        string tier, string name, bool branding, bool api, bool campaigns,
        int? artists, int? appointments, int sms, int storage, int campaignEmails)
    {
        await DataSeeder.ReconcileCoreTiersAsync(_db);

        Plan plan = _db.Plans.Single(p => p.Id == TierId(tier));
        plan.Name.Should().Be(name);
        plan.AllowBrandingRemoval.Should().Be(branding);
        plan.AllowApiAccess.Should().Be(api);
        plan.AllowMarketingCampaigns.Should().Be(campaigns);
        plan.PrioritySupport.Should().BeFalse();
        plan.MaxArtists.Should().Be(artists);
        plan.MaxAppointmentsPerMonth.Should().Be(appointments);
        plan.MaxSmsPerMonth.Should().Be(sms);
        plan.MaxCampaignEmailsPerMonth.Should().Be(campaignEmails);
        plan.MaxNotificationsPerMonth.Should().BeNull(); // W3: retired, not enforced
        plan.MaxStorageGb.Should().Be(storage);
        plan.MaxLocations.Should().BeNull();
        plan.YearlyDiscountPercent.Should().Be(tier == "free" ? 0 : 17); // display-only (F4)
    }

    [Theory]
    [InlineData("solo", 22, 220)]
    [InlineData("studio", 49, 490)]
    [InlineData("studioPlus", 99, 990)]
    public async Task ReconcileCoreTiersAsync_EmptyDatabase_PaidTiersGetEurListPrices(string tier, int monthly, int yearly)
    {
        await DataSeeder.ReconcileCoreTiersAsync(_db);

        Guid id = TierId(tier);
        _db.PlanPrices.Single(pp => pp.PlanId == id && pp.Interval == BillingInterval.Monthly).Price.Should().Be(monthly);
        _db.PlanPrices.Single(pp => pp.PlanId == id && pp.Interval == BillingInterval.Yearly).Price.Should().Be(yearly);
        _db.PlanPrices.Single(pp => pp.PlanId == DataSeeder.FreePlanId).Price.Should().Be(0m);
    }

    // W2: a database still holding the pre-W2 catalogue (names Starter/Growth/Premium, old limits, unlinked prices)
    // is renamed in place: same ids, new names, limits and prices, and subscriptions stay attached to their tier.
    [Fact]
    public async Task ReconcileCoreTiersAsync_OldCatalogue_RenamesInPlaceKeepsIdsAndSubscriptions()
    {
        _db.Plans.Add(new Plan { Id = DataSeeder.FreePlanId, Name = "Free", MaxArtists = 1, MaxAppointmentsPerMonth = 15, MaxStorageGb = 1 });
        _db.Plans.Add(new Plan { Id = DataSeeder.SoloPlanId, Name = "Starter", YearlyDiscountPercent = 17, MaxArtists = 1, MaxAppointmentsPerMonth = 40, MaxStorageGb = 2 });
        _db.Plans.Add(new Plan { Id = DataSeeder.StudioPlanId, Name = "Growth", YearlyDiscountPercent = 17, MaxArtists = 3, MaxAppointmentsPerMonth = 150, MaxStorageGb = 10, AllowBrandingRemoval = true, AllowMarketingCampaigns = true });
        _db.Plans.Add(new Plan { Id = DataSeeder.StudioPlusPlanId, Name = "Premium", YearlyDiscountPercent = 17, MaxArtists = 10, MaxAppointmentsPerMonth = 1000, MaxStorageGb = 50, AllowBrandingRemoval = true, AllowMarketingCampaigns = true, AllowApiAccess = true });
        _db.PlanPrices.Add(new PlanPrice { PlanId = DataSeeder.FreePlanId, Interval = BillingInterval.Monthly, Price = 0m });
        _db.PlanPrices.Add(new PlanPrice { PlanId = DataSeeder.SoloPlanId, Interval = BillingInterval.Monthly, Price = 29m });
        _db.PlanPrices.Add(new PlanPrice { PlanId = DataSeeder.SoloPlanId, Interval = BillingInterval.Yearly, Price = 290m });
        _db.PlanPrices.Add(new PlanPrice { PlanId = DataSeeder.StudioPlanId, Interval = BillingInterval.Monthly, Price = 59m });
        _db.PlanPrices.Add(new PlanPrice { PlanId = DataSeeder.StudioPlanId, Interval = BillingInterval.Yearly, Price = 590m });
        _db.PlanPrices.Add(new PlanPrice { PlanId = DataSeeder.StudioPlusPlanId, Interval = BillingInterval.Monthly, Price = 79m });
        _db.PlanPrices.Add(new PlanPrice { PlanId = DataSeeder.StudioPlusPlanId, Interval = BillingInterval.Yearly, Price = 790m });
        Guid studioId = Guid.NewGuid();
        _db.Subscriptions.Add(new Subscription { Id = Guid.NewGuid(), StudioId = studioId, PlanId = DataSeeder.StudioPlanId, Status = SubscriptionStatus.Active });
        await _db.SaveChangesAsync();

        await DataSeeder.ReconcileCoreTiersAsync(_db);

        _db.Plans.Should().HaveCount(4);
        _db.PlanPrices.Should().HaveCount(7);
        _db.Plans.Single(p => p.Id == DataSeeder.SoloPlanId).Name.Should().Be("Solo");
        _db.Plans.Single(p => p.Id == DataSeeder.StudioPlanId).Name.Should().Be("Studio");
        _db.Plans.Single(p => p.Id == DataSeeder.StudioPlusPlanId).Name.Should().Be("Studio Plus");
        _db.Plans.Single(p => p.Id == DataSeeder.FreePlanId).MaxAppointmentsPerMonth.Should().Be(20);
        _db.Plans.Single(p => p.Id == DataSeeder.StudioPlanId).MaxArtists.Should().Be(5);
        _db.PlanPrices.Single(pp => pp.PlanId == DataSeeder.StudioPlanId && pp.Interval == BillingInterval.Monthly).Price.Should().Be(49m);

        Subscription subscription = _db.Subscriptions.Single(s => s.StudioId == studioId);
        subscription.PlanId.Should().Be(DataSeeder.StudioPlanId);
        _db.Plans.Single(p => p.Id == subscription.PlanId).Name.Should().Be("Studio");
    }

    private static Guid TierId(string tier) => tier switch
    {
        "free" => DataSeeder.FreePlanId,
        "solo" => DataSeeder.SoloPlanId,
        "studio" => DataSeeder.StudioPlanId,
        "studioPlus" => DataSeeder.StudioPlusPlanId,
        _ => throw new ArgumentOutOfRangeException(nameof(tier)),
    };

    [Fact]
    public async Task ReconcileCoreTiersAsync_StaleSoloMissingMaxFields_BackfillsThem()
    {
        _db.Plans.Add(new Plan
        {
            Id = DataSeeder.SoloPlanId,
            Name = "Starter",
            YearlyDiscountPercent = 17,
            MaxArtists = null,
            MaxAppointmentsPerMonth = null,
            MaxStorageGb = null,
        });
        await _db.SaveChangesAsync();

        await DataSeeder.ReconcileCoreTiersAsync(_db);

        Plan solo = _db.Plans.Single(p => p.Id == DataSeeder.SoloPlanId);
        solo.Name.Should().Be("Solo");
        solo.MaxArtists.Should().Be(1);
        solo.MaxAppointmentsPerMonth.Should().BeNull();
        solo.MaxNotificationsPerMonth.Should().BeNull();
        solo.MaxSmsPerMonth.Should().Be(50);
        solo.MaxStorageGb.Should().Be(10);
        solo.MaxLocations.Should().BeNull();
    }

    [Fact]
    public async Task ReconcileCoreTiersAsync_ExistingPlanPriceDrift_CorrectsPrice()
    {
        _db.Plans.Add(new Plan { Id = DataSeeder.SoloPlanId, Name = "Starter" });
        _db.PlanPrices.Add(new PlanPrice
        {
            PlanId = DataSeeder.SoloPlanId,
            Interval = BillingInterval.Monthly,
            Price = 19m, // stale/drifted price
        });
        await _db.SaveChangesAsync();

        await DataSeeder.ReconcileCoreTiersAsync(_db);

        _db.PlanPrices.Single(pp => pp.PlanId == DataSeeder.SoloPlanId && pp.Interval == BillingInterval.Monthly)
            .Price.Should().Be(22m);
    }

    // W9-COL: the Stripe-linked "keep the stored price" branch is gone with the column, so a drifted yearly row is
    // corrected like a monthly one (replaces the two StripePriceId tests and the linked-drift warning test).
    [Fact]
    public async Task ReconcileCoreTiersAsync_ExistingYearlyPlanPriceDrift_CorrectsPrice()
    {
        _db.Plans.Add(new Plan { Id = DataSeeder.SoloPlanId, Name = "Starter" });
        _db.PlanPrices.Add(new PlanPrice
        {
            PlanId = DataSeeder.SoloPlanId,
            Interval = BillingInterval.Yearly,
            Price = 290m, // the pre-W2 price
        });
        await _db.SaveChangesAsync();

        await DataSeeder.ReconcileCoreTiersAsync(_db);

        _db.PlanPrices.Single(pp => pp.PlanId == DataSeeder.SoloPlanId && pp.Interval == BillingInterval.Yearly)
            .Price.Should().Be(220m);
    }

    [Fact]
    public async Task ReconcileCoreTiersAsync_ExistingProRowWithPrice_KeepsRowDeactivatesPriceLeavesValueUntouched()
    {
        _db.Plans.Add(new Plan { Id = DataSeeder.ProPlanId, Name = "Pro", YearlyDiscountPercent = 17 });
        _db.PlanPrices.Add(new PlanPrice
        {
            PlanId = DataSeeder.ProPlanId,
            Interval = BillingInterval.Monthly,
            Price = 99m,
            IsActive = true,
        });
        await _db.SaveChangesAsync();

        await DataSeeder.ReconcileCoreTiersAsync(_db);

        Plan pro = _db.Plans.Single(p => p.Id == DataSeeder.ProPlanId);
        pro.Name.Should().Be("Pro");

        PlanPrice proPrice = _db.PlanPrices.Single(pp => pp.PlanId == DataSeeder.ProPlanId);
        proPrice.IsActive.Should().BeFalse();
        proPrice.Price.Should().Be(99m); // untouched — reconciler no longer manages Pro's price value
    }

    [Fact]
    public async Task ReconcileCoreTiersAsync_CalledTwice_IsIdempotent()
    {
        await DataSeeder.ReconcileCoreTiersAsync(_db);
        await DataSeeder.ReconcileCoreTiersAsync(_db);

        _db.Plans.Should().HaveCount(4);
        _db.PlanPrices.Should().HaveCount(7);
        _db.Plans.Count(p => p.Id == DataSeeder.StudioPlusPlanId).Should().Be(1);
    }

    [Fact]
    public async Task ReconcileCoreTiersAsync_CalledTwiceWithRetiredPro_StaysIdempotent()
    {
        _db.Plans.Add(new Plan { Id = DataSeeder.ProPlanId, Name = "Pro" });
        _db.PlanPrices.Add(new PlanPrice
        {
            PlanId = DataSeeder.ProPlanId,
            Interval = BillingInterval.Monthly,
            Price = 99m,
        });
        await _db.SaveChangesAsync();

        await DataSeeder.ReconcileCoreTiersAsync(_db);
        await DataSeeder.ReconcileCoreTiersAsync(_db);

        _db.PlanPrices.Count(pp => pp.PlanId == DataSeeder.ProPlanId).Should().Be(1);
        _db.PlanPrices.Single(pp => pp.PlanId == DataSeeder.ProPlanId).IsActive.Should().BeFalse();
    }

    // CMP3 (RUN7, Phi 10 Dec 2026, form Q1 "Off"): production Pro had campaigns on with a NULL cap. The reconcile
    // switches a retired tier's campaigns off with a cap of 0 and leaves the rest of the row alone.
    [Fact]
    public async Task ReconcileCoreTiersAsync_RetiredProWithCampaignsOnAndNullCap_TurnsCampaignsOffWithZeroCap()
    {
        _db.Plans.Add(new Plan
        {
            Id = DataSeeder.ProPlanId,
            Name = "Pro",
            YearlyDiscountPercent = 17,
            AllowMarketingCampaigns = true,
            MaxCampaignEmailsPerMonth = null,
            MaxArtists = 15,
            MaxSmsPerMonth = 500,
            AllowApiAccess = true,
        });
        await _db.SaveChangesAsync();

        await DataSeeder.ReconcileCoreTiersAsync(_db);

        Plan pro = _db.Plans.Single(p => p.Id == DataSeeder.ProPlanId);
        pro.AllowMarketingCampaigns.Should().BeFalse();
        pro.MaxCampaignEmailsPerMonth.Should().Be(0);
        // Only the campaign fields change.
        pro.Name.Should().Be("Pro");
        pro.MaxArtists.Should().Be(15);
        pro.MaxSmsPerMonth.Should().Be(500);
        pro.AllowApiAccess.Should().BeTrue();
    }

    [Fact]
    public async Task ReconcileCoreTiersAsync_RetiredProCampaignsOff_SecondRunChangesNothing()
    {
        _db.Plans.Add(new Plan
        {
            Id = DataSeeder.ProPlanId,
            Name = "Pro",
            AllowMarketingCampaigns = true,
            MaxCampaignEmailsPerMonth = null,
        });
        _db.PlanPrices.Add(new PlanPrice { PlanId = DataSeeder.ProPlanId, Interval = BillingInterval.Monthly, Price = 99m, IsActive = true });
        await _db.SaveChangesAsync();
        await DataSeeder.ReconcileCoreTiersAsync(_db);

        List<string> pendingAtSecondSave = [];
        void Capture(object? sender, SavingChangesEventArgs e) =>
            pendingAtSecondSave.AddRange(_db.ChangeTracker.Entries()
                .Where(entry => entry.State != EntityState.Unchanged)
                .Select(entry => $"{entry.Metadata.ClrType.Name}:{entry.State}"));
        _db.SavingChanges += Capture;
        try
        {
            await DataSeeder.ReconcileCoreTiersAsync(_db);
        }
        finally
        {
            _db.SavingChanges -= Capture;
        }

        pendingAtSecondSave.Should().BeEmpty();
        Plan pro = _db.Plans.Single(p => p.Id == DataSeeder.ProPlanId);
        pro.AllowMarketingCampaigns.Should().BeFalse();
        pro.MaxCampaignEmailsPerMonth.Should().Be(0);
    }

    [Fact]
    public async Task ReconcileCoreTiersAsync_RetiringProCampaigns_LeavesStudioAndStudioPlusCampaignCaps()
    {
        _db.Plans.Add(new Plan { Id = DataSeeder.ProPlanId, Name = "Pro", AllowMarketingCampaigns = true, MaxCampaignEmailsPerMonth = null });
        await _db.SaveChangesAsync();

        await DataSeeder.ReconcileCoreTiersAsync(_db);

        Plan studio = _db.Plans.Single(p => p.Id == DataSeeder.StudioPlanId);
        studio.AllowMarketingCampaigns.Should().BeTrue();
        studio.MaxCampaignEmailsPerMonth.Should().Be(1000);
        Plan studioPlus = _db.Plans.Single(p => p.Id == DataSeeder.StudioPlusPlanId);
        studioPlus.AllowMarketingCampaigns.Should().BeTrue();
        studioPlus.MaxCampaignEmailsPerMonth.Should().Be(3000);
    }

    [Fact]
    public async Task ReconcileCoreTiersAsync_DoesNotTouchDifferentlyNamedCustomPlan()
    {
        // A hand-created Plan (e.g. admin-cloned custom tier) not matching any of the
        // four reserved tier names must be left completely alone — this reconciler is
        // keyed on tier Name, so there is nowhere for a duplicate/orphan of a RESERVED
        // name to hide (the bug class both prior fixes had to clean up after).
        Guid customPlanId = Guid.NewGuid();
        Plan custom = new() { Id = customPlanId, Name = "Studio X Custom Deal", MaxArtists = 20 };
        custom.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 149m });
        _db.Plans.Add(custom);
        await _db.SaveChangesAsync();

        await DataSeeder.ReconcileCoreTiersAsync(_db);

        _db.Plans.Should().HaveCount(5); // 4 canonical + 1 untouched custom
        Plan stored = _db.Plans.Single(p => p.Id == customPlanId);
        stored.Name.Should().Be("Studio X Custom Deal");
        stored.MaxArtists.Should().Be(20);
        _db.PlanPrices.Single(pp => pp.PlanId == customPlanId).Price.Should().Be(149m);
    }

    // Program.cs reconciles the plan tiers BEFORE DataSeeder.SeedAsync, so the demo-data guard must not
    // be keyed on a plan: on a fresh database it would always say "already seeded" (2026-10-22).
    [Fact]
    public async Task DemoStudiosAlreadySeeded_FreshDatabaseWithOnlyThePlanTiers_IsFalse()
    {
        await DataSeeder.ReconcileCoreTiersAsync(_db);

        (await DataSeeder.DemoStudiosAlreadySeededAsync(_db)).Should().BeFalse();
    }

    [Fact]
    public async Task DemoStudiosAlreadySeeded_OnceTheFirstDemoStudioExists_IsTrue()
    {
        _db.Studios.Add(new Studio
        {
            Id = new Guid("bbbb0001-0000-0000-0000-000000000000"),
            Name = "Ink & Soul Studio",
            Slug = "ink-soul-studio",
            CountryCode = "AL",
            Currency = "EUR",
        });
        await _db.SaveChangesAsync();

        (await DataSeeder.DemoStudiosAlreadySeededAsync(_db)).Should().BeTrue();
    }
}
