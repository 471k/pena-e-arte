using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.ConsentForms;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform;

public class GetMrrHistoryHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly CapturingLogger<GetMrrHistoryHandler> _logger = new();

    private GetMrrHistoryHandler CreateSut() => new(_db, _logger);

    [Fact]
    public async Task Handle_NoSubscriptions_ReturnsZeroMrrForEveryMonth()
    {
        List<MrrDataPointResponse> result = await CreateSut().Handle(new GetMrrHistoryQuery(3), default);

        result.Should().HaveCount(3);
        result.Should().OnlyContain(p => p.Mrr == 0m);
    }

    [Fact]
    public async Task Handle_MonthsClamped_StaysWithinOneToTwentyFour()
    {
        List<MrrDataPointResponse> result = await CreateSut().Handle(new GetMrrHistoryQuery(999), default);

        result.Should().HaveCount(24);
    }

    [Fact]
    public async Task Handle_MonthlySubscription_ContributesFullPriceToCurrentMonth()
    {
        Studio studio = SeedStudio();
        Plan plan = new() { Name = "Pro" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            CreatedAt = DateTime.UtcNow.AddDays(-5),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(25),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<MrrDataPointResponse> result = await CreateSut().Handle(new GetMrrHistoryQuery(1), default);

        result.Single().Mrr.Should().Be(49m);
    }

    [Fact]
    public async Task Handle_YearlySubscription_ContributesMonthlyEquivalent()
    {
        // Regression test for the confirmed pre-existing revenue-reporting bug — same
        // fix as GetPlatformStatsHandler's MRR calculation.
        Studio studio = SeedStudio();
        Plan plan = new() { Name = "Premium" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 79m });
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Yearly, Price = 790m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Yearly,
            Status = SubscriptionStatus.Active,
            CreatedAt = DateTime.UtcNow.AddDays(-5),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(360),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<MrrDataPointResponse> result = await CreateSut().Handle(new GetMrrHistoryQuery(1), default);

        result.Single().Mrr.Should().BeApproximately(790m / 12m, 0.01m);
    }

    [Fact]
    public async Task Handle_SubscriptionCreatedTwoMonthsAgo_ZeroBeforeCreation_FullAfter()
    {
        DateTime monthStart = new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        DateTime twoMonthsAgoStart = monthStart.AddMonths(-2);
        Studio studio = SeedStudio(trialExpiresAt: twoMonthsAgoStart.AddDays(-30));
        Plan plan = new() { Name = "Premium" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 79m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            CreatedAt = twoMonthsAgoStart.AddMonths(1).AddDays(5), // created last month
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<MrrDataPointResponse> result = await CreateSut().Handle(new GetMrrHistoryQuery(3), default);

        result[0].Mrr.Should().Be(0m);   // two months ago — not yet created
        result[1].Mrr.Should().Be(79m);  // last month — created mid-month, billing by month end
        result[2].Mrr.Should().Be(79m);  // current month
    }

    [Fact]
    public async Task Handle_AdminCancelledLastMonth_ZeroFromCancellationOnward()
    {
        DateTime monthStart = new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        DateTime lastMonthStart = monthStart.AddMonths(-1);
        Studio studio = SeedStudio(trialExpiresAt: lastMonthStart.AddMonths(-3));
        Plan plan = new() { Name = "Premium" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 79m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        Subscription subscription = new()
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Cancelled,
            CreatedAt = lastMonthStart.AddMonths(-2),
            CurrentPeriodEnd = monthStart.AddDays(10), // Stripe's future period end — must not be used
        };
        _db.Subscriptions.Add(subscription);
        await _db.SaveChangesAsync();

        AuditLogEntry cancelledEntry = AuditLogEntry.Create(
            Guid.NewGuid(), "Admin", AuditActions.SubscriptionCancelledByAdmin,
            AuditTargetTypes.Subscription, studio.Id, studio.Id, "{}");
        _db.AuditLogEntries.Add(cancelledEntry);
        await _db.SaveChangesAsync();
        _db.Entry(cancelledEntry).Property(e => e.CreatedAt).CurrentValue = lastMonthStart.AddDays(10);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<MrrDataPointResponse> result = await CreateSut().Handle(new GetMrrHistoryQuery(3), default);

        result[0].Mrr.Should().Be(79m); // two months ago — created, still billing
        result[1].Mrr.Should().Be(0m);  // last month — cancelled by admin partway through, before month end
        result[2].Mrr.Should().Be(0m);  // current month — Cancelled
    }

    [Fact]
    public async Task Handle_CurrentMonthPoint_MatchesPlatformStatsMrr_ToTheCent()
    {
        DateTime monthStart = new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        Plan plan = new() { Name = "Premium" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 79m });
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Yearly, Price = 790m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        Studio monthlyActive = SeedStudio(trialExpiresAt: monthStart.AddMonths(-6));
        Studio yearlyActive = SeedStudio(trialExpiresAt: monthStart.AddMonths(-6));
        Studio pastDue = SeedStudio(trialExpiresAt: monthStart.AddMonths(-6));
        Studio cancelled = SeedStudio(trialExpiresAt: monthStart.AddMonths(-6));
        Studio free = SeedStudio(trialExpiresAt: monthStart.AddMonths(-6));
        Studio suspended = SeedStudio(isActive: false, trialExpiresAt: monthStart.AddMonths(-6));
        Studio trialing = SeedStudio(trialExpiresAt: DateTime.UtcNow.AddDays(7));
        await _db.SaveChangesAsync();

        Plan freePlan = new() { Name = "Free" };
        freePlan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 0m });
        _db.Plans.Add(freePlan);
        await _db.SaveChangesAsync();

        _db.Subscriptions.AddRange(
            new Subscription { StudioId = monthlyActive.Id, PlanId = plan.Id, BillingInterval = BillingInterval.Monthly, Status = SubscriptionStatus.Active, CreatedAt = monthStart.AddMonths(-3), CurrentPeriodEnd = DateTime.UtcNow.AddDays(20) },
            new Subscription { StudioId = yearlyActive.Id, PlanId = plan.Id, BillingInterval = BillingInterval.Yearly, Status = SubscriptionStatus.Active, CreatedAt = monthStart.AddMonths(-3), CurrentPeriodEnd = DateTime.UtcNow.AddMonths(9) },
            new Subscription { StudioId = pastDue.Id, PlanId = plan.Id, BillingInterval = BillingInterval.Monthly, Status = SubscriptionStatus.PastDue, CreatedAt = monthStart.AddMonths(-3), CurrentPeriodEnd = DateTime.UtcNow.AddDays(-5) },
            new Subscription { StudioId = cancelled.Id, PlanId = plan.Id, BillingInterval = BillingInterval.Monthly, Status = SubscriptionStatus.Cancelled, CreatedAt = monthStart.AddMonths(-3), CurrentPeriodEnd = DateTime.UtcNow.AddDays(-1) },
            new Subscription { StudioId = free.Id, PlanId = freePlan.Id, BillingInterval = BillingInterval.Monthly, Status = SubscriptionStatus.Active, CreatedAt = monthStart.AddMonths(-3), CurrentPeriodEnd = DateTime.UtcNow.AddDays(20) },
            new Subscription { StudioId = suspended.Id, PlanId = plan.Id, BillingInterval = BillingInterval.Monthly, Status = SubscriptionStatus.Active, CreatedAt = monthStart.AddMonths(-3), CurrentPeriodEnd = DateTime.UtcNow.AddDays(20) },
            new Subscription { StudioId = trialing.Id, PlanId = null, BillingInterval = BillingInterval.Monthly, Status = SubscriptionStatus.Trialing, CreatedAt = DateTime.UtcNow.AddDays(-7), CurrentPeriodEnd = DateTime.UtcNow.AddDays(7) });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<MrrDataPointResponse> historyResult = await CreateSut().Handle(new GetMrrHistoryQuery(1), default);
        GetPlatformStatsHandler statsHandler = new(
            _db, Substitute.For<IExchangeRateProvider>(), new CapturingLogger<GetPlatformStatsHandler>());
        PlatformStatsResponse statsResult = await statsHandler.Handle(new GetPlatformStatsQuery(), default);

        historyResult.Single().Mrr.Should().Be(statsResult.Mrr);
        statsResult.Mrr.Should().Be(79m + (790m / 12m)); // monthly + yearly active only
    }

    [Fact]
    public async Task Handle_FallbackSubscription_LogsFallbackCount()
    {
        Studio studio = SeedStudio();
        Plan plan = new() { Name = "Pro" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            CreatedAt = DateTime.UtcNow.AddMonths(-3),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(20),
            BilledUnitAmount = null,
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await CreateSut().Handle(new GetMrrHistoryQuery(1), default);

        _logger.Entries.Should().ContainSingle(e =>
            e.Message.Contains("1") && e.Message.Contains("fallback", StringComparison.OrdinalIgnoreCase));
    }

    private Studio SeedStudio(bool isActive = true, DateTime? trialExpiresAt = null)
    {
        Studio studio = new()
        {
            Name = $"Studio-{Guid.NewGuid():N}"[..20],
            Slug = Guid.NewGuid().ToString("N")[..20],
            City = "Porto",
            OwnerEmail = $"{Guid.NewGuid():N}@test.com",
            IsActive = isActive,
            TrialExpiresAt = trialExpiresAt ?? DateTime.UtcNow.AddDays(14),
        };
        _db.Studios.Add(studio);
        return studio;
    }

    // ── Revenue ledger (recorded vs estimated months) ─────────────────────

    private static DateTime MonthStart(int monthsAgo)
    {
        DateTime now = DateTime.UtcNow;
        return new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-monthsAgo);
    }

    [Fact]
    public async Task Handle_EmptyLedger_EveryMonthIsEstimated()
    {
        List<MrrDataPointResponse> result = await CreateSut().Handle(new GetMrrHistoryQuery(4), default);

        result.Should().OnlyContain(p => p.IsEstimated);
    }

    [Fact]
    public async Task Handle_LedgerStartingMidHistory_SplitsEstimatedAndRecordedAtLedgerStart()
    {
        // A long-standing Active subscription the reconstruction would count at 49 in every month...
        Studio studio = SeedStudio(trialExpiresAt: DateTime.UtcNow.AddMonths(-10));
        Plan plan = new() { Name = "Pro" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();
        Subscription sub = new()
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            BilledUnitAmount = 49m,
            BilledQuantity = 1,
            BilledCurrency = "eur",
            CreatedAt = DateTime.UtcNow.AddMonths(-8),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(20),
        };
        _db.Subscriptions.Add(sub);
        await _db.SaveChangesAsync();

        // ...but the ledger, starting 10 days into month M-2, recorded it as 59.
        _db.SubscriptionRevenueEvents.Add(new SubscriptionRevenueEvent
        {
            SubscriptionId = sub.Id,
            StudioId = studio.Id,
            OccurredAt = MonthStart(2).AddDays(10),
            Type = RevenueEventType.New,
            MrrBefore = 0m,
            MrrAfter = 59m,
            Source = "seed",
            StripeEventId = "seed-new",
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<MrrDataPointResponse> result = await CreateSut().Handle(new GetMrrHistoryQuery(4), default);

        result.Should().HaveCount(4);
        result[0].Should().Be(new MrrDataPointResponse(MonthStart(3).ToString("yyyy-MM"), 49m, IsEstimated: true));
        result[1].Should().Be(new MrrDataPointResponse(MonthStart(2).ToString("yyyy-MM"), 59m, IsEstimated: false));
        result[2].Should().Be(new MrrDataPointResponse(MonthStart(1).ToString("yyyy-MM"), 59m, IsEstimated: false));
        result[3].Should().Be(new MrrDataPointResponse(MonthStart(0).ToString("yyyy-MM"), 59m, IsEstimated: false));
    }

    [Fact]
    public async Task Handle_LedgerCoveringWholeWindow_ChurnedSubscriptionDropsOutOfLaterMonths()
    {
        Studio studio = SeedStudio();
        Guid subscriptionId = Guid.NewGuid();
        _db.SubscriptionRevenueEvents.AddRange(
            new SubscriptionRevenueEvent
            {
                SubscriptionId = subscriptionId,
                StudioId = studio.Id,
                OccurredAt = MonthStart(3).AddDays(2),
                Type = RevenueEventType.New,
                MrrBefore = 0m,
                MrrAfter = 59m,
                Source = "seed",
                StripeEventId = "e1",
            },
            new SubscriptionRevenueEvent
            {
                SubscriptionId = subscriptionId,
                StudioId = studio.Id,
                OccurredAt = MonthStart(1).AddDays(2),
                Type = RevenueEventType.Churn,
                MrrBefore = 59m,
                MrrAfter = 0m,
                Source = "seed",
                StripeEventId = "e2",
            });
        await _db.SaveChangesAsync();

        List<MrrDataPointResponse> result = await CreateSut().Handle(new GetMrrHistoryQuery(4), default);

        result.Select(p => p.Mrr).Should().Equal(59m, 59m, 0m, 0m);
        result.Should().OnlyContain(p => !p.IsEstimated);
    }

    // ── B9 (8 Dec 2026): MRR in lek ──────────────────────────────────────

    private Subscription AddLekSubscription(Studio studio, Plan plan, BillingInterval interval, decimal billed, DateTime createdAt)
    {
        Subscription sub = new()
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            BillingInterval = interval,
            Status = SubscriptionStatus.Active,
            BilledUnitAmount = billed,
            BilledQuantity = 1,
            BilledCurrency = "all",
            CreatedAt = createdAt,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(20),
        };
        _db.Subscriptions.Add(sub);
        return sub;
    }

    [Fact]
    public async Task Handle_LekSubscriptions_AreReportedInMrrLek_AndNeverInTheEuroFigure()
    {
        Plan plan = new() { Name = "Studio" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 29m });
        _db.Plans.Add(plan);
        Studio monthly = SeedStudio(trialExpiresAt: MonthStart(4));
        Studio yearly = SeedStudio(trialExpiresAt: MonthStart(4));
        Studio euro = SeedStudio(trialExpiresAt: MonthStart(4));
        await _db.SaveChangesAsync();

        AddLekSubscription(monthly, plan, BillingInterval.Monthly, 2_000m, MonthStart(1).AddDays(3)); // started last month
        AddLekSubscription(yearly, plan, BillingInterval.Yearly, 24_000m, MonthStart(0));              // started this month
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = euro.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            BilledUnitAmount = 29m,
            BilledQuantity = 1,
            BilledCurrency = "eur",
            CreatedAt = MonthStart(3),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(20),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<MrrDataPointResponse> result = await CreateSut().Handle(new GetMrrHistoryQuery(3), default);

        // Lek, in lek: nothing two months ago, the monthly one from last month, both now (24,000 / 12 = 2,000).
        result.Select(p => p.MrrLek).Should().Equal(0m, 2_000m, 4_000m);
        // The euro figure is the euro subscription alone, in every month: 2,000 lek never became 2,000 euros.
        result.Select(p => p.Mrr).Should().Equal(29m, 29m, 29m);
    }

    [Fact]
    public async Task Handle_RecordedEuroHistory_ReadsExactlyAsBefore_WithALekSubscriptionBesideIt()
    {
        // A lek subscription, and the zero-amount rows one left in the ledger before MRR2, must not move a single euro
        // figure, nor make the lek figure count as recorded.
        Studio euroStudio = SeedStudio(trialExpiresAt: MonthStart(6));
        Studio lekStudio = SeedStudio(trialExpiresAt: MonthStart(6));
        Plan plan = new() { Name = "Studio" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 59m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        Guid euroSubscriptionId = Guid.NewGuid();
        _db.SubscriptionRevenueEvents.AddRange(
            new SubscriptionRevenueEvent
            {
                SubscriptionId = euroSubscriptionId,
                StudioId = euroStudio.Id,
                OccurredAt = MonthStart(3).AddDays(2),
                Type = RevenueEventType.New,
                MrrBefore = 0m,
                MrrAfter = 59m,
                Source = "seed",
                StripeEventId = "eur-new",
            },
            new SubscriptionRevenueEvent
            {
                SubscriptionId = euroSubscriptionId,
                StudioId = euroStudio.Id,
                OccurredAt = MonthStart(2).AddDays(9),
                Type = RevenueEventType.Expansion,
                MrrBefore = 59m,
                MrrAfter = 79m,
                Source = "seed",
                StripeEventId = "eur-expansion",
            });
        await _db.SaveChangesAsync();

        List<MrrDataPointResponse> before = await CreateSut().Handle(new GetMrrHistoryQuery(4), default);

        Subscription lek = AddLekSubscription(lekStudio, plan, BillingInterval.Monthly, 2_000m, MonthStart(2));
        await _db.SaveChangesAsync();
        // What the writers recorded for a lek subscription before MRR2: a euro row with 0 before and 0 after.
        _db.SubscriptionRevenueEvents.Add(new SubscriptionRevenueEvent
        {
            SubscriptionId = lek.Id,
            StudioId = lekStudio.Id,
            OccurredAt = MonthStart(1).AddDays(1),
            Type = RevenueEventType.Expansion,
            MrrBefore = 0m,
            MrrAfter = 0m,
            Source = "seed",
            StripeEventId = "lek-zero-row",
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<MrrDataPointResponse> after = await CreateSut().Handle(new GetMrrHistoryQuery(4), default);

        before.Select(p => p.Mrr).Should().Equal(59m, 79m, 79m, 79m);
        after.Select(p => p.Mrr).Should().Equal(before.Select(p => p.Mrr));
        after.Select(p => p.IsEstimated).Should().Equal(before.Select(p => p.IsEstimated));
        after.Select(p => p.MrrLek).Should().Equal(0m, 2_000m, 2_000m, 2_000m);
        after.Should().OnlyContain(p => p.IsLekEstimated);
        before.Should().OnlyContain(p => p.MrrLek == 0m);
    }

    // ── MRR2 (11 Dec 2026): lek in the ledger ────────────────────────────

    private static SubscriptionRevenueEvent LedgerRow(
        Subscription s, RevenueEventType type, DateTime at, decimal before, decimal after, string currency, string? previous = null) =>
        new()
        {
            SubscriptionId = s.Id,
            StudioId = s.StudioId,
            OccurredAt = at,
            Type = type,
            MrrBefore = before,
            MrrAfter = after,
            Currency = currency,
            PreviousCurrency = previous,
            Source = "seed",
            StripeEventId = Guid.NewGuid().ToString(),
        };

    [Fact]
    public async Task Handle_LekIsReadFromTheLedgerFromItsOwnFirstRow_AndEstimatedBeforeIt()
    {
        Plan plan = new() { Name = "Studio" };
        _db.Plans.Add(plan);
        Studio studio = SeedStudio(trialExpiresAt: MonthStart(6));
        await _db.SaveChangesAsync();
        // Billed 4,000 now; it paid 400 until this month. The reconstruction can't know that, the ledger does.
        Subscription lek = AddLekSubscription(studio, plan, BillingInterval.Monthly, 4_000m, MonthStart(3));
        Guid euro = Guid.NewGuid();
        _db.SubscriptionRevenueEvents.AddRange(
            new SubscriptionRevenueEvent
            {
                SubscriptionId = euro,
                StudioId = Guid.NewGuid(),
                OccurredAt = MonthStart(2).AddDays(1),
                Type = RevenueEventType.New,
                MrrAfter = 59m,
                Source = "seed",
                StripeEventId = "eur-new",
            },
            LedgerRow(lek, RevenueEventType.New, MonthStart(1).AddDays(1), 0m, 400m, "all"),
            LedgerRow(lek, RevenueEventType.Expansion, MonthStart(0), 400m, 4_000m, "all"));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<MrrDataPointResponse> result = await CreateSut().Handle(new GetMrrHistoryQuery(4), default);

        result.Select(p => p.Mrr).Should().Equal(0m, 59m, 59m, 59m);
        result.Select(p => p.IsEstimated).Should().Equal(true, false, false, false);
        result.Select(p => p.MrrLek).Should().Equal(4_000m, 4_000m, 400m, 4_000m);
        result.Select(p => p.IsLekEstimated).Should().Equal(true, true, false, false);
    }

    [Fact]
    public async Task Handle_AStudioThatMovedFromEurosToLek_LeavesTheEuroFigureAndEntersTheLekOne()
    {
        Plan plan = new() { Name = "Studio" };
        _db.Plans.Add(plan);
        Studio studio = SeedStudio(trialExpiresAt: MonthStart(6));
        await _db.SaveChangesAsync();
        Subscription sub = AddLekSubscription(studio, plan, BillingInterval.Monthly, 4_000m, MonthStart(3));
        _db.SubscriptionRevenueEvents.AddRange(
            LedgerRow(sub, RevenueEventType.New, MonthStart(2).AddDays(1), 0m, 49m, "eur"),
            LedgerRow(sub, RevenueEventType.CurrencyChange, MonthStart(1).AddDays(1), 49m, 4_000m, "all", "eur"));
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        List<MrrDataPointResponse> result = await CreateSut().Handle(new GetMrrHistoryQuery(3), default);

        result.Select(p => p.Mrr).Should().Equal(49m, 0m, 0m);
        result.Skip(1).Select(p => p.MrrLek).Should().Equal(4_000m, 4_000m);
        result.Skip(1).Should().OnlyContain(p => !p.IsEstimated && !p.IsLekEstimated);
    }
}
