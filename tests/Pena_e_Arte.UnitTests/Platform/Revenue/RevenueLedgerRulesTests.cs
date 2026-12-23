using FluentAssertions;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.UnitTests.Platform.Revenue;

public class RevenueLedgerRulesTests
{
    private static readonly Guid SubA = Guid.NewGuid();
    private static readonly Guid SubB = Guid.NewGuid();

    private static DateTime Utc(int year, int month, int day) => new(year, month, day, 12, 0, 0, DateTimeKind.Utc);

    private static SubscriptionRevenueEvent Event(
        Guid subscriptionId, RevenueEventType type, DateTime at, decimal before, decimal after) =>
        new()
        {
            SubscriptionId = subscriptionId,
            StudioId = Guid.NewGuid(),
            OccurredAt = at,
            Type = type,
            MrrBefore = before,
            MrrAfter = after,
            Source = "test",
            StripeEventId = Guid.NewGuid().ToString(),
        };

    [Fact]
    public void MrrAt_LatestEventIsChurn_ContributesNothing()
    {
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.New, Utc(2026, 2, 1), 0m, 49m),
            Event(SubA, RevenueEventType.Churn, Utc(2026, 3, 11), 49m, 0m),
        ];

        RevenueLedgerRules.MrrAt(events, Utc(2026, 3, 31)).Should().Be(0m);
        RevenueLedgerRules.MrrAt(events, Utc(2026, 3, 1)).Should().Be(49m); // before the churn
    }

    [Fact]
    public void MrrAt_LatestEventIsPaused_ExcludedEvenThoughMrrAfterIsPositive()
    {
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.New, Utc(2026, 2, 1), 0m, 59m),
            Event(SubA, RevenueEventType.Paused, Utc(2026, 5, 12), 59m, 59m),
        ];

        RevenueLedgerRules.MrrAt(events, Utc(2026, 5, 31)).Should().Be(0m);
    }

    [Fact]
    public void MrrAt_LatestEventIsResumed_IncludedUsingMrrAfter()
    {
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.New, Utc(2026, 2, 1), 0m, 59m),
            Event(SubA, RevenueEventType.Paused, Utc(2026, 5, 12), 59m, 59m),
            Event(SubA, RevenueEventType.Resumed, Utc(2026, 6, 3), 59m, 59m),
        ];

        RevenueLedgerRules.MrrAt(events, Utc(2026, 5, 31)).Should().Be(0m);
        RevenueLedgerRules.MrrAt(events, Utc(2026, 6, 30)).Should().Be(59m);
    }

    [Fact]
    public void MrrAt_PastDueExcludedRecoveredIncluded()
    {
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.New, Utc(2026, 2, 1), 0m, 59m),
            Event(SubA, RevenueEventType.PastDue, Utc(2026, 7, 5), 59m, 59m),
            Event(SubA, RevenueEventType.Recovered, Utc(2026, 7, 9), 59m, 59m),
        ];

        RevenueLedgerRules.MrrAt(events, Utc(2026, 7, 7)).Should().Be(0m);   // at-risk in between
        RevenueLedgerRules.MrrAt(events, Utc(2026, 7, 31)).Should().Be(59m);
    }

    [Fact]
    public void MrrAt_SameOccurredAt_TiebrokenByInsertionOrderNotId()
    {
        DateTime at = Utc(2026, 3, 1);
        SubscriptionRevenueEvent first = Event(SubA, RevenueEventType.New, at, 0m, 49m);
        SubscriptionRevenueEvent second = Event(SubA, RevenueEventType.Expansion, at, 49m, 79m);
        // CreatedAt is init-only, so build the later one with an explicit later timestamp.
        SubscriptionRevenueEvent later = new()
        {
            SubscriptionId = second.SubscriptionId,
            StudioId = second.StudioId,
            OccurredAt = at,
            Type = second.Type,
            MrrBefore = second.MrrBefore,
            MrrAfter = second.MrrAfter,
            Source = "test",
            StripeEventId = "later",
            CreatedAt = first.CreatedAt.AddSeconds(1),
        };

        RevenueLedgerRules.MrrAt([later, first], at).Should().Be(79m);
        RevenueLedgerRules.MrrAt([first, later], at).Should().Be(79m);
    }

    [Fact]
    public void MrrAt_SumsAcrossSubscriptions()
    {
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.New, Utc(2026, 2, 1), 0m, 59m),
            Event(SubB, RevenueEventType.New, Utc(2026, 2, 5), 0m, 29m),
            Event(SubB, RevenueEventType.Churn, Utc(2026, 4, 1), 29m, 0m),
        ];

        RevenueLedgerRules.MrrAt(events, Utc(2026, 3, 31)).Should().Be(88m);
        RevenueLedgerRules.MrrAt(events, Utc(2026, 4, 30)).Should().Be(59m);
    }

    [Fact]
    public void MovementsFor_OneOfEachMovementType_SignsAndNetAreCorrect()
    {
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.New, Utc(2026, 3, 2), 0m, 59m),
            Event(SubA, RevenueEventType.Expansion, Utc(2026, 3, 10), 59m, 79m),
            Event(SubB, RevenueEventType.Reactivation, Utc(2026, 3, 12), 0m, 30m),
            Event(SubB, RevenueEventType.Contraction, Utc(2026, 3, 20), 79m, 69m),
            Event(SubA, RevenueEventType.Churn, Utc(2026, 3, 25), 49.17m, 0m),
        ];

        MrrMovementTotals totals = RevenueLedgerRules.MovementsFor(events);

        totals.New.Should().Be(59m);
        totals.Expansion.Should().Be(20m);
        totals.Reactivation.Should().Be(30m);
        totals.Contraction.Should().Be(-10m);
        totals.Churn.Should().Be(-49.17m);
        totals.Net.Should().Be(59m + 20m + 30m - 10m - 49.17m);
    }

    [Fact]
    public void MovementsFor_StateOnlyEvents_AreExcluded()
    {
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.Paused, Utc(2026, 5, 12), 59m, 59m),
            Event(SubA, RevenueEventType.Resumed, Utc(2026, 5, 20), 59m, 59m),
            Event(SubA, RevenueEventType.PastDue, Utc(2026, 5, 21), 59m, 59m),
            Event(SubA, RevenueEventType.Recovered, Utc(2026, 5, 22), 59m, 59m),
        ];

        MrrMovementTotals totals = RevenueLedgerRules.MovementsFor(events);

        totals.Should().Be(new MrrMovementTotals(0m, 0m, 0m, 0m, 0m, 0m, 0m));
    }

    [Fact]
    public void GrowthMonthlyFebToMay_MatchesSpecWorkedExample()
    {
        // Growth monthly 59 from 1 Feb; upgrade to Premium 79 on 10 Mar; scheduled downgrade
        // back to Growth lands 10 May.
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.New, Utc(2026, 2, 1), 0m, 59m),
            Event(SubA, RevenueEventType.Expansion, Utc(2026, 3, 10), 59m, 79m),
            Event(SubA, RevenueEventType.Contraction, Utc(2026, 5, 10), 79m, 59m),
        ];

        RevenueLedgerRules.MrrAt(events, MrrRules.EndOfMonth(new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc))).Should().Be(59m);
        RevenueLedgerRules.MrrAt(events, MrrRules.EndOfMonth(new DateTime(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc))).Should().Be(79m);
        RevenueLedgerRules.MrrAt(events, MrrRules.EndOfMonth(new DateTime(2026, 4, 1, 0, 0, 0, DateTimeKind.Utc))).Should().Be(79m);
        RevenueLedgerRules.MrrAt(events, MrrRules.EndOfMonth(new DateTime(2026, 5, 1, 0, 0, 0, DateTimeKind.Utc))).Should().Be(59m);

        RevenueLedgerRules.MovementsFor(events.Where(e => e.OccurredAt.Month == 3)).Expansion.Should().Be(20m);
        RevenueLedgerRules.MovementsFor(events.Where(e => e.OccurredAt.Month == 5)).Contraction.Should().Be(-20m);
        RevenueLedgerRules.MovementsFor(events.Where(e => e.OccurredAt.Month == 4)).Net.Should().Be(0m);
    }

    [Fact]
    public void LedgerMrrAtNow_EqualsMrrRulesMrrAtNow_ToTheCent()
    {
        DateTime now = DateTime.UtcNow;
        DateTime signedUp = now.AddMonths(-5);

        static Subscription Sub(SubscriptionStatus status, BillingInterval interval, decimal billed) => new()
        {
            StudioId = Guid.NewGuid(),
            PlanId = Guid.NewGuid(),
            Status = status,
            BillingInterval = interval,
            BilledUnitAmount = billed,
            BilledQuantity = 1,
            BilledCurrency = "eur",
            CreatedAt = DateTime.UtcNow.AddMonths(-5),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
        };

        Subscription activeMonthly = Sub(SubscriptionStatus.Active, BillingInterval.Monthly, 59m);
        Subscription activeYearly = Sub(SubscriptionStatus.Active, BillingInterval.Yearly, 590m);       // 49.1666...
        // W9-COL: was a 33% recurring discount on 79 (the discount is out of the model); the same odd-cents amount.
        Subscription activeOddCents = Sub(SubscriptionStatus.Active, BillingInterval.Monthly, 52.93m);
        Subscription pastDue = Sub(SubscriptionStatus.PastDue, BillingInterval.Monthly, 79m);
        Subscription suspended = Sub(SubscriptionStatus.Active, BillingInterval.Monthly, 29m);
        Subscription cancelled = Sub(SubscriptionStatus.Cancelled, BillingInterval.Monthly, 49m);
        Subscription free = Sub(SubscriptionStatus.Active, BillingInterval.Monthly, 0m);

        List<SubscriptionRevenueInput> inputs =
        [
            new(activeMonthly, signedUp, null, true, null),
            new(activeYearly, signedUp, null, true, null),
            new(activeOddCents, signedUp, null, true, null),
            new(pastDue, signedUp, null, true, null),
            new(suspended, signedUp, null, false, now.AddDays(-9)),
            new(cancelled, signedUp, now.AddDays(-20), true, null),
            new(free, signedUp, null, true, null),
        ];

        // A fully up-to-date ledger: each subscription's history ends in the state MrrRules sees.
        SubscriptionRevenueEvent Row(Subscription s, RevenueEventType type, decimal before, decimal after, int daysAgo) =>
            new()
            {
                SubscriptionId = s.Id,
                StudioId = s.StudioId,
                OccurredAt = now.AddDays(-daysAgo),
                Type = type,
                MrrBefore = before,
                MrrAfter = after,
                Source = "test",
                StripeEventId = Guid.NewGuid().ToString(),
            };

        List<SubscriptionRevenueEvent> events =
        [
            Row(activeMonthly, RevenueEventType.New, 0m, MrrRules.MonthlyEquivalent(activeMonthly), 100),
            Row(activeYearly, RevenueEventType.New, 0m, MrrRules.MonthlyEquivalent(activeYearly), 90),
            Row(activeOddCents, RevenueEventType.New, 0m, MrrRules.MonthlyEquivalent(activeOddCents), 80),
            Row(pastDue, RevenueEventType.New, 0m, MrrRules.MonthlyEquivalent(pastDue), 70),
            Row(pastDue, RevenueEventType.PastDue, MrrRules.MonthlyEquivalent(pastDue), MrrRules.MonthlyEquivalent(pastDue), 5),
            Row(suspended, RevenueEventType.New, 0m, MrrRules.MonthlyEquivalent(suspended), 60),
            Row(suspended, RevenueEventType.Paused, MrrRules.MonthlyEquivalent(suspended), MrrRules.MonthlyEquivalent(suspended), 9),
            Row(cancelled, RevenueEventType.New, 0m, MrrRules.MonthlyEquivalent(cancelled), 50),
            Row(cancelled, RevenueEventType.Churn, MrrRules.MonthlyEquivalent(cancelled), 0m, 20),
        ];

        decimal fromRules = MrrRules.MrrAt(inputs, now, now);
        decimal fromLedger = RevenueLedgerRules.MrrAt(events, now);

        fromLedger.Should().Be(fromRules);
        fromRules.Should().BeGreaterThan(0m); // guard against a vacuous 0 == 0
    }

    [Fact]
    public void MovementsFor_TheSameTransitionRecordedTwiceWithinSeconds_CountsOnce()
    {
        // Two handlers acting on one real transition at the same instant (e.g. checkout finalize and
        // its webhook both writing New; observed with real Stripe webhooks writing two Recovered).
        DateTime at = Utc(2026, 3, 2);
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.New, at, 0m, 59m),
            Event(SubA, RevenueEventType.New, at.AddSeconds(2), 0m, 59m),
            Event(SubA, RevenueEventType.Churn, Utc(2026, 3, 20), 49m, 0m),
            Event(SubA, RevenueEventType.Churn, Utc(2026, 3, 20).AddSeconds(1), 49m, 0m),
        ];

        MrrMovementTotals totals = RevenueLedgerRules.MovementsFor(events);

        totals.New.Should().Be(59m);
        totals.Churn.Should().Be(-49m);
    }

    // PB8: the writer uses the same rule for one pair, in both directions (the row saved second can carry the
    // earlier time).
    [Theory]
    [InlineData(2, true)]
    [InlineData(-2, true)]
    [InlineData(60, true)]
    [InlineData(61, false)]
    [InlineData(-61, false)]
    public void IsSameMovement_SameTypeAndAmounts_WithinSixtySecondsEitherWay(int secondsAfterTheStoredRow, bool expected)
    {
        DateTime stored = Utc(2026, 3, 20);
        SubscriptionRevenueEvent row = Event(SubA, RevenueEventType.Churn, stored.AddSeconds(secondsAfterTheStoredRow), 49m, 0m);

        RevenueLedgerRules.IsSameMovement(new LedgerMovement(RevenueEventType.Churn, 49m, 0m, "eur", null, stored), LedgerMovement.Of(row)).Should().Be(expected);
    }

    [Fact]
    public void IsSameMovement_ARecordedPayment_IsNeverARepeat()
    {
        // Two months of a cash plan recorded one after the other: the same amounts, seconds apart, and two tax invoices.
        DateTime stored = Utc(2026, 3, 20);
        LedgerMovement first = new(RevenueEventType.Expansion, 49m, 49m, "eur", null, stored, ManualPaymentMethod.Cash);
        LedgerMovement second = first with { OccurredAt = stored.AddSeconds(20) };

        RevenueLedgerRules.IsSameMovement(first, second).Should().BeFalse();
        RevenueLedgerRules.IsSameMovement(first, second with { PaymentMethod = null })
            .Should().BeTrue("a row without a payment that follows it is still a repeat");
    }

    [Fact]
    public void TheNextMonthOfACashPlan_AtTheSamePrice_MovesNoFigure()
    {
        // CASH-PLANS: the payment has its row (its tax invoice is made from it), and no figure may change because of it.
        SubscriptionRevenueEvent started = Event(SubA, RevenueEventType.New, Utc(2026, 2, 1), 0m, 49m);
        SubscriptionRevenueEvent other = Event(SubB, RevenueEventType.New, Utc(2026, 3, 5), 0m, 59m);
        SubscriptionRevenueEvent nextMonth = Event(SubA, RevenueEventType.Expansion, Utc(2026, 3, 1), 49m, 49m);
        nextMonth.PaymentMethod = ManualPaymentMethod.Cash;
        DateTime end = Utc(2026, 3, 31);

        RevenueLedgerRules.MovementsFor([other, nextMonth]).Should().Be(RevenueLedgerRules.MovementsFor([other]));
        RevenueLedgerRules.MovementsInEuro([other, nextMonth], 100m).Should().Be(RevenueLedgerRules.MovementsInEuro([other], 100m));
        RevenueLedgerRules.MrrAt([started, other, nextMonth], end).Should().Be(RevenueLedgerRules.MrrAt([started, other], end));
        RevenueLedgerRules.BillingSubscriptionsAt([started, other, nextMonth], end)
            .Should().BeEquivalentTo(RevenueLedgerRules.BillingSubscriptionsAt([started, other], end));
    }

    [Fact]
    public void IsSameMovement_AnotherTypeOrAmount_IsNot()
    {
        DateTime stored = Utc(2026, 3, 20);
        SubscriptionRevenueEvent row = Event(SubA, RevenueEventType.Churn, stored.AddSeconds(1), 49m, 0m);

        RevenueLedgerRules.IsSameMovement(new LedgerMovement(RevenueEventType.Contraction, 49m, 0m, "eur", null, stored), LedgerMovement.Of(row)).Should().BeFalse();
        RevenueLedgerRules.IsSameMovement(new LedgerMovement(RevenueEventType.Churn, 59m, 0m, "eur", null, stored), LedgerMovement.Of(row)).Should().BeFalse();
        RevenueLedgerRules.IsSameMovement(new LedgerMovement(RevenueEventType.Churn, 49m, 10m, "eur", null, stored), LedgerMovement.Of(row)).Should().BeFalse();
    }

    [Fact]
    public void MovementsFor_SimilarRowsThatAreNotTheSameTransition_AreAllCounted()
    {
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.New, Utc(2026, 3, 2), 0m, 59m),
            Event(SubB, RevenueEventType.New, Utc(2026, 3, 2), 0m, 59m),                          // other subscription
            Event(SubA, RevenueEventType.New, Utc(2026, 3, 2).AddMinutes(5), 0m, 59m),            // minutes later
            Event(SubA, RevenueEventType.New, Utc(2026, 3, 2).AddSeconds(3), 0m, 79m),            // different amount
        ];

        RevenueLedgerRules.MovementsFor(events).New.Should().Be(59m + 59m + 59m + 79m);
    }

    // ── MRR2 (11 Dec 2026): a row has a currency ─────────────────────────

    private static SubscriptionRevenueEvent Lek(Guid subscriptionId, RevenueEventType type, DateTime at, decimal before, decimal after)
    {
        SubscriptionRevenueEvent e = Event(subscriptionId, type, at, before, after);
        e.Currency = "all";
        return e;
    }

    private static SubscriptionRevenueEvent Switch(
        Guid subscriptionId, DateTime at, decimal before, string from, decimal after, string to)
    {
        SubscriptionRevenueEvent e = Event(subscriptionId, RevenueEventType.CurrencyChange, at, before, after);
        e.PreviousCurrency = from;
        e.Currency = to;
        return e;
    }

    [Fact]
    public void MrrAt_CountsEachCurrencyApart()
    {
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.New, Utc(2026, 2, 1), 0m, 49m),
            Lek(SubB, RevenueEventType.New, Utc(2026, 2, 1), 0m, 4_000m),
        ];

        RevenueLedgerRules.MrrAt(events, Utc(2026, 3, 31)).Should().Be(49m);
        RevenueLedgerRules.MrrAt(events, Utc(2026, 3, 31), MrrCurrency.Lek).Should().Be(4_000m);
    }

    [Fact]
    public void ACurrencyChange_MovesTheSubscription_AndEachMonthsNetMatchesItsMrr()
    {
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.New, Utc(2026, 2, 1), 0m, 49m),
            Switch(SubA, Utc(2026, 3, 10), 49m, "eur", 4_000m, "all"),
            Switch(SubA, Utc(2026, 4, 10), 4_000m, "all", 59m, "eur"),
        ];

        foreach (MrrCurrency currency in new[] { MrrCurrency.Eur, MrrCurrency.Lek })
        {
            decimal mrr = 0m;
            for (int month = 2; month <= 4; month++)
            {
                mrr += RevenueLedgerRules.MovementsFor(events.Where(e => e.OccurredAt.Month == month), currency).Net;
                RevenueLedgerRules.MrrAt(events, Utc(2026, month, 28), currency).Should().Be(mrr, $"{currency}, month {month}");
            }
        }

        RevenueLedgerRules.MrrAt(events, Utc(2026, 3, 28)).Should().Be(0m);
        RevenueLedgerRules.MrrAt(events, Utc(2026, 3, 28), MrrCurrency.Lek).Should().Be(4_000m);
        MrrMovementTotals march = RevenueLedgerRules.MovementsFor(events.Where(e => e.OccurredAt.Month == 3));
        march.CurrencyChange.Should().Be(-49m);
        march.Churn.Should().Be(0m);
        RevenueLedgerRules.BillingSubscriptionsAt(events, Utc(2026, 3, 28)).Should().Equal(SubA);
    }

    [Fact]
    public void MovementsInEuro_ConvertsLek_AndReadsACurrencyChangeByItsWorth()
    {
        List<SubscriptionRevenueEvent> events =
        [
            Event(SubA, RevenueEventType.New, Utc(2026, 3, 1), 0m, 10m),
            Lek(SubB, RevenueEventType.Churn, Utc(2026, 3, 1), 4_000m, 0m),
            Switch(Guid.NewGuid(), Utc(2026, 3, 2), 49m, "eur", 5_000m, "all"),
            Switch(Guid.NewGuid(), Utc(2026, 3, 2), 5_000m, "all", 45m, "eur"),
        ];

        MrrMovementTotals totals = RevenueLedgerRules.MovementsInEuro(events, lekPerEuro: 100m);

        totals.Should().Be(new MrrMovementTotals(
            New: 10m, Expansion: 1m, Reactivation: 0m, Contraction: -5m, Churn: -40m, CurrencyChange: 0m, Net: -34m));
    }

    [Fact]
    public void FirstEventAt_IsPerCurrency_AndACurrencyChangeBelongsToBoth()
    {
        List<SubscriptionRevenueEvent> events = [Event(SubA, RevenueEventType.New, Utc(2026, 2, 1), 0m, 49m)];
        RevenueLedgerRules.FirstEventAt(events, MrrCurrency.Eur).Should().Be(Utc(2026, 2, 1));
        RevenueLedgerRules.FirstEventAt(events, MrrCurrency.Lek).Should().BeNull();

        events.Add(Switch(SubA, Utc(2026, 3, 10), 49m, "eur", 4_000m, "all"));
        RevenueLedgerRules.FirstEventAt(events, MrrCurrency.Eur).Should().Be(Utc(2026, 2, 1));
        RevenueLedgerRules.FirstEventAt(events, MrrCurrency.Lek).Should().Be(Utc(2026, 3, 10));
    }

    [Fact]
    public void TheSameNumbersInAnotherCurrency_AreNotTheSameMovement()
    {
        DateTime at = Utc(2026, 3, 20);
        SubscriptionRevenueEvent euro = Event(SubA, RevenueEventType.Churn, at, 49m, 0m);
        SubscriptionRevenueEvent lek = Lek(SubA, RevenueEventType.Churn, at.AddSeconds(1), 49m, 0m);

        RevenueLedgerRules.IsSameMovement(LedgerMovement.Of(euro), LedgerMovement.Of(lek)).Should().BeFalse();
        RevenueLedgerRules.MovementsFor([euro, lek]).Churn.Should().Be(-49m);
        RevenueLedgerRules.MovementsFor([euro, lek], MrrCurrency.Lek).Churn.Should().Be(-49m);
    }
}
