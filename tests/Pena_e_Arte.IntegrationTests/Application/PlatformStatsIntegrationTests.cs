using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.Infrastructure.Services.ExchangeRates;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Application;

[Collection("Database")]
public class PlatformStatsIntegrationTests(DatabaseFixture fixture)
{
    [Fact]
    public async Task GetPlatformStats_WithMixedStudios_ReturnsCorrectCounts()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        Studio activeStudio = SeedStudio(isActive: true);
        Studio suspendedStudio = SeedStudio(isActive: false);
        db.Studios.AddRange(activeStudio, suspendedStudio);
        await db.SaveChangesAsync();

        Plan plan = new() { Name = $"Pro-{Guid.NewGuid():N}" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        Plan freePlan = new() { Name = $"Free-{Guid.NewGuid():N}" };
        freePlan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 0m });
        db.Plans.AddRange(plan, freePlan);

        Studio freeStudio = SeedStudio(isActive: true);
        Studio pastDueStudio = SeedStudio(isActive: true);
        Studio churningStudio = SeedStudio(isActive: true);
        db.Studios.AddRange(freeStudio, pastDueStudio, churningStudio);
        await db.SaveChangesAsync();

        db.Subscriptions.AddRange(
            new Subscription
            {
                StudioId = activeStudio.Id,
                PlanId = plan.Id,
                BillingInterval = BillingInterval.Monthly,
                Status = SubscriptionStatus.Active,
                TrialExpiresAt = DateTime.UtcNow.AddDays(30),
                CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
            },
            new Subscription
            {
                StudioId = freeStudio.Id,
                PlanId = freePlan.Id,
                BillingInterval = BillingInterval.Monthly,
                Status = SubscriptionStatus.Active,
                TrialExpiresAt = DateTime.UtcNow.AddDays(-30),
                CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
            },
            new Subscription
            {
                StudioId = pastDueStudio.Id,
                PlanId = plan.Id,
                BillingInterval = BillingInterval.Monthly,
                Status = SubscriptionStatus.PastDue,
                TrialExpiresAt = DateTime.UtcNow.AddDays(-30),
                CurrentPeriodEnd = DateTime.UtcNow.AddDays(-2),
            },
            new Subscription
            {
                StudioId = churningStudio.Id,
                PlanId = plan.Id,
                BillingInterval = BillingInterval.Monthly,
                Status = SubscriptionStatus.Active,
                CancelAtPeriodEnd = true,
                TrialExpiresAt = DateTime.UtcNow.AddDays(-30),
                CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
            });
        await db.SaveChangesAsync();

        await using AppDbContext readDb = fixture.CreateDbContext(Guid.Empty);
        GetPlatformStatsHandler handler = StatsHandler(readDb);

        PlatformStatsResponse result = await handler.Handle(new GetPlatformStatsQuery(), default);

        result.TotalStudios.Should().BeGreaterThanOrEqualTo(1);
        result.ActiveSubscriptions.Should().BeGreaterThanOrEqualTo(1);
        result.NewStudiosThisMonth.Should().BeGreaterThanOrEqualTo(2);
        result.Mrr.Should().BeGreaterThanOrEqualTo(49m + 49m); // activeStudio + churningStudio (still billing until period end)
        result.TrialConversionRate.Should().BeInRange(0, 1);

        // D4/D5/D6: the new revenue-reporting figures.
        result.PayingStudios.Should().BeGreaterThanOrEqualTo(2); // activeStudio + churningStudio — freeStudio excluded (0 price)
        result.AtRiskMrr.Should().BeGreaterThanOrEqualTo(49m);   // pastDueStudio
        result.ScheduledChurnMrr.Should().BeGreaterThanOrEqualTo(49m); // churningStudio
    }

    // B9 (8 Dec 2026), MRR in lek, on real MySQL with the real rate reader. The database is shared with every other
    // class of this collection (they run one after the other), so the lek and euro figures are checked as the change
    // this test's own rows make, and the stored rates are this test's own (ExchangeRateEndpointTests clears the table
    // before each of its tests, the same way).
    [Fact]
    public async Task GetPlatformStats_LekSubscriptions_AreCountedInLek_AndTheEuroTotalUsesTheStoredRate()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await db.ExchangeRates.ExecuteDeleteAsync();

        PlatformStatsResponse before = await StatsAsync();
        before.EuroTotal.Should().BeNull("no rate is stored");

        Plan plan = new() { Name = $"Lek-{Guid.NewGuid():N}" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 29m });
        db.Plans.Add(plan);
        Studio lekMonthly = SeedStudio(isActive: true);
        Studio lekYearly = SeedStudio(isActive: true);
        Studio lekPastDue = SeedStudio(isActive: true);
        Studio euro = SeedStudio(isActive: true);
        db.Studios.AddRange(lekMonthly, lekYearly, lekPastDue, euro);
        await db.SaveChangesAsync();

        Subscription Billed(Studio studio, string currency, BillingInterval interval, decimal amount, SubscriptionStatus status) => new()
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            BillingInterval = interval,
            Status = status,
            BilledUnitAmount = amount,
            BilledQuantity = 1,
            BilledCurrency = currency,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
        };
        db.Subscriptions.AddRange(
            Billed(lekMonthly, "all", BillingInterval.Monthly, 2_000m, SubscriptionStatus.Active),
            Billed(lekYearly, "all", BillingInterval.Yearly, 30_000m, SubscriptionStatus.Active),
            Billed(lekPastDue, "all", BillingInterval.Monthly, 5_000m, SubscriptionStatus.PastDue),
            Billed(euro, "eur", BillingInterval.Monthly, 29m, SubscriptionStatus.Active));
        await db.SaveChangesAsync();

        PlatformStatsResponse noRate = await StatsAsync();

        (noRate.Lek!.Mrr - before.Lek!.Mrr).Should().Be(4_500m, "2,000 a month plus a twelfth of 30,000");
        (noRate.Lek.PayingStudios - before.Lek.PayingStudios).Should().Be(2);
        (noRate.Lek.AtRiskMrr - before.Lek.AtRiskMrr).Should().Be(5_000m);
        (noRate.Mrr - before.Mrr).Should().Be(29m, "the lek amounts are not in the euro figure");
        (noRate.PayingStudios - before.PayingStudios).Should().Be(1);
        noRate.EuroTotal.Should().BeNull("still no rate: both currencies are reported, nothing is converted");

        // An older rate and the newest one: the newest is used, and its date travels with the total.
        DateOnly today = DateOnly.FromDateTime(DateTime.UtcNow);
        db.ExchangeRates.AddRange(
            ExchangeRate.Create("EUR", "ALL", today.AddDays(-3), 90m, "BoA-Fix", DateTime.UtcNow, DateTime.UtcNow),
            ExchangeRate.Create("EUR", "ALL", today.AddDays(-1), 100m, "BoA-Fix", DateTime.UtcNow, DateTime.UtcNow));
        await db.SaveChangesAsync();

        PlatformStatsResponse withRate = await StatsAsync();

        try
        {
            withRate.EuroTotal.Should().NotBeNull();
            withRate.EuroTotal!.Rate.Should().Be(100m);
            withRate.EuroTotal.RateDate.Should().Be(today.AddDays(-1).ToString("yyyy-MM-dd"));
            withRate.EuroTotal.RateSource.Should().Be("BoA-Fix");
            withRate.EuroTotal.RateIsStale.Should().BeFalse();
            withRate.EuroTotal.Mrr.Should().Be(
                withRate.Mrr + Math.Round(withRate.Lek!.Mrr / 100m, 2, MidpointRounding.AwayFromZero));
            withRate.EuroTotal.PayingStudios.Should().Be(withRate.PayingStudios + withRate.Lek.PayingStudios);
            // The parts did not move when a rate appeared.
            withRate.Mrr.Should().Be(noRate.Mrr);
            withRate.Lek.Should().Be(noRate.Lek);
        }
        finally
        {
            await db.ExchangeRates.ExecuteDeleteAsync();
        }
    }

    private async Task<PlatformStatsResponse> StatsAsync()
    {
        await using AppDbContext readDb = fixture.CreateDbContext(Guid.Empty);
        return await StatsHandler(readDb).Handle(new GetPlatformStatsQuery(), default);
    }

    private static GetPlatformStatsHandler StatsHandler(AppDbContext db) => new(
        db,
        new ExchangeRateProvider(db, TimeProvider.System),
        Microsoft.Extensions.Logging.Abstractions.NullLogger<GetPlatformStatsHandler>.Instance);

    private static Studio SeedStudio(bool isActive) => new()
    {
        Name = $"Stats Studio {Guid.NewGuid():N}"[..30],
        Slug = Guid.NewGuid().ToString("N")[..20],
        City = "Porto",
        OwnerEmail = $"{Guid.NewGuid():N}@test.com",
        IsActive = isActive,
        TrialExpiresAt = DateTime.UtcNow.AddDays(14),
    };
}
