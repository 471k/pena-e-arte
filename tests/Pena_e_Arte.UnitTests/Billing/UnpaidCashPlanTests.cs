using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Platform.Invoices;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing;

// CASH-PLANS: which plans count as unpaid, and which step is due when. The steps themselves run on MySQL
// (UnpaidCashPlanSweepTests).
public class UnpaidCashPlanTests
{
    // 20 Jan 2027 is winter time in Tirana (UTC+1).
    private static readonly DateTime Now = new(2027, 1, 20, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime End = new(2027, 1, 19, 22, 30, 0, DateTimeKind.Utc);

    private readonly FakeDbContext _db = FakeDbContext.Create();

    // ── Which plans ────────────────────────────────────────────────────────────

    public static TheoryData<string, Action<Subscription, Studio>, bool, bool> Plans => new()
    {
        { "paid by hand, the month over", (_, _) => { }, true, true },
        { "ends this very second", (s, _) => s.CurrentPeriodEnd = Now, true, true },
        { "ends in a second", (s, _) => s.CurrentPeriodEnd = Now.AddSeconds(1), false, false },
        { "overdue for sixty days", (s, _) => s.CurrentPeriodEnd = Now.AddDays(-60), true, true },
        { "excluded by the admin", (s, _) => s.DunningExcludedManually = true, true, false },
        { "cancelled by the owner", (s, _) => s.CancelAtPeriodEnd = true, false, false },
        { "on POK, or a card checkout open", (s, _) => s.PokSubscriptionId = "pok-1", false, false },
        { "Free", (s, _) => s.BilledUnitAmount = 0m, false, false },
        { "nothing billed yet", (s, _) => s.BilledUnitAmount = null, false, false },
        { "past due", (s, _) => s.Status = SubscriptionStatus.PastDue, false, false },
        { "a trial", (s, _) => s.Status = SubscriptionStatus.Trialing, false, false },
        { "ended", (s, _) => s.Status = SubscriptionStatus.Cancelled, false, false },
        { "the studio suspended", (_, studio) => studio.IsActive = false, false, false },
    };

    [Theory]
    [MemberData(nameof(Plans))]
    public async Task The_rule(string plan, Action<Subscription, Studio> change, bool unpaid, bool movesToFree)
    {
        await SeedAsync(change);

        (await _db.Subscriptions.WhereUnpaidCashPlan(_db, Now).AnyAsync()).Should().Be(unpaid, plan);
        (await _db.Subscriptions.WhereUnpaidCashPlanMovesToFree(_db, Now).AnyAsync()).Should().Be(movesToFree, plan);
        if (unpaid)
            UnpaidCashPlan.MayBeUnpaid(await _db.Subscriptions.SingleAsync(), Now).Should().BeTrue("the cheap check may never miss one");
    }

    [Theory]
    [InlineData(PokPeriodEndChargeStatus.Scheduled, false)]
    [InlineData(PokPeriodEndChargeStatus.Retrying, false)]
    [InlineData(PokPeriodEndChargeStatus.Stopped, true)]
    public async Task A_plan_kept_for_a_saved_card_charge_is_not_unpaid(PokPeriodEndChargeStatus status, bool unpaid)
    {
        Subscription subscription = await SeedAsync((_, _) => { });
        _db.PokPeriodEndCharges.Add(new PokPeriodEndCharge
        {
            SubscriptionId = subscription.Id,
            StudioId = subscription.StudioId,
            Status = status,
            DueAt = End,
        });
        await _db.SaveChangesAsync();

        (await _db.Subscriptions.WhereUnpaidCashPlan(_db, Now).AnyAsync()).Should().Be(unpaid);
    }

    // ── Three days before the end (CASH-MONTH-REMINDER) ────────────────────────

    public static TheoryData<string, Action<Subscription, Studio>, bool> PlansEndingSoon => new()
    {
        { "in three days and a minute", (s, _) => s.CurrentPeriodEnd = Now.AddDays(3).AddMinutes(1), false },
        { "in three days", (s, _) => s.CurrentPeriodEnd = Now.AddDays(3), true },
        { "in a second", (s, _) => s.CurrentPeriodEnd = Now.AddSeconds(1), true },
        { "this very second", (s, _) => s.CurrentPeriodEnd = Now, false },
        { "told about this end", (s, _) => s.CashEndsSoonFor = s.CurrentPeriodEnd, false },
        { "told about the end before", (s, _) => s.CashEndsSoonFor = s.CurrentPeriodEnd.AddMonths(-1), true },
        { "excluded by the admin", (s, _) => s.DunningExcludedManually = true, false },
        { "cancelled by the owner", (s, _) => s.CancelAtPeriodEnd = true, false },
        { "on POK, or a card checkout open", (s, _) => s.PokSubscriptionId = "pok-1", false },
        { "Free", (s, _) => s.BilledUnitAmount = 0m, false },
        { "a trial", (s, _) => s.Status = SubscriptionStatus.Trialing, false },
        { "the studio suspended", (_, studio) => studio.IsActive = false, false },
    };

    [Theory]
    [MemberData(nameof(PlansEndingSoon))]
    public async Task The_rule_before_the_end(string plan, Action<Subscription, Studio> change, bool told)
    {
        await SeedAsync((s, studio) =>
        {
            s.CurrentPeriodEnd = Now.AddDays(2);
            change(s, studio);
        });

        (await _db.Subscriptions.WhereCashPlanEndsSoon(_db, Now).AnyAsync()).Should().Be(told, plan);
    }

    // Somebody who pays weeks late gets a month that may end the day after. They aren't asked for money again at once.
    [Theory]
    [InlineData(1, 20, false)]
    [InlineData(6, 20, false)]
    [InlineData(7, 20, true)]
    [InlineData(28, 20, true)]
    [InlineData(1, 0, true)] // a row that is no payment (put on Free by hand)
    public async Task Nobody_who_has_just_paid_is_told_that_the_month_ends(int paidDaysAgo, int amount, bool told)
    {
        Subscription subscription = await SeedAsync((s, _) => s.CurrentPeriodEnd = Now.AddDays(2));
        AddPayment(subscription.Id, amount, paidDaysAgo);
        AddPayment(Guid.NewGuid(), 20, daysAgo: 1); // another studio's payment
        await _db.SaveChangesAsync();

        (await _db.Subscriptions.WhereCashPlanEndsSoon(_db, Now).AnyAsync()).Should().Be(told);
    }

    [Theory]
    // 08:17 on 26 March; summer time starts on the 28th, so 08:17 on the 29th is an hour earlier in UTC.
    [InlineData("2027-03-26T07:17:00Z", "2027-03-29T06:17:00Z")]
    // 08:17 on 29 October; summer time ends on the 31st.
    [InlineData("2027-10-29T06:17:00Z", "2027-11-01T07:17:00Z")]
    public async Task Three_days_are_days_in_Tirana_over_a_change_of_summer_time(string now, string lastEnd)
    {
        await SeedAsync((s, _) => s.CurrentPeriodEnd = Utc(lastEnd));
        (await _db.Subscriptions.WhereCashPlanEndsSoon(_db, Utc(now)).AnyAsync()).Should().BeTrue();
        (await _db.Subscriptions.WhereCashPlanEndsSoon(_db, Utc(now).AddMinutes(-1)).AnyAsync()).Should().BeFalse();
    }

    // ── Which step, when ───────────────────────────────────────────────────────

    [Theory]
    [InlineData(6, 59, UnpaidCashStep.None)]        // 07:59 in Tirana
    [InlineData(7, 0, UnpaidCashStep.FirstEmail)]   // 08:00
    [InlineData(18, 59, UnpaidCashStep.FirstEmail)] // 19:59
    [InlineData(19, 0, UnpaidCashStep.None)]        // 20:00
    [InlineData(23, 30, UnpaidCashStep.None)]
    public void Nothing_goes_out_at_night(int utcHour, int minute, UnpaidCashStep expected)
    {
        DateTime at = new(2027, 1, 20, utcHour, minute, 0, DateTimeKind.Utc);
        UnpaidCashPlan.StepDue(Row(), at).Should().Be(expected);
        UnpaidCashPlan.IsTimeToWrite(at).Should().Be(expected != UnpaidCashStep.None, "the email before the end keeps the same hours");
    }

    [Fact]
    public void The_steps_of_one_unpaid_month()
    {
        DateTime told = new(2027, 1, 20, 7, 17, 0, DateTimeKind.Utc); // 08:17 in Tirana
        Subscription row = Row(noticeFor: End, noticeAt: told);

        UnpaidCashPlan.StepDue(row, told.AddHours(1)).Should().Be(UnpaidCashStep.None);
        UnpaidCashPlan.StepDue(row, told.AddDays(3).AddMinutes(-1)).Should().Be(UnpaidCashStep.None);
        UnpaidCashPlan.StepDue(row, told.AddDays(3)).Should().Be(UnpaidCashStep.Reminder);

        row.CashReminderFor = End;
        UnpaidCashPlan.StepDue(row, told.AddDays(3).AddHours(1)).Should().Be(UnpaidCashStep.None);
        // The owner reads "keeps it until 27 January", so the 27th counts, up to the evening.
        UnpaidCashPlan.StepDue(row, told.AddDays(7)).Should().Be(UnpaidCashStep.None);
        UnpaidCashPlan.StepDue(row, new DateTime(2027, 1, 27, 17, 59, 0, DateTimeKind.Utc)).Should().Be(UnpaidCashStep.None);
        UnpaidCashPlan.StepDue(row, new DateTime(2027, 1, 27, 18, 0, 0, DateTimeKind.Utc)).Should().Be(UnpaidCashStep.MoveToFree);
        UnpaidCashPlan.StepDue(row, new DateTime(2027, 1, 27, 19, 17, 0, DateTimeKind.Utc)).Should().Be(UnpaidCashStep.None, "20:17 is night");
        UnpaidCashPlan.StepDue(row, new DateTime(2027, 1, 28, 7, 17, 0, DateTimeKind.Utc)).Should().Be(UnpaidCashStep.MoveToFree);
    }

    [Fact]
    public void An_email_sent_in_the_evening_still_gives_seven_full_days()
    {
        DateTime told = new(2027, 1, 20, 18, 17, 30, DateTimeKind.Utc); // 19:17:30 in Tirana
        Subscription row = Row(noticeFor: End, noticeAt: told, reminderFor: End);

        UnpaidCashPlan.StepDue(row, told.AddDays(7).AddSeconds(-5)).Should().Be(UnpaidCashStep.None);
        UnpaidCashPlan.StepDue(row, new DateTime(2027, 1, 28, 7, 17, 0, DateTimeKind.Utc)).Should().Be(UnpaidCashStep.MoveToFree);
    }

    [Theory]
    // Told at 08:17 on 25 March; summer time starts on the 28th. 08:17 on 1 April is an hour earlier in UTC.
    [InlineData("2027-03-25T07:17:00Z", "2027-04-01T06:17:00Z", "2027-04-01T16:59:00Z", "2027-04-01T17:00:00Z")]
    // Told at 08:17 on 28 October; summer time ends on the 31st.
    [InlineData("2027-10-28T06:17:00Z", "2027-11-04T07:17:00Z", "2027-11-04T17:59:00Z", "2027-11-04T18:00:00Z")]
    public void Seven_days_are_days_in_Tirana_over_a_change_of_summer_time(string told, string movesOn, string stillHas, string moves)
    {
        Subscription row = Row(end: Utc(told).AddHours(-9), noticeFor: Utc(told).AddHours(-9), noticeAt: Utc(told));
        row.CashReminderFor = row.CurrentPeriodEnd;

        UnpaidCashPlan.MovesToFreeOn(row, Utc(told).AddDays(1)).Should().Be(Utc(movesOn));
        UnpaidCashPlan.StepDue(row, Utc(stillHas)).Should().Be(UnpaidCashStep.None);
        UnpaidCashPlan.StepDue(row, Utc(moves)).Should().Be(UnpaidCashStep.MoveToFree);
    }

    [Fact]
    public void A_notice_for_an_earlier_month_means_nothing()
    {
        Subscription row = Row(noticeFor: End.AddDays(-31), noticeAt: End.AddDays(-30), reminderFor: End.AddDays(-31));

        UnpaidCashPlan.StepDue(row, Now).Should().Be(UnpaidCashStep.FirstEmail);
        UnpaidCashPlan.MovesToFreeOn(row, Now).Should().Be(Now.AddDays(7), "the days start when the owner is told");
    }

    [Fact]
    public void A_first_email_that_never_finished_is_started_again_after_an_hour()
    {
        DateTime started = Now.AddMinutes(-59);
        Subscription row = Row(noticeFor: End, reminderFor: started);
        UnpaidCashPlan.StepDue(row, Now).Should().Be(UnpaidCashStep.None, "another run may be sending it");
        UnpaidCashPlan.StepDue(row, started.AddHours(1)).Should().Be(UnpaidCashStep.FirstEmail);
    }

    [Fact]
    public void A_studio_that_could_not_be_moved_in_time_is_told_again_instead_of_losing_its_plan_at_once()
    {
        // Told on 20 January, then suspended until 5 February.
        Subscription row = Row(noticeFor: End, noticeAt: Now, reminderFor: End);
        DateTime back = new(2027, 2, 5, 9, 0, 0, DateTimeKind.Utc);

        UnpaidCashPlan.StepDue(row, back).Should().Be(UnpaidCashStep.FirstEmail);
        UnpaidCashPlan.MovesToFreeOn(row, back).Should().Be(back.AddDays(7));
    }

    // ── Helpers ────────────────────────────────────────────────────────────────

    private static DateTime Utc(string value) => DateTimeOffset.Parse(value, System.Globalization.CultureInfo.InvariantCulture).UtcDateTime;

    private static Subscription Row(
        DateTime? end = null, DateTime? noticeFor = null, DateTime? noticeAt = null, DateTime? reminderFor = null) => new()
        {
            Status = SubscriptionStatus.Active,
            BilledUnitAmount = 20m,
            CurrentPeriodEnd = end ?? End,
            CashNoticeFor = noticeFor,
            CashNoticeAt = noticeAt,
            CashReminderFor = reminderFor,
        };

    private void AddPayment(Guid subscriptionId, decimal amount, int daysAgo) => _db.SubscriptionRevenueEvents.Add(new SubscriptionRevenueEvent
    {
        SubscriptionId = subscriptionId,
        OccurredAt = Now.AddDays(-daysAgo),
        Type = RevenueEventType.New,
        MrrAfter = amount,
        Source = InvoiceItemsLoader.ManualActivationSource,
    });

    private async Task<Subscription> SeedAsync(Action<Subscription, Studio> change)
    {
        Studio studio = new() { Name = "Studio", Slug = "studio", IsActive = true };
        Subscription subscription = Row();
        subscription.StudioId = studio.Id;
        change(subscription, studio);
        _db.Studios.Add(studio);
        _db.Subscriptions.Add(subscription);
        await _db.SaveChangesAsync();
        return subscription;
    }
}
