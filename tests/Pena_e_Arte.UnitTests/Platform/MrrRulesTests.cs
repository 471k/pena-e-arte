using FluentAssertions;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.UnitTests.Platform;

public class MrrRulesTests
{
    private static readonly DateTime Now = new(2026, 6, 20, 12, 0, 0, DateTimeKind.Utc);

    private static Plan PremiumPlan() =>
        new()
        {
            Name = "Premium",
            Prices =
            {
                new PlanPrice { Interval = BillingInterval.Monthly, Price = 79m },
                new PlanPrice { Interval = BillingInterval.Yearly, Price = 790m },
            },
        };

    private static DateTime EndOfMonth(int year, int month) =>
        MrrRules.EndOfMonth(new DateTime(year, month, 1, 0, 0, 0, DateTimeKind.Utc));

    [Fact]
    public void CreatedJan1_TrialEndsJan15_ActiveMonthly()
    {
        Plan plan = PremiumPlan();
        Subscription sub = new()
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = Now.AddDays(30),
        };
        SubscriptionRevenueInput input = new(sub, new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), null, true, null);

        MrrRules.MrrAt([input], EndOfMonth(2025, 12), Now).Should().Be(0m);
        MrrRules.MrrAt([input], EndOfMonth(2026, 1), Now).Should().Be(79m);
        MrrRules.MrrAt([input], Now, Now).Should().Be(79m);
    }

    [Fact]
    public void CreatedJan1_TrialEndsJan15_ActiveYearly_EveryCountedPointIsPrecise()
    {
        Plan plan = PremiumPlan();
        Subscription sub = new()
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = BillingInterval.Yearly,
            Status = SubscriptionStatus.Active,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = Now.AddDays(30),
        };
        SubscriptionRevenueInput input = new(sub, new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), null, true, null);

        decimal expected = 790m / 12m;
        MrrRules.MrrAt([input], EndOfMonth(2026, 1), Now).Should().Be(expected);
        MrrRules.MrrAt([input], Now, Now).Should().Be(expected);
    }

    [Fact]
    public void PaidOnTrialDay5_StartClampsToNow()
    {
        Plan plan = PremiumPlan();
        Subscription sub = new()
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            CreatedAt = new DateTime(2026, 6, 10, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = Now.AddDays(30),
        };
        SubscriptionRevenueInput input = new(sub, new DateTime(2026, 6, 24, 0, 0, 0, DateTimeKind.Utc), null, true, null);

        MrrRules.MrrAt([input], Now, Now).Should().Be(79m);
        MrrRules.MrrAt([input], EndOfMonth(2026, 5), Now).Should().Be(0m);
    }

    [Fact]
    public void AdminCancelled_UsesAuditTimestampNotCurrentPeriodEnd()
    {
        Plan plan = PremiumPlan();
        Subscription sub = new()
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Cancelled,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
        };
        DateTime adminCancelledAt = new(2026, 3, 10, 0, 0, 0, DateTimeKind.Utc);
        SubscriptionRevenueInput input = new(sub, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), adminCancelledAt, true, null);

        MrrRules.MrrAt([input], EndOfMonth(2026, 2), Now).Should().Be(79m);
        MrrRules.MrrAt([input], EndOfMonth(2026, 3), Now).Should().Be(0m);
        MrrRules.MrrAt([input], Now, Now).Should().Be(0m);
    }

    [Fact]
    public void StripeDeletedNoAuditRow_FallsBackToCurrentPeriodEnd()
    {
        Plan plan = PremiumPlan();
        Subscription sub = new()
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Cancelled,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = new DateTime(2026, 4, 5, 0, 0, 0, DateTimeKind.Utc),
        };
        SubscriptionRevenueInput input = new(sub, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), null, true, null);

        MrrRules.MrrAt([input], EndOfMonth(2026, 3), Now).Should().Be(79m);
        MrrRules.MrrAt([input], EndOfMonth(2026, 4), Now).Should().Be(0m);
    }

    [Fact]
    public void PastDueNow_PayingSinceJan_CountsInHistoryNotNow_AtRisk()
    {
        Plan plan = PremiumPlan();
        Subscription sub = new()
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.PastDue,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = Now.AddDays(-5),
        };
        SubscriptionRevenueInput input = new(sub, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), null, true, null);

        MrrRules.MrrAt([input], EndOfMonth(2026, 5), Now).Should().Be(79m);
        MrrRules.MrrAt([input], Now, Now).Should().Be(0m);
        MrrRules.AtRiskMrr([input]).Should().Be(79m);
    }

    [Fact]
    public void ActiveCancelAtPeriodEnd_StaysInMrr_AlsoScheduledChurn()
    {
        Plan plan = PremiumPlan();
        Subscription sub = new()
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            CancelAtPeriodEnd = true,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = Now.AddDays(10),
        };
        SubscriptionRevenueInput input = new(sub, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), null, true, null);

        MrrRules.MrrAt([input], Now, Now).Should().Be(79m);
        MrrRules.ScheduledChurnMrr([input]).Should().Be(79m);
    }

    [Fact]
    public void TrialingWithNullPlan_IsZeroEverywhere()
    {
        Subscription sub = new()
        {
            PlanId = null,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Trialing,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = Now.AddDays(10),
        };
        SubscriptionRevenueInput input = new(sub, new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), null, true, null);

        MrrRules.MrrAt([input], EndOfMonth(2026, 1), Now).Should().Be(0m);
        MrrRules.MrrAt([input], Now, Now).Should().Be(0m);
        MrrRules.AtRiskMrr([input]).Should().Be(0m);
        MrrRules.PayingStudios([input]).Should().Be(0);
    }

    [Fact]
    public void ActiveOnFreePlan_ZeroMrr_ExcludedFromPayingStudios()
    {
        Plan free = new() { Name = "Free", Prices = { new PlanPrice { Interval = BillingInterval.Monthly, Price = 0m } } };
        Subscription sub = new()
        {
            PlanId = free.Id,
            Plan = free,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = Now.AddDays(30),
        };
        SubscriptionRevenueInput input = new(sub, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), null, true, null);

        MrrRules.MrrAt([input], Now, Now).Should().Be(0m);
        MrrRules.PayingStudios([input]).Should().Be(0);
    }

    [Fact]
    public void SuspendedMay12_StillSuspended_CapsWindowAndReportsPaused()
    {
        Plan plan = PremiumPlan();
        Subscription sub = new()
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = Now.AddDays(10),
        };
        DateTime suspendedAt = new(2026, 5, 12, 0, 0, 0, DateTimeKind.Utc);
        SubscriptionRevenueInput input = new(sub, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), null, false, suspendedAt);

        MrrRules.MrrAt([input], EndOfMonth(2026, 4), Now).Should().Be(79m);
        MrrRules.MrrAt([input], EndOfMonth(2026, 5), Now).Should().Be(0m);
        MrrRules.MrrAt([input], Now, Now).Should().Be(0m);
        MrrRules.PausedMrr([input]).Should().Be(79m);
    }

    [Fact]
    public void SuspendedThenUnsuspended_CountsAgainNow_NoLongerPaused()
    {
        Plan plan = PremiumPlan();
        Subscription sub = new()
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = Now.AddDays(10),
        };
        SubscriptionRevenueInput input = new(sub, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), null, true, null);

        MrrRules.MrrAt([input], Now, Now).Should().Be(79m);
        MrrRules.PausedMrr([input]).Should().Be(0m);
    }

    // --- MonthlyEquivalent: billed-amount snapshot (Batch 2b) ---

    [Fact]
    public void BilledUnitAmountSet_SurvivesPlanPriceChange_SnapshotWins()
    {
        Plan plan = PremiumPlan();
        plan.Prices.Single(pp => pp.Interval == BillingInterval.Monthly).Price = 89m;
        Subscription sub = new()
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = BillingInterval.Monthly,
            BilledUnitAmount = 79m,
            BilledCurrency = "eur",
        };

        MrrRules.MonthlyEquivalent(sub).Should().Be(79m);
    }

    [Fact]
    public void BilledUnitAmountSet_Yearly_FullDecimalPrecision_NotRounded()
    {
        Subscription sub = new()
        {
            BillingInterval = BillingInterval.Yearly,
            BilledUnitAmount = 790m,
            BilledCurrency = "eur",
        };

        MrrRules.MonthlyEquivalent(sub).Should().Be(790m / 12m);
    }

    [Fact]
    public void BilledUnitAmountNull_FallsBackToPlanPrice()
    {
        Plan plan = PremiumPlan();
        plan.Prices.Single(pp => pp.Interval == BillingInterval.Monthly).Price = 49m;
        Subscription sub = new()
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = BillingInterval.Monthly,
            BilledUnitAmount = null,
        };

        MrrRules.MonthlyEquivalent(sub).Should().Be(49m);
    }

    [Fact]
    public void BilledUnitAmountSet_NoRecurringDiscount_FullAmountCounted()
    {
        Subscription sub = new()
        {
            BillingInterval = BillingInterval.Monthly,
            BilledUnitAmount = 79m,
            BilledCurrency = "eur",
            RecurringDiscountPercent = null,
        };

        MrrRules.MonthlyEquivalent(sub).Should().Be(79m);
    }

    [Fact]
    public void BilledCurrencyNotPlatformCurrency_ExcludedFromMrr()
    {
        Subscription sub = new()
        {
            BillingInterval = BillingInterval.Monthly,
            BilledUnitAmount = 79m,
            BilledCurrency = "usd",
        };

        MrrRules.MonthlyEquivalent(sub).Should().Be(0m);
    }

    [Fact]
    public void BilledQuantityNull_TreatedAsOne()
    {
        Subscription sub = new()
        {
            BillingInterval = BillingInterval.Monthly,
            BilledUnitAmount = 79m,
            BilledCurrency = "eur",
            BilledQuantity = null,
        };

        MrrRules.MonthlyEquivalent(sub).Should().Be(79m);
    }

    /// <summary>W5: a cash/transfer plan the owner cancelled stays Active with CancelAtPeriodEnd until its period end:
    /// it still counts in headline MRR and in scheduled churn. At the end the sweep moves it to Free (billed 0), so it
    /// counts nothing after.</summary>
    [Fact]
    public void W5_CancelledCashPlan_CountsUntilItsPeriodEnd_AndNothingAfterTheMoveToFree()
    {
        Plan plan = PremiumPlan();
        Subscription sub = new()
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            CancelAtPeriodEnd = true,
            StripeSubscriptionId = null,
            BilledUnitAmount = 79m,
            BilledQuantity = 1,
            BilledCurrency = MrrRules.PlatformCurrency,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = Now.AddDays(10),
        };
        SubscriptionRevenueInput input = new(sub, new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), null, true, null);

        MrrRules.MrrAt([input], Now, Now).Should().Be(79m);
        MrrRules.ScheduledChurnMrr([input]).Should().Be(79m);
        MrrRules.PayingStudios([input]).Should().Be(1);

        Plan free = new() { Name = "Free" };
        DateTime periodEnd = Now.AddDays(10);
        Pena_e_Arte.Application.Billing.FreePlanState.Apply(sub, free.Id, periodEnd, pokSubscriptionEnded: false);
        sub.Plan = free;

        MrrRules.MrrAt([input], periodEnd, periodEnd).Should().Be(0m);
        MrrRules.ScheduledChurnMrr([input]).Should().Be(0m);
        MrrRules.PayingStudios([input]).Should().Be(0);
    }

    // --- B9 (8 Dec 2026): MRR in lek ---

    private static Subscription Billed(
        string? currency, BillingInterval interval, decimal? billed,
        SubscriptionStatus status = SubscriptionStatus.Active, bool cancelAtPeriodEnd = false)
    {
        Plan plan = PremiumPlan();
        return new Subscription
        {
            PlanId = plan.Id,
            Plan = plan,
            BillingInterval = interval,
            Status = status,
            CancelAtPeriodEnd = cancelAtPeriodEnd,
            BilledUnitAmount = billed,
            BilledQuantity = 1,
            BilledCurrency = currency,
            CreatedAt = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            CurrentPeriodEnd = Now.AddDays(10),
        };
    }

    private static SubscriptionRevenueInput Input(Subscription subscription, bool studioIsActive = true) =>
        new(subscription, new DateTime(2026, 1, 15, 0, 0, 0, DateTimeKind.Utc), null, studioIsActive, null);

    [Fact]
    public void LekMonthly_CountsItsBilledAmountInLek_AndNothingInEuro()
    {
        Subscription sub = Billed("all", BillingInterval.Monthly, 2_000m);

        MrrRules.MonthlyEquivalent(sub, MrrCurrency.Lek).Should().Be(2_000m);
        MrrRules.MonthlyEquivalent(sub, MrrCurrency.Eur).Should().Be(0m);
        MrrRules.MonthlyEquivalent(sub).Should().Be(0m, "the ledger writers call this one: the ledger stays in euros");
    }

    [Fact]
    public void LekYearly_CountsATwelfthInLek()
    {
        Subscription sub = Billed("all", BillingInterval.Yearly, 30_000m);

        MrrRules.MonthlyEquivalent(sub, MrrCurrency.Lek).Should().Be(2_500m);
    }

    [Fact]
    public void Lek_UsesQuantityAndRecurringDiscount_LikeEuro()
    {
        Subscription sub = Billed("all", BillingInterval.Monthly, 2_000m);
        sub.BilledQuantity = 3;
        sub.RecurringDiscountPercent = 10m;

        MrrRules.MonthlyEquivalent(sub, MrrCurrency.Lek).Should().Be(5_400m);
    }

    [Fact]
    public void LekLaunchOffer_CountsTheBilledAmount_NeverAPlanListPrice()
    {
        // The plan's list price is 79 (euros). POK bills the offer price in lek; that is the MRR.
        Subscription sub = Billed("all", BillingInterval.Monthly, 1_450m);

        MrrRules.MonthlyEquivalent(sub, MrrCurrency.Lek).Should().Be(1_450m);
    }

    [Theory]
    [InlineData("all")]
    [InlineData("ALL")]
    [InlineData("All")]
    public void LekSnapshot_IsRecognisedInAnyLetterCase(string stored)
    {
        Subscription sub = Billed(stored, BillingInterval.Monthly, 2_000m);

        MrrRules.IsBilledInLek(sub).Should().BeTrue();
        MrrRules.MonthlyEquivalent(sub, MrrCurrency.Lek).Should().Be(2_000m);
        MrrRules.MonthlyEquivalent(sub).Should().Be(0m);
        MrrRules.IsBilledInUncountedCurrency(sub).Should().BeFalse();
    }

    [Fact]
    public void LekWithoutABilledAmount_CountsNothingInLek_ThereIsNoLekPriceList()
    {
        Subscription sub = Billed("all", BillingInterval.Monthly, billed: null);

        MrrRules.MonthlyEquivalent(sub, MrrCurrency.Lek).Should().Be(0m);
    }

    [Fact]
    public void EuroSubscription_ReadsTheSameThroughBothOverloads_AndNothingInLek()
    {
        Subscription snapshot = Billed("eur", BillingInterval.Yearly, 790m);
        Subscription preSnapshot = Billed(currency: null, BillingInterval.Monthly, billed: null); // PlanPrice fallback: 79

        MrrRules.MonthlyEquivalent(snapshot, MrrCurrency.Eur).Should().Be(790m / 12m).And.Be(MrrRules.MonthlyEquivalent(snapshot));
        MrrRules.MonthlyEquivalent(preSnapshot, MrrCurrency.Eur).Should().Be(79m).And.Be(MrrRules.MonthlyEquivalent(preSnapshot));
        MrrRules.MonthlyEquivalent(snapshot, MrrCurrency.Lek).Should().Be(0m);
        MrrRules.MonthlyEquivalent(preSnapshot, MrrCurrency.Lek).Should().Be(0m);
        MrrRules.IsBilledInUncountedCurrency(snapshot).Should().BeFalse();
        MrrRules.IsBilledInUncountedCurrency(preSnapshot).Should().BeFalse();
    }

    [Fact]
    public void AnotherCurrency_CountsInNeitherFigure_AndIsFlaggedUncounted()
    {
        Subscription sub = Billed("usd", BillingInterval.Monthly, 79m);

        MrrRules.MonthlyEquivalent(sub, MrrCurrency.Eur).Should().Be(0m);
        MrrRules.MonthlyEquivalent(sub, MrrCurrency.Lek).Should().Be(0m);
        MrrRules.IsBilledInUncountedCurrency(sub).Should().BeTrue();
    }

    [Fact]
    public void MixedCurrencies_EveryTotalIsPerCurrency_LekIsNeverAddedToEuro()
    {
        SubscriptionRevenueInput[] inputs =
        [
            Input(Billed("eur", BillingInterval.Monthly, 79m)),
            Input(Billed("all", BillingInterval.Monthly, 2_000m)),
            Input(Billed("all", BillingInterval.Yearly, 30_000m, cancelAtPeriodEnd: true)), // 2,500 a month, still counts
            Input(Billed("eur", BillingInterval.Monthly, 49m, status: SubscriptionStatus.PastDue)),
            Input(Billed("all", BillingInterval.Monthly, 5_000m, status: SubscriptionStatus.PastDue)),
            Input(Billed("eur", BillingInterval.Monthly, 29m), studioIsActive: false),
            Input(Billed("all", BillingInterval.Monthly, 9_000m), studioIsActive: false),
            Input(Billed("all", BillingInterval.Monthly, 0m)), // a zero row: no MRR, not a paying studio
        ];

        MrrRules.MrrAt(inputs, Now, Now).Should().Be(79m);
        MrrRules.MrrAt(inputs, Now, Now, MrrCurrency.Lek).Should().Be(4_500m);
        MrrRules.ScheduledChurnMrr(inputs).Should().Be(0m);
        MrrRules.ScheduledChurnMrr(inputs, MrrCurrency.Lek).Should().Be(2_500m);
        MrrRules.AtRiskMrr(inputs).Should().Be(49m);
        MrrRules.AtRiskMrr(inputs, MrrCurrency.Lek).Should().Be(5_000m);
        MrrRules.PausedMrr(inputs).Should().Be(29m);
        MrrRules.PausedMrr(inputs, MrrCurrency.Lek).Should().Be(9_000m);
        MrrRules.PayingStudios(inputs).Should().Be(1);
        MrrRules.PayingStudios(inputs, MrrCurrency.Lek).Should().Be(2);
    }

    [Fact]
    public void LekHistory_IsReconstructedFromTheSameBillingWindow_AsEuro()
    {
        SubscriptionRevenueInput input = Input(Billed("all", BillingInterval.Monthly, 2_000m)); // trial ended 15 Jan

        MrrRules.MrrAt([input], EndOfMonth(2025, 12), Now, MrrCurrency.Lek).Should().Be(0m);
        MrrRules.MrrAt([input], EndOfMonth(2026, 1), Now, MrrCurrency.Lek).Should().Be(2_000m);
        MrrRules.MrrAt([input], EndOfMonth(2026, 1), Now).Should().Be(0m);
    }
}
