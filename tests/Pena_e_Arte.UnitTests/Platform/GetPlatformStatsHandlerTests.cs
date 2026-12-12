using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.ConsentForms;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform;

public class GetPlatformStatsHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly CapturingLogger<GetPlatformStatsHandler> _logger = new();

    // No rate stored unless a test says otherwise (B9): the substitute answers null.
    private readonly IExchangeRateProvider _rates = Substitute.For<IExchangeRateProvider>();

    private GetPlatformStatsHandler CreateSut() => new(_db, _rates, _logger);

    [Fact]
    public async Task Handle_NoData_ReturnsZeroStats()
    {
        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.TotalStudios.Should().Be(0);
        result.ActiveSubscriptions.Should().Be(0);
        result.TrialStudios.Should().Be(0);
        result.GracePeriodStudios.Should().Be(0);
        result.Mrr.Should().Be(0);
        result.MrrGrowthPercent.Should().BeNull();
        result.TrialConversionRate.Should().Be(0);
        result.NewStudiosThisMonth.Should().Be(0);
        result.PayingStudios.Should().Be(0);
        result.AtRiskMrr.Should().Be(0);
        result.ScheduledChurnMrr.Should().Be(0);
        result.PausedMrr.Should().Be(0);
        result.DiscountsThisMonth.Should().Be(0);
        result.RefundsThisMonth.Should().Be(0);
    }

    [Fact]
    public async Task Handle_WithStudios_CountsAllStudiosInTotal_IncludingSuspended()
    {
        SeedStudio(isActive: true);
        SeedStudio(isActive: false, trialExpiresAt: DateTime.UtcNow.AddDays(-30));
        await _db.SaveChangesAsync();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.TotalStudios.Should().Be(2); // both active and suspended count toward total
        // Neither is a trial: the active one has no Subscription row, which access treats as data corruption
        // (TenantMiddleware answers 402 on every request), whatever Studio.TrialExpiresAt says.
        result.TrialStudios.Should().Be(0);
    }

    [Fact]
    public async Task Handle_StudioWithoutSubscriptionRow_IsNotCountedAsTrialing_EvenWithAFutureTrialDate()
    {
        // Stats vs access (run 2, item K): SubscriptionAccessService reads only the Subscription row, and a
        // missing one is a 402 on every request (TenantMiddleware). Counting it as trialing reported a studio the
        // platform refuses as a healthy trial, and inflated the conversion denominator.
        Studio noRow = SeedStudio(isActive: true, trialExpiresAt: DateTime.UtcNow.AddDays(10));
        // Control: a real trial in the same run, so a zero above can't come from the test seeing no trials at all.
        Studio trial = SeedStudio(isActive: true, trialExpiresAt: DateTime.UtcNow.AddDays(10));
        await _db.SaveChangesAsync();
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = trial.Id,
            Status = SubscriptionStatus.Trialing,
            TrialExpiresAt = DateTime.UtcNow.AddDays(10),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
        });
        await _db.SaveChangesAsync();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.TrialStudios.Should().Be(1, "only the studio with a Trialing row is let in by access");
        result.TrialConversionRate.Should().Be(0); // 0 active / (0 active + 1 trial + 0 grace)
        result.TotalStudios.Should().Be(2, "the studio without a row still exists and still counts in the total");
        noRow.Subscription.Should().BeNull();
    }

    [Fact]
    public async Task Handle_WithActiveAndTrialSubscriptions_CountsBoth()
    {
        Studio s1 = SeedStudio(isActive: true);
        Studio s2 = SeedStudio(isActive: true);
        await _db.SaveChangesAsync();

        _db.Subscriptions.Add(new Subscription
        {
            StudioId = s1.Id,
            Status = SubscriptionStatus.Active,
            TrialExpiresAt = DateTime.UtcNow.AddDays(30),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
        });
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = s2.Id,
            Status = SubscriptionStatus.Trialing,
            TrialExpiresAt = DateTime.UtcNow.AddDays(7),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(7),
        });
        await _db.SaveChangesAsync();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.ActiveSubscriptions.Should().Be(1);
        result.TrialStudios.Should().Be(1);
    }

    [Fact]
    public async Task Handle_MrrCalculation_SumsOnlyActiveSubscriptionPlanPrices()
    {
        Studio active = SeedStudio(isActive: true);
        Studio trialing = SeedStudio(isActive: true);
        Plan plan = new() { Name = "Pro" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        _db.Subscriptions.Add(new Subscription
        {
            StudioId = active.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            TrialExpiresAt = DateTime.UtcNow.AddDays(30),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
        });
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = trialing.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Trialing,
            TrialExpiresAt = DateTime.UtcNow.AddDays(7),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(7),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.Mrr.Should().Be(49m);
        result.PayingStudios.Should().Be(1);
    }

    [Fact]
    public async Task Handle_MrrCalculation_YearlySubscriptionContributesMonthlyEquivalent()
    {
        // Regression test for the confirmed pre-existing revenue-reporting bug: MRR must
        // use the PlanPrice matching the subscription's actual BillingInterval, not the
        // Plan's decorative Monthly reference figure. A €790/yr subscription contributes
        // €65.83/mo to MRR, not the tier's separate €79 Monthly price.
        Studio studio = SeedStudio(isActive: true);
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
            TrialExpiresAt = DateTime.UtcNow.AddDays(30),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.Mrr.Should().BeApproximately(790m / 12m, 0.01m);
    }

    [Fact]
    public async Task Handle_TrialConversionRate_IsActiveOverActivePlusTrialPlusGrace()
    {
        Studio active = SeedStudio(isActive: true, trialExpiresAt: DateTime.UtcNow.AddDays(-30));
        Studio trial = SeedStudio(isActive: true, trialExpiresAt: DateTime.UtcNow.AddDays(-30));
        Studio grace = SeedStudio(isActive: true, trialExpiresAt: DateTime.UtcNow.AddDays(-30));
        await _db.SaveChangesAsync();

        _db.Subscriptions.Add(new Subscription { StudioId = active.Id, Status = SubscriptionStatus.Active, CurrentPeriodEnd = DateTime.UtcNow.AddDays(30) });
        _db.Subscriptions.Add(new Subscription { StudioId = trial.Id, Status = SubscriptionStatus.Trialing, CurrentPeriodEnd = DateTime.UtcNow.AddDays(7) });
        _db.Subscriptions.Add(new Subscription { StudioId = grace.Id, Status = SubscriptionStatus.GracePeriod, CurrentPeriodEnd = DateTime.UtcNow.AddDays(7) });
        await _db.SaveChangesAsync();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.GracePeriodStudios.Should().Be(1);
        result.TrialConversionRate.Should().Be(1.0 / 3.0); // PB7: the exact share; the dashboard rounds it once
    }

    [Fact]
    public async Task Handle_NewStudiosThisMonth_CountsOnlyCurrentCalendarMonth()
    {
        SeedStudio(isActive: true); // CreatedAt defaults to now
        _db.Studios.Add(new Studio
        {
            Name = "Old Studio",
            Slug = Guid.NewGuid().ToString("N")[..20],
            City = "Porto",
            OwnerEmail = "old@test.com",
            IsActive = true,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-60),
            CreatedAt = DateTime.UtcNow.AddMonths(-2),
        });
        await _db.SaveChangesAsync();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.NewStudiosThisMonth.Should().Be(1);
    }

    [Fact]
    public async Task Handle_WithPastDueStudio_CountsPastDueSeparately()
    {
        Studio studio = SeedStudio(isActive: true);
        Plan plan = new() { Name = "Pro" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.PastDue,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-5),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(-5),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.PastDueStudios.Should().Be(1);
        result.ActiveSubscriptions.Should().Be(0);
        result.GracePeriodStudios.Should().Be(0);
        result.Mrr.Should().Be(0); // PastDue is not in headline MRR (D1)
        result.AtRiskMrr.Should().Be(49m);
    }

    [Fact]
    public async Task Handle_ActiveCancelAtPeriodEnd_StaysInMrr_AlsoReportsScheduledChurn()
    {
        Studio studio = SeedStudio(isActive: true);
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
            CancelAtPeriodEnd = true,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-5),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.Mrr.Should().Be(49m);
        result.ScheduledChurnMrr.Should().Be(49m);
    }

    [Fact]
    public async Task Handle_SuspendedStudioWithActiveSubscription_ExcludedFromMrr_ReportedAsPaused()
    {
        Studio studio = SeedStudio(isActive: false);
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
            TrialExpiresAt = DateTime.UtcNow.AddDays(-30),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.Mrr.Should().Be(0m);
        result.PausedMrr.Should().Be(49m);
    }

    [Fact]
    public async Task Handle_WithSuspendedStudio_CountsSuspendedSeparatelyAndIncludesInTotal()
    {
        SeedStudio(isActive: false); // suspended
        SeedStudio(isActive: true);  // active trial
        await _db.SaveChangesAsync();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.SuspendedStudios.Should().Be(1);
        result.TotalStudios.Should().Be(2); // total includes all tenants (active + suspended)
    }

    [Fact]
    public async Task Handle_TotalStudios_EqualsActivePlusTrial_PlusGrace_PlusPastDue_PlusCancelled()
    {
        Studio s1 = SeedStudio(isActive: true);
        Studio s2 = SeedStudio(isActive: true);
        Studio s3 = SeedStudio(isActive: true);
        await _db.SaveChangesAsync();

        _db.Subscriptions.Add(new Subscription { StudioId = s1.Id, Status = SubscriptionStatus.Active, CurrentPeriodEnd = DateTime.UtcNow.AddDays(30), TrialExpiresAt = DateTime.UtcNow.AddDays(30) });
        _db.Subscriptions.Add(new Subscription { StudioId = s2.Id, Status = SubscriptionStatus.PastDue, CurrentPeriodEnd = DateTime.UtcNow.AddDays(-2), TrialExpiresAt = DateTime.UtcNow.AddDays(-2) });
        _db.Subscriptions.Add(new Subscription { StudioId = s3.Id, Status = SubscriptionStatus.Cancelled, CurrentPeriodEnd = DateTime.UtcNow.AddDays(-5), TrialExpiresAt = DateTime.UtcNow.AddDays(-5) });
        await _db.SaveChangesAsync();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        int bucketSum = result.ActiveSubscriptions + result.TrialStudios
                      + result.GracePeriodStudios + result.PastDueStudios
                      + result.CancelledStudios;
        bucketSum.Should().Be(result.TotalStudios);
    }

    [Fact]
    public async Task Handle_MrrGrowthPercent_IsZeroWhenSameSubscriptionActiveBothMonths()
    {
        // Subscription created last month (trial already long over) and still active this
        // month → same in both periods → 0 % growth.
        DateTime lastMonthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-1);
        Studio studio = SeedStudio(isActive: true, trialExpiresAt: lastMonthStart.AddDays(-30));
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
            CreatedAt = lastMonthStart.AddDays(5),   // created last month
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30), // still active this month
            TrialExpiresAt = DateTime.UtcNow.AddDays(30),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.Mrr.Should().Be(49m);
        result.MrrGrowthPercent.Should().Be(0.0); // flat — same sub active both months
    }

    [Fact]
    public async Task Handle_MrrGrowthPercent_NullWhenLastMonthWasZero()
    {
        DateTime monthStart = new DateTime(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        Studio studio = SeedStudio(isActive: true, trialExpiresAt: monthStart.AddDays(-1));
        Plan plan = new() { Name = "Pro" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 79m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        // Created this month — no billing history before this month, so last month's MRR is 0.
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            CreatedAt = monthStart.AddDays(1),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
            TrialExpiresAt = DateTime.UtcNow.AddDays(30),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.Mrr.Should().Be(79m);
        result.MrrGrowthPercent.Should().BeNull();
    }

    [Fact]
    public async Task Handle_MixedSnapshotAndCurrencyExclusion_LogsCounts()
    {
        Studio fallback = SeedStudio(isActive: true);
        Studio current = SeedStudio(isActive: true);
        Studio excluded = SeedStudio(isActive: true);
        Plan plan = new() { Name = "Pro" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        _db.Subscriptions.Add(new Subscription
        {
            StudioId = fallback.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-5),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
            BilledUnitAmount = null,
        });
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = current.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-5),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
            BilledUnitAmount = 49m,
            BilledCurrency = "eur",
        });
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = excluded.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-5),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
            BilledUnitAmount = 49m,
            BilledCurrency = "usd",
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        _logger.Entries.Should().ContainSingle(e =>
            e.Message.Contains("1") && e.Message.Contains("fallback", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task Handle_DiscountsThisMonth_SumsCurrentMonthPaymentsOnly()
    {
        Studio studio = SeedStudio(isActive: true);
        await _db.SaveChangesAsync();
        Subscription sub = new()
        {
            StudioId = studio.Id,
            Status = SubscriptionStatus.Active,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(30),
            TrialExpiresAt = DateTime.UtcNow.AddDays(-5),
        };
        _db.Subscriptions.Add(sub);
        await _db.SaveChangesAsync();

        DateTime monthStart = new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        _db.SubscriptionInvoicePayments.Add(new SubscriptionInvoicePayment
        {
            SubscriptionId = sub.Id,
            StudioId = studio.Id,
            PokChargeId = "charge_this_month",
            AmountPaid = 79m,
            DiscountAmount = 15m,
            Currency = "eur",
            PaidAt = monthStart.AddDays(2),
        });
        _db.SubscriptionInvoicePayments.Add(new SubscriptionInvoicePayment
        {
            SubscriptionId = sub.Id,
            StudioId = studio.Id,
            PokChargeId = "charge_last_month",
            AmountPaid = 79m,
            DiscountAmount = 25m,
            Currency = "eur",
            PaidAt = monthStart.AddMonths(-1).AddDays(2),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.DiscountsThisMonth.Should().Be(15m);
    }

    [Fact]
    public async Task Handle_RefundsThisMonth_SumsOnlySucceededRowsCreatedThisCalendarMonth()
    {
        Studio studio = SeedStudio(isActive: true);
        await _db.SaveChangesAsync();
        Subscription sub = new()
        {
            StudioId = studio.Id,
            Status = SubscriptionStatus.Cancelled,
            CurrentPeriodEnd = DateTime.UtcNow,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-5),
        };
        _db.Subscriptions.Add(sub);
        await _db.SaveChangesAsync();

        DateTime monthStart = new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        SubscriptionRefund SucceededThisMonth() => new()
        {
            SubscriptionId = sub.Id,
            StudioId = studio.Id,
            SubscriptionInvoicePaymentId = Guid.NewGuid(),
            Amount = 200m,
            Currency = "eur",
            Rule = RefundRule.YearlyFormula,
            InitiatedByUserId = Guid.NewGuid(),
            Status = RefundStatus.Succeeded,
            CreatedAt = monthStart.AddDays(2),
        };

        _db.SubscriptionRefunds.Add(SucceededThisMonth());
        _db.SubscriptionRefunds.Add(new SubscriptionRefund
        {
            SubscriptionId = sub.Id,
            StudioId = studio.Id,
            SubscriptionInvoicePaymentId = Guid.NewGuid(),
            Amount = 300m,
            Currency = "eur",
            Rule = RefundRule.YearlyFormula,
            InitiatedByUserId = Guid.NewGuid(),
            Status = RefundStatus.Succeeded,
            CreatedAt = monthStart.AddMonths(-1).AddDays(2), // last month — excluded
        });
        _db.SubscriptionRefunds.Add(new SubscriptionRefund
        {
            SubscriptionId = sub.Id,
            StudioId = studio.Id,
            SubscriptionInvoicePaymentId = Guid.NewGuid(),
            Amount = 400m,
            Currency = "eur",
            Rule = RefundRule.YearlyFormula,
            InitiatedByUserId = Guid.NewGuid(),
            Status = RefundStatus.Pending, // not yet succeeded — excluded
            CreatedAt = monthStart.AddDays(3),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.RefundsThisMonth.Should().Be(200m);
    }

    // ── B9 (8 Dec 2026): MRR in lek ──────────────────────────────────────

    private static DateTime MonthStart(int monthsAgo)
    {
        DateTime now = DateTime.UtcNow;
        return new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc).AddMonths(-monthsAgo);
    }

    private void StoreRate(decimal lekPerEuro, DateOnly rateDate, bool isStale = false) =>
        _rates.GetLatestAsync("EUR", "ALL", Arg.Any<CancellationToken>())
            .Returns(new ExchangeRateSnapshot(lekPerEuro, rateDate, "BoA-Fix", isStale));

    /// <summary>A paid subscription billed <paramref name="billed"/> in <paramref name="currency"/>, billing since
    /// <paramref name="since"/> (the studio's trial ended long before).</summary>
    private async Task<Subscription> SeedBilledAsync(
        string currency, BillingInterval interval, decimal billed, DateTime since,
        SubscriptionStatus status = SubscriptionStatus.Active, bool studioIsActive = true, bool cancelAtPeriodEnd = false)
    {
        Studio studio = SeedStudio(isActive: studioIsActive, trialExpiresAt: MonthStart(12));
        Plan plan = new() { Name = $"Plan-{Guid.NewGuid():N}"[..12] };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 29m });
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Yearly, Price = 290m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        Subscription subscription = new()
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            BillingInterval = interval,
            Status = status,
            CancelAtPeriodEnd = cancelAtPeriodEnd,
            BilledUnitAmount = billed,
            BilledQuantity = 1,
            BilledCurrency = currency,
            CreatedAt = since,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(20),
        };
        _db.Subscriptions.Add(subscription);
        await _db.SaveChangesAsync();
        return subscription;
    }

    [Fact]
    public async Task Handle_LekMonthlyAndYearly_AreReportedInLek_AndTheEuroFiguresAreUnchanged()
    {
        await SeedBilledAsync("eur", BillingInterval.Monthly, 29m, MonthStart(3));
        _db.ChangeTracker.Clear();
        PlatformStatsResponse euroOnly = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        await SeedBilledAsync("all", BillingInterval.Monthly, 2_000m, MonthStart(3));
        await SeedBilledAsync("all", BillingInterval.Yearly, 30_000m, MonthStart(3));
        _db.ChangeTracker.Clear();
        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.Lek.Should().NotBeNull();
        result.Lek!.Mrr.Should().Be(2_000m + 2_500m, "a yearly lek plan counts a twelfth of 30,000");
        result.Lek.PayingStudios.Should().Be(2);
        result.Lek.MrrGrowthPercent.Should().Be(0.0, "both were billing at the end of last month too");

        // The euro subscription reads exactly as it did before any lek subscription existed.
        result.Mrr.Should().Be(29m).And.Be(euroOnly.Mrr);
        result.PayingStudios.Should().Be(1).And.Be(euroOnly.PayingStudios);
        result.MrrGrowthPercent.Should().Be(euroOnly.MrrGrowthPercent);
        result.AtRiskMrr.Should().Be(0m);
        result.ScheduledChurnMrr.Should().Be(0m);
        result.PausedMrr.Should().Be(0m);
        result.UncountedCurrencySubscriptions.Should().Be(0);

        euroOnly.Lek.Should().Be(new LekRevenueResponse(0m, null, 0, 0m, 0m, 0m));
    }

    [Fact]
    public async Task Handle_LekAtRisk_ScheduledChurn_AndPaused_FollowTheEuroRules_InLek()
    {
        await SeedBilledAsync("all", BillingInterval.Monthly, 2_000m, MonthStart(3));
        await SeedBilledAsync("all", BillingInterval.Monthly, 3_500m, MonthStart(3), cancelAtPeriodEnd: true);
        await SeedBilledAsync("all", BillingInterval.Monthly, 5_000m, MonthStart(3), status: SubscriptionStatus.PastDue);
        await SeedBilledAsync("all", BillingInterval.Monthly, 9_000m, MonthStart(3), studioIsActive: false);
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        // A plan set to cancel at period end still counts until it ends; past due and suspended do not.
        result.Lek!.Mrr.Should().Be(5_500m);
        result.Lek.ScheduledChurnMrr.Should().Be(3_500m);
        result.Lek.AtRiskMrr.Should().Be(5_000m);
        result.Lek.PausedMrr.Should().Be(9_000m);
        result.Lek.PayingStudios.Should().Be(2);
        // And none of it leaked into a euro figure.
        result.Mrr.Should().Be(0m);
        result.ScheduledChurnMrr.Should().Be(0m);
        result.AtRiskMrr.Should().Be(0m);
        result.PausedMrr.Should().Be(0m);
        result.PayingStudios.Should().Be(0);
    }

    [Fact]
    public async Task Handle_LaunchOfferSubscriber_CountsTheBilledAmount_NotAListPrice()
    {
        // The plan's list prices are 29 / 290 (euros); POK bills this subscriber the offer price in lek.
        await SeedBilledAsync("all", BillingInterval.Monthly, 1_450m, MonthStart(1));
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.Lek!.Mrr.Should().Be(1_450m);
        result.Mrr.Should().Be(0m);
    }

    [Fact]
    public async Task Handle_FreePlanRows_CountNothingInEitherCurrency()
    {
        await SeedBilledAsync("eur", BillingInterval.Monthly, 0m, MonthStart(3));
        await SeedBilledAsync("all", BillingInterval.Monthly, 0m, MonthStart(3));
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.Mrr.Should().Be(0m);
        result.PayingStudios.Should().Be(0);
        result.Lek!.Mrr.Should().Be(0m);
        result.Lek.PayingStudios.Should().Be(0);
    }

    [Fact]
    public async Task Handle_EuroTotal_ConvertsLekAtTheStoredRate_AndCarriesTheRateAndItsDate()
    {
        await SeedBilledAsync("eur", BillingInterval.Monthly, 29m, MonthStart(3));
        await SeedBilledAsync("all", BillingInterval.Monthly, 2_000m, MonthStart(3));
        await SeedBilledAsync("all", BillingInterval.Yearly, 30_000m, MonthStart(3));
        _db.ChangeTracker.Clear();
        StoreRate(96.5m, new DateOnly(2026, 12, 7));

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        // 4,500 lek / 96.5 = 46.632..., rounded once to 46.63; plus the 29 euros.
        result.EuroTotal.Should().Be(new EuroTotalRevenueResponse(
            Mrr: 75.63m,
            MrrGrowthPercent: 0.0,
            PayingStudios: 3,
            Rate: 96.5m,
            RateDate: "2026-12-07",
            RateSource: "BoA-Fix",
            RateIsStale: false,
            // RUN8 Phase 7: 29 x 96.5 = 2,798.50 lek, plus the 4,500 lek.
            LekTotalMrr: 7_298.50m,
            LekTotalMrrGrowthPercent: 0.0));
        // The parts stay what they were: the total is a third figure, not a rewrite of either.
        result.Mrr.Should().Be(29m);
        result.Lek!.Mrr.Should().Be(4_500m);
    }

    [Fact]
    public async Task Handle_NoStoredRate_GivesNoEuroTotal_AndStillReportsBothCurrencies()
    {
        await SeedBilledAsync("eur", BillingInterval.Monthly, 29m, MonthStart(3));
        await SeedBilledAsync("all", BillingInterval.Monthly, 2_000m, MonthStart(3));
        _db.ChangeTracker.Clear();

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.EuroTotal.Should().BeNull("no rate is stored, and a total is never worked out with 0 or a guess");
        result.Mrr.Should().Be(29m);
        result.Lek!.Mrr.Should().Be(2_000m);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-96.5)]
    public async Task Handle_RateThatCannotDivide_GivesNoEuroTotal(double storedRate)
    {
        await SeedBilledAsync("all", BillingInterval.Monthly, 2_000m, MonthStart(3));
        _db.ChangeTracker.Clear();
        StoreRate((decimal)storedRate, new DateOnly(2026, 12, 7));

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.EuroTotal.Should().BeNull();
        result.Lek!.Mrr.Should().Be(2_000m);
    }

    [Fact]
    public async Task Handle_StaleRate_StillConverts_AndSaysTheRateIsStale()
    {
        await SeedBilledAsync("all", BillingInterval.Monthly, 2_000m, MonthStart(3));
        _db.ChangeTracker.Clear();
        StoreRate(100m, new DateOnly(2026, 11, 20), isStale: true);

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.EuroTotal!.Mrr.Should().Be(20m);
        result.EuroTotal.RateIsStale.Should().BeTrue();
        result.EuroTotal.RateDate.Should().Be("2026-11-20");
    }

    [Fact]
    public async Task Handle_EuroTotalGrowth_ComparesBothMonthsAtTheSameRate()
    {
        // Last month: 50 euros. Now: the same 50 euros plus 5,000 lek that started this month.
        await SeedBilledAsync("eur", BillingInterval.Monthly, 50m, MonthStart(3));
        await SeedBilledAsync("all", BillingInterval.Monthly, 5_000m, MonthStart(0));
        _db.ChangeTracker.Clear();
        StoreRate(100m, new DateOnly(2026, 12, 7));

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.EuroTotal!.Mrr.Should().Be(100m);
        result.EuroTotal.MrrGrowthPercent.Should().Be(100.0, "50 euros became 100 at one rate");
        result.MrrGrowthPercent.Should().Be(0.0, "the euro subscriptions alone did not change");
        result.Lek!.MrrGrowthPercent.Should().BeNull("there was no lek MRR last month");
    }

    // ---- RUN8 Phase 7: one lek headline, the euro total underneath ----

    [Fact]
    public async Task Handle_LekHeadline_IsLekPlusTheEuroTotalConvertedOnce_FinancesExample()
    {
        await SeedBilledAsync("all", BillingInterval.Monthly, 2_000m, MonthStart(3));
        await SeedBilledAsync("eur", BillingInterval.Monthly, 22m, MonthStart(3));
        _db.ChangeTracker.Clear();
        StoreRate(89.40m, new DateOnly(2026, 12, 10));

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.EuroTotal!.LekTotalMrr.Should().Be(3_966.80m, "2,000 + round(22 x 89.40, 2) = 2,000 + 1,966.80");
        result.EuroTotal.Mrr.Should().Be(44.37m, "22 + round(2,000 / 89.40, 2) = 22 + 22.37");
        result.EuroTotal.Rate.Should().Be(89.40m);
        result.EuroTotal.RateDate.Should().Be("2026-12-10");
    }

    [Fact]
    public async Task Handle_LekHeadline_ConvertsTheEuroTotalOnce_NeverAddsConvertedParts()
    {
        // Three euro subscriptions of 0.01 at 50.5: converted one by one, each is 0.505 -> 0.51, together 1.53;
        // the euro total converted once is 0.03 x 50.5 = 1.515 -> 1.52. Plus the 100 lek.
        await SeedBilledAsync("eur", BillingInterval.Monthly, 0.01m, MonthStart(3));
        await SeedBilledAsync("eur", BillingInterval.Monthly, 0.01m, MonthStart(3));
        await SeedBilledAsync("eur", BillingInterval.Monthly, 0.01m, MonthStart(3));
        await SeedBilledAsync("all", BillingInterval.Monthly, 100m, MonthStart(3));
        _db.ChangeTracker.Clear();
        StoreRate(50.5m, new DateOnly(2026, 12, 10));

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.EuroTotal!.LekTotalMrr.Should().Be(101.52m);
    }

    [Fact]
    public async Task Handle_LekHeadline_MovesWithANewerRate_AndItsGrowthKeepsBothMonthsAtOneRate()
    {
        // Last month: 22 euros. Now: the same 22 euros plus 2,000 lek that started this month.
        await SeedBilledAsync("eur", BillingInterval.Monthly, 22m, MonthStart(3));
        await SeedBilledAsync("all", BillingInterval.Monthly, 2_000m, MonthStart(0));
        _db.ChangeTracker.Clear();
        StoreRate(89.40m, new DateOnly(2026, 12, 10));
        PlatformStatsResponse before = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        StoreRate(100m, new DateOnly(2026, 12, 11));
        PlatformStatsResponse after = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        before.EuroTotal!.LekTotalMrr.Should().Be(3_966.80m);
        // 1,966.80 lek last month became 3,966.80 at the same 89.40: +101.69%, shown to one place.
        before.EuroTotal.LekTotalMrrGrowthPercent.Should().Be(101.7);
        after.EuroTotal!.LekTotalMrr.Should().Be(4_200m, "today's headline follows the newest stored rate");
        after.EuroTotal.LekTotalMrrGrowthPercent.Should().Be(90.9, "2,200 became 4,200 at one rate");
        after.EuroTotal.RateDate.Should().Be("2026-12-11");
    }

    [Fact]
    public async Task Handle_SubscriptionInAnotherCurrency_IsInNoFigure_AndIsCountedAsUncounted()
    {
        await SeedBilledAsync("usd", BillingInterval.Monthly, 40m, MonthStart(3));
        await SeedBilledAsync("all", BillingInterval.Monthly, 2_000m, MonthStart(3));
        _db.ChangeTracker.Clear();
        StoreRate(100m, new DateOnly(2026, 12, 7));

        PlatformStatsResponse result = await CreateSut().Handle(new GetPlatformStatsQuery(), default);

        result.UncountedCurrencySubscriptions.Should().Be(1, "the dollar one; lek is counted now");
        result.Mrr.Should().Be(0m);
        result.Lek!.Mrr.Should().Be(2_000m);
        result.EuroTotal!.Mrr.Should().Be(20m);
    }

    private Studio SeedStudio(bool isActive, DateTime? trialExpiresAt = null)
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
}
