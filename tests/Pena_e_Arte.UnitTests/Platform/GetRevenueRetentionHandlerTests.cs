using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform;

public class GetRevenueRetentionHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();

    private readonly IExchangeRateProvider _rates = Substitute.For<IExchangeRateProvider>();

    private GetRevenueRetentionHandler CreateSut() => new(_db, _rates);

    private static DateTime MonthStart(int monthsAgo)
    {
        DateTime now = DateTime.UtcNow;
        return new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-monthsAgo);
    }

    private void Add(
        Guid subscriptionId, RevenueEventType type, DateTime at, decimal before, decimal after,
        string currency = "eur", string? previousCurrency = null) =>
        _db.SubscriptionRevenueEvents.Add(new SubscriptionRevenueEvent
        {
            SubscriptionId = subscriptionId,
            StudioId = Guid.NewGuid(),
            OccurredAt = at,
            Type = type,
            MrrBefore = before,
            MrrAfter = after,
            Currency = currency,
            PreviousCurrency = previousCurrency,
            Source = "test",
            StripeEventId = Guid.NewGuid().ToString(),
        });

    [Fact]
    public async Task Handle_EmptyLedger_ReturnsNullRates()
    {
        RevenueRetentionResponse result = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        result.GrossRevenueRetention.Should().BeNull();
        result.NetRevenueRetention.Should().BeNull();
        result.StartMrr.Should().Be(0m);
    }

    [Fact]
    public async Task Handle_OnlyNewSubscriptionsInMeasuredMonth_StartMrrZero_ReturnsNullRates()
    {
        Add(Guid.NewGuid(), RevenueEventType.New, MonthStart(1), 0m, 59m);
        await _db.SaveChangesAsync();

        RevenueRetentionResponse result = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        result.GrossRevenueRetention.Should().BeNull();
        result.NetRevenueRetention.Should().BeNull();
    }

    [Fact]
    public async Task Handle_NoMovementInMeasuredMonth_BothRatesAreOneHundredPercent()
    {
        Add(Guid.NewGuid(), RevenueEventType.New, MonthStart(3), 0m, 59m);
        Add(Guid.NewGuid(), RevenueEventType.New, MonthStart(2), 0m, 100m);
        await _db.SaveChangesAsync();

        RevenueRetentionResponse result = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        result.StartMrr.Should().Be(159m);
        result.GrossRevenueRetention.Should().Be(1.0);
        result.NetRevenueRetention.Should().Be(1.0);
    }

    [Fact]
    public async Task Handle_ContractionChurnAndExpansionInMeasuredMonth_ComputesGrrAndNrrAgainstStartMrr()
    {
        Guid contracts = Guid.NewGuid();
        Guid churns = Guid.NewGuid();
        Guid expands = Guid.NewGuid();
        Add(contracts, RevenueEventType.New, MonthStart(3), 0m, 59m);
        Add(churns, RevenueEventType.New, MonthStart(3), 0m, 100m);
        Add(expands, RevenueEventType.New, MonthStart(3), 0m, 50m);

        Add(contracts, RevenueEventType.Contraction, MonthStart(1), 59m, 49m);   // -10
        Add(churns, RevenueEventType.Churn, MonthStart(1), 100m, 0m);            // -100
        Add(expands, RevenueEventType.Expansion, MonthStart(1), 50m, 80m);       // +30
        await _db.SaveChangesAsync();

        RevenueRetentionResponse result = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        result.StartMrr.Should().Be(209m);
        result.GrossRevenueRetention.Should().BeApproximately((209.0 - 10 - 100) / 209.0, 1e-9);
        result.NetRevenueRetention.Should().BeApproximately((209.0 + 30 - 10 - 100) / 209.0, 1e-9);
    }

    [Fact]
    public async Task Handle_NewAndReactivationAndSameMonthNewcomers_AreExcludedFromRetention()
    {
        Guid existing = Guid.NewGuid();
        Guid newcomer = Guid.NewGuid();
        Add(existing, RevenueEventType.New, MonthStart(2), 0m, 100m);

        Add(newcomer, RevenueEventType.New, MonthStart(1), 0m, 40m);                // new: excluded
        Add(newcomer, RevenueEventType.Expansion, MonthStart(1), 40m, 60m);         // not an existing customer: excluded
        Add(Guid.NewGuid(), RevenueEventType.Reactivation, MonthStart(1), 0m, 30m); // reactivation: excluded
        await _db.SaveChangesAsync();

        RevenueRetentionResponse result = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        result.StartMrr.Should().Be(100m);
        result.GrossRevenueRetention.Should().Be(1.0);
        result.NetRevenueRetention.Should().Be(1.0);
    }

    [Fact]
    public async Task Handle_MovementsInCurrentPartialMonth_AreIgnored()
    {
        Guid churnsNow = Guid.NewGuid();
        Add(churnsNow, RevenueEventType.New, MonthStart(3), 0m, 100m);
        Add(churnsNow, RevenueEventType.Churn, MonthStart(0), 100m, 0m);   // this month, not yet complete

        await _db.SaveChangesAsync();

        RevenueRetentionResponse result = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        result.StartMrr.Should().Be(100m);
        result.GrossRevenueRetention.Should().Be(1.0);
        result.NetRevenueRetention.Should().Be(1.0);
    }

    [Fact]
    public async Task Handle_ReportsTheMeasuredMonthStart()
    {
        RevenueRetentionResponse result = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        result.PeriodStart.Should().Be(MonthStart(1));
    }

    [Fact]
    public async Task Handle_LekSubscriptionsZeroAmountRows_ChangeNeitherRate()
    {
        // The rows a lek subscription left before MRR2: 0 before and 0 after, marked as euros. Its churn must not read
        // as lost revenue, nor may it join the cohort the rates are measured against.
        Guid contracts = Guid.NewGuid();
        Add(contracts, RevenueEventType.New, MonthStart(3), 0m, 100m);
        Add(contracts, RevenueEventType.Contraction, MonthStart(1), 100m, 80m);
        await _db.SaveChangesAsync();
        RevenueRetentionResponse before = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        Guid lekSubscription = Guid.NewGuid();
        Add(lekSubscription, RevenueEventType.Expansion, MonthStart(3).AddDays(1), 0m, 0m);
        Add(lekSubscription, RevenueEventType.Churn, MonthStart(1).AddDays(1), 0m, 0m);
        await _db.SaveChangesAsync();
        RevenueRetentionResponse after = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        before.StartMrr.Should().Be(100m);
        before.GrossRevenueRetention.Should().Be(0.8);
        before.NetRevenueRetention.Should().Be(0.8);
        after.Should().Be(before);
    }

    // ── MRR2 (11 Dec 2026): lek in the ledger ────────────────────────────

    private void BankOfAlbaniaSays(decimal? lekPerEuro, bool stale = false) =>
        _rates.GetLatestAsync("EUR", "ALL", Arg.Any<CancellationToken>()).Returns(
            lekPerEuro is decimal rate ? new ExchangeRateSnapshot(rate, new DateOnly(2026, 12, 7), "BoA-Fix", stale) : null);

    [Fact]
    public async Task Handle_EurosAndLek_AreOneRate_LekConvertedAtTheStoredRate()
    {
        BankOfAlbaniaSays(100m);
        Guid lekShrinks = Guid.NewGuid();
        Guid lekGrows = Guid.NewGuid();
        Add(Guid.NewGuid(), RevenueEventType.New, MonthStart(3), 0m, 100m);             // €100, stays
        Add(lekShrinks, RevenueEventType.New, MonthStart(3), 0m, 4_000m, "all");        // €40
        Add(lekGrows, RevenueEventType.New, MonthStart(3), 0m, 6_000m, "all");          // €60
        Add(lekShrinks, RevenueEventType.Churn, MonthStart(1).AddDays(1), 4_000m, 0m, "all");
        Add(lekGrows, RevenueEventType.Expansion, MonthStart(1).AddDays(1), 6_000m, 8_000m, "all");
        await _db.SaveChangesAsync();

        RevenueRetentionResponse result = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        result.StartMrr.Should().Be(200m);
        result.GrossRevenueRetention.Should().BeApproximately(0.8, 1e-9);   // lost €40 of €200
        result.NetRevenueRetention.Should().BeApproximately(0.9, 1e-9);     // and gained €20
        result.LekRate.Should().Be(100m);
        result.LekRateDate.Should().Be("2026-12-07");
        result.LekRateIsStale.Should().BeFalse();
        result.RateMissing.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_OnlyLek_AlsoHasARate()
    {
        BankOfAlbaniaSays(96.37m, stale: true);
        Guid sub = Guid.NewGuid();
        Add(sub, RevenueEventType.New, MonthStart(3), 0m, 4_000m, "all");
        Add(sub, RevenueEventType.Contraction, MonthStart(1).AddDays(1), 4_000m, 2_000m, "all");
        await _db.SaveChangesAsync();

        RevenueRetentionResponse result = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        result.GrossRevenueRetention.Should().BeApproximately(0.5, 1e-9);
        result.NetRevenueRetention.Should().BeApproximately(0.5, 1e-9);
        result.StartMrr.Should().Be(41.51m);      // 4,000 / 96.37, to the cent
        result.LekRateIsStale.Should().BeTrue();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public async Task Handle_LekAndNoUsableRate_GivesNoPercentage_AndSaysWhy(int? stored)
    {
        BankOfAlbaniaSays(stored);
        Add(Guid.NewGuid(), RevenueEventType.New, MonthStart(3), 0m, 100m);
        Add(Guid.NewGuid(), RevenueEventType.New, MonthStart(3), 0m, 4_000m, "all");
        await _db.SaveChangesAsync();

        RevenueRetentionResponse result = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        result.GrossRevenueRetention.Should().BeNull();
        result.NetRevenueRetention.Should().BeNull();
        result.RateMissing.Should().BeTrue();
        result.LekRate.Should().BeNull();
    }

    [Fact]
    public async Task Handle_NoLek_NeedsNoRate()
    {
        BankOfAlbaniaSays(null);
        Add(Guid.NewGuid(), RevenueEventType.New, MonthStart(3), 0m, 100m);
        Add(Guid.NewGuid(), RevenueEventType.New, MonthStart(1).AddDays(1), 0m, 4_000m, "all"); // new this period: not measured
        await _db.SaveChangesAsync();

        RevenueRetentionResponse result = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        result.GrossRevenueRetention.Should().Be(1.0);
        result.RateMissing.Should().BeFalse();
        result.LekRate.Should().BeNull();
        await _rates.DidNotReceiveWithAnyArgs().GetLatestAsync(default!, default!, default);
    }

    [Theory]
    [InlineData(10_000, 1.0, 1.0)]   // €100 to 10,000 lek, the same worth: nothing lost
    [InlineData(12_000, 1.0, 1.2)]   // worth more: an expansion, so it's in net only
    [InlineData(8_000, 0.8, 0.8)]    // worth less: that part is lost
    public async Task Handle_AStudioMovingToLek_CountsByWhatItIsWorth_NeverAsALostStudio(
        int lek, double expectedGross, double expectedNet)
    {
        BankOfAlbaniaSays(100m);
        Guid sub = Guid.NewGuid();
        Add(sub, RevenueEventType.New, MonthStart(3), 0m, 100m);
        Add(sub, RevenueEventType.CurrencyChange, MonthStart(1).AddDays(1), 100m, lek, "all", "eur");
        await _db.SaveChangesAsync();

        RevenueRetentionResponse result = await CreateSut().Handle(new GetRevenueRetentionQuery(), default);

        result.GrossRevenueRetention.Should().BeApproximately(expectedGross, 1e-9);
        result.NetRevenueRetention.Should().BeApproximately(expectedNet, 1e-9);
    }
}
