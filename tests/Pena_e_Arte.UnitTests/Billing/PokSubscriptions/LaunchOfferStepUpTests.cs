using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ClearExtensions;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

/// <summary>
/// S5b: launch-offer subscribers move to the standard price, behind <c>LaunchOffer:StepUpEnabled</c>. The bed: Solo
/// monthly at the offer price EUR 4.40 through POK (period end 10 days after "now", 3 Dec 2026 12:00 UTC), the
/// standard row Solo monthly EUR 22, the offer ended a day ago.
/// </summary>
public class LaunchOfferStepUpTests
{
    private const string NewPokId = "poksub-stepup-0001";
    private readonly PokLifecycleTestBed _bed = new();
    private readonly MovableClock _clock = new(Now);
    private readonly ListLogger<RunLaunchOfferStepUpHandler> _logs = new();
    private PokSubscriptionPlan _offer = null!;

    private string StudioRef => _bed.Studio.Id.ToString();

    /// <summary>A renewal after the notice is a month old (13 Jan 2027), and a moment within a week of it. RUN16: also the
    /// renewal the bed's notice names (the period end, 13 Dec, one month on).</summary>
    private static DateTime LaterRenewal => UtcNow.AddDays(41);

    /// <summary>The notice the bed's first run sends: the move never happens at a renewal before this. RUN16: the later of
    /// the minimum notice and the start (Tirane) of the day the notice names, 13 January 2027.</summary>
    private static DateTime NotBefore => LaunchOfferStepUpRules.NotBefore(LaunchOfferStepUpRules.EarliestMove(UtcNow), LaterRenewal);

    private const string NoticeSubject = "Your TattooOS price changes on 13 January 2027";

    /// <param name="lek">RUN8 Phase 8: Solo monthly at the lek offer price, 400 ALL, stepping up to the lek standard row
    /// (2,000 ALL, "pokplan-solo-all-m", seeded by the bed).</param>
    private void Seed(Action<Subscription>? shape = null, bool onOffer = true, bool lek = false)
    {
        _offer = lek
            ? PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "ALL", 400m, "pokplan-solo-all-offer")
            : PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "EUR", 4.4m, "pokplan-solo-eur-offer");
        _offer.IsLaunchOffer = true;
        _bed.Db.PokSubscriptionPlans.Add(_offer);
        _bed.SeedBilled(s =>
        {
            if (onOffer)
            {
                s.PokSubscriptionPlanId = _offer.Id;
                s.BilledUnitAmount = _offer.Amount;
                if (lek) s.BilledCurrency = "all";
            }

            shape?.Invoke(s);
        });
        _bed.Pok.CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, true, Arg.Any<CancellationToken>())
            .Returns(_ => PokLifecycleTestBed.Info("active", cancelAtPeriodEnd: true, periodEnd: Row().CurrentPeriodEnd));
    }

    private ILaunchOfferStepUpSwitch Switch(bool on)
    {
        ILaunchOfferStepUpSwitch stepUp = Substitute.For<ILaunchOfferStepUpSwitch>();
        stepUp.Enabled.Returns(on);
        return stepUp;
    }

    private PokSubscriptionSync Sync(bool savedCard = false) =>
        new(_bed.Db, _bed.Access, _bed.Notifications, _clock, NullLogger<PokSubscriptionSync>.Instance, _bed.SavedCard(savedCard));

    /// <param name="savedCard">The saved-card charge. RUN16: by default on until a notice has been sent (the approved
    /// notice is sent only when it applies), then off, so the move takes the spec's "no" route unless a test says so.</param>
    private async Task<LaunchOfferStepUpRun?> RunAsync(bool on = true, bool? savedCard = null, ILaunchOffer? offer = null)
    {
        bool card = savedCard ?? !_bed.Db.LaunchOfferStepUps.AsNoTracking().Any(s => s.NoticeSentAt != null);
        LaunchOfferStepUpRun? run = await new RunLaunchOfferStepUpHandler(
                _bed.Db, Switch(on), offer ?? LaunchOfferTestData.EndingAt(UtcNow.AddDays(-1)), _bed.SavedCard(card),
                new PokCancellation(
                    _bed.Db, _bed.Pok, Sync(card), _bed.Notifications, TestPokCancellation.PokMode(),
                    NullLogger<PokCancellation>.Instance),
                _bed.Notifications, _clock, _logs)
            .Handle(new RunLaunchOfferStepUpCommand(), default);
        _bed.Db.ChangeTracker.Clear();
        return run;
    }

    /// <summary>The first run sends the notice; then the subscription renews into a period that ends a month later.</summary>
    private async Task NoticeThenNearTheLaterRenewalAsync()
    {
        await RunAsync();
        Shape(s => s.CurrentPeriodEnd = LaterRenewal);
        _clock.Now = new DateTimeOffset(LaterRenewal.AddDays(-5), TimeSpan.Zero);
    }

    private Subscription Row() => _bed.Db.Subscriptions.AsNoTracking().Single(s => s.StudioId == _bed.Studio.Id);

    private LaunchOfferStepUp StepUp() => _bed.Db.LaunchOfferStepUps.AsNoTracking().Single();

    private void Shape(Action<Subscription> shape)
    {
        Subscription row = _bed.Db.Subscriptions.Single(s => s.StudioId == _bed.Studio.Id);
        shape(row);
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();
    }

    private Task NoticeSent(int times = 1) =>
        _bed.Notifications.Received(times).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            Arg.Is<string>(s => s.StartsWith("Your TattooOS price changes on ", StringComparison.Ordinal)), Arg.Any<string>(),
            Arg.Any<CancellationToken>());

    private Task OfferSubscriptionNotTouched() =>
        _bed.Pok.DidNotReceive().CancelSubscriptionAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<bool>(), Arg.Any<CancellationToken>());

    // ── the switch and the offer's end ───────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Switched_off_it_does_nothing_at_all_and_logs_one_line()
    {
        Seed();

        LaunchOfferStepUpRun? run = await RunAsync(on: false);

        run.Should().BeNull();
        _bed.Db.LaunchOfferStepUps.Should().BeEmpty();
        _bed.Db.PokPeriodEndCharges.Should().BeEmpty();
        _bed.Notifications.ReceivedCalls().Should().BeEmpty();
        _bed.Pok.ReceivedCalls().Should().BeEmpty();
        _logs.Entries.Should().ContainSingle().Which.Level.Should().Be(LogLevel.Information);
    }

    [Fact]
    public async Task Without_an_offer_end_date_or_before_it_nothing_happens()
    {
        Seed();

        (await RunAsync(offer: LaunchOfferTestData.Off)).Should().BeNull();
        (await RunAsync(offer: LaunchOfferTestData.EndingAt(UtcNow.AddDays(1)))).Should().BeNull();

        _bed.Db.LaunchOfferStepUps.Should().BeEmpty();
        _bed.Notifications.ReceivedCalls().Should().BeEmpty();
    }

    // ── the notice ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task After_the_offer_an_offer_subscriber_gets_one_notice_with_the_stored_standard_price()
    {
        Seed();

        LaunchOfferStepUpRun? run = await RunAsync();

        run!.Notified.Should().Be(1);
        LaunchOfferStepUp row = StepUp();
        row.State.Should().Be(LaunchOfferStepUpState.Notified);
        row.NoticeSentAt.Should().Be(UtcNow);
        row.NotBefore.Should().Be(NotBefore);
        row.StandardAmount.Should().Be(22m);
        row.Currency.Should().Be("EUR");
        row.StandardPokSubscriptionPlanId.Should().Be(_bed.SoloEurMonthly.Id);
        row.OfferPokSubscriptionPlanId.Should().Be(_offer.Id);
        row.PokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId);
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            NoticeSubject,
            Arg.Is<string>(b => b.Contains(MoneyText.Format(22m, "EUR")) && b.Contains("Solo") && b.Contains("cancel")),
            Arg.Any<CancellationToken>());
        await OfferSubscriptionNotTouched();
    }

    // RUN16: counsel's signed 3.2, word for word, with the bed's figures (lek: 400 ALL offer, 2,000 ALL standard).
    [Fact]
    public async Task The_notice_is_counsels_approved_email_word_for_word()
    {
        Seed(lek: true);

        await RunAsync();

        string expected =
            $"Your launch-offer price for Solo, {MoneyText.Format(400m, "ALL")} a month, ends. From your renewal on 13 January 2027 " +
            $"the price is {MoneyText.Format(2000m, "ALL")} a month, charged to the card you use now. You don’t need to do anything " +
            "to keep your plan. To change plan or cancel before then, go to Settings → Billing; nothing is charged if you cancel " +
            "before 13 January 2027. This follows clause 6 of our Platform Terms.";
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail, NoticeSubject,
            Arg.Is<string>(b => b.Contains(expected, StringComparison.Ordinal)), Arg.Any<CancellationToken>());
    }

    // RUN16: the approved notice says the card is charged and nothing needs doing; without the saved-card charge that
    // would be false, and no other notice is approved: nothing is sent, nothing is recorded, the offer price stays.
    [Fact]
    public async Task Without_the_saved_card_charge_no_notice_is_sent_and_the_offer_price_stays()
    {
        Seed();

        LaunchOfferStepUpRun? run = await RunAsync(savedCard: false);

        run!.Notified.Should().Be(0);
        _bed.Db.LaunchOfferStepUps.Should().BeEmpty();
        _bed.Notifications.ReceivedCalls().Should().BeEmpty();
        await OfferSubscriptionNotTouched();
        Row().PokSubscriptionPlanId.Should().Be(_offer.Id);
        _logs.Entries.Should().Contain(e => e.Level == LogLevel.Warning && e.Message.Contains("saved-card charge does not apply"));
    }

    // RUN16: the notice names the renewal day; a renewal that lands before that day starts (Tirane) keeps the offer price.
    [Fact]
    public async Task A_renewal_before_the_day_the_notice_named_is_not_used()
    {
        Seed();
        await RunAsync();
        NotBefore.Should().Be(new DateTime(2027, 1, 12, 23, 0, 0, DateTimeKind.Utc), "13 January starts at 23:00 UTC the day before in Tirane");
        Shape(s => s.CurrentPeriodEnd = NotBefore.AddMinutes(-1));
        _clock.Now = new DateTimeOffset(NotBefore.AddDays(-2), TimeSpan.Zero);

        await RunAsync();

        StepUp().State.Should().Be(LaunchOfferStepUpState.Notified);
        await OfferSubscriptionNotTouched();
    }

    [Theory]
    [InlineData("2026-12-13T12:00:00Z", "Monthly", "2027-01-03T12:00:00Z", "2027-01-13T12:00:00Z")]
    [InlineData("2027-01-31T10:00:00Z", "Monthly", "2027-03-02T09:00:00Z", "2027-03-31T10:00:00Z")] // months from the 31st: no drift to the 28th
    [InlineData("2027-02-01T10:00:00Z", "Monthly", "2027-02-01T10:00:00Z", "2027-02-01T10:00:00Z")] // on the earliest instant: used
    [InlineData("2026-12-20T10:00:00Z", "Yearly", "2027-02-08T09:00:00Z", "2027-12-20T10:00:00Z")]
    public void The_renewal_the_notice_names_is_the_first_on_or_after_the_minimum_notice(
        string periodEndUtc, string interval, string earliestUtc, string expectedUtc)
    {
        static DateTime Utc(string v) => DateTime.Parse(v, null, System.Globalization.DateTimeStyles.AdjustToUniversal);

        LaunchOfferStepUpRules.RenewalOnOrAfter(Utc(periodEndUtc), Enum.Parse<BillingInterval>(interval), Utc(earliestUtc))
            .Should().Be(Utc(expectedUtc));
    }

    [Fact]
    public async Task Running_again_never_sends_a_second_notice_or_a_second_row()
    {
        Seed();

        await RunAsync();
        await RunAsync();
        _clock.Now = _clock.Now.AddDays(3);
        await RunAsync();

        _bed.Db.LaunchOfferStepUps.Count().Should().Be(1);
        await NoticeSent(1);
        StepUp().NoticeSentAt.Should().Be(UtcNow, "the month runs from the first notice");
    }

    [Fact]
    public async Task A_notice_that_failed_to_send_does_not_start_the_month_and_is_sent_next_run()
    {
        Seed();
        _bed.Notifications.SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Throws(new InvalidOperationException("smtp down"));

        await RunAsync();

        StepUp().State.Should().Be(LaunchOfferStepUpState.Pending);
        StepUp().NoticeSentAt.Should().BeNull();

        _bed.Notifications.ClearSubstitute();
        _clock.Now = _clock.Now.AddHours(1);
        await RunAsync();

        StepUp().State.Should().Be(LaunchOfferStepUpState.Notified);
        StepUp().NoticeSentAt.Should().Be(UtcNow.AddHours(1));
        StepUp().NotBefore.Should().Be(LaunchOfferStepUpRules.NotBefore(LaunchOfferStepUpRules.EarliestMove(UtcNow.AddHours(1)), LaterRenewal));
        _bed.Db.LaunchOfferStepUps.Count().Should().Be(1);
    }

    [Fact]
    public async Task A_studio_that_already_pays_the_standard_price_gets_no_notice_and_no_row()
    {
        Seed(onOffer: false);

        await RunAsync();

        _bed.Db.LaunchOfferStepUps.Should().BeEmpty();
        _bed.Notifications.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task A_studio_that_cancelled_gets_no_notice()
    {
        Seed(s => s.CancelAtPeriodEnd = true);

        await RunAsync();

        _bed.Db.LaunchOfferStepUps.Should().BeEmpty();
        await NoticeSent(0);
    }

    // ── the timing rule ──────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_notice_less_than_a_month_before_the_renewal_delays_the_move_to_a_later_renewal_and_is_not_skipped()
    {
        Seed();
        await RunAsync(); // notice on 3 Dec; the renewal on 13 Dec is less than a month later

        _clock.Now = new DateTimeOffset(UtcNow.AddDays(8), TimeSpan.Zero);
        LaunchOfferStepUpRun? early = await RunAsync();

        early!.Scheduled.Should().Be(0);
        StepUp().State.Should().Be(LaunchOfferStepUpState.Notified, "still waiting, not skipped");
        await OfferSubscriptionNotTouched();
        Row().CancelAtPeriodEnd.Should().BeFalse("the offer price renews once more");

        // POK renewed the offer subscription at the offer price; the next renewal is after the notice's month.
        Shape(s => s.CurrentPeriodEnd = LaterRenewal);
        _clock.Now = new DateTimeOffset(LaterRenewal.AddDays(-5), TimeSpan.Zero);
        LaunchOfferStepUpRun? later = await RunAsync();

        later!.Scheduled.Should().Be(1);
        StepUp().State.Should().Be(LaunchOfferStepUpState.Scheduled);
        StepUp().DueAt.Should().Be(LaterRenewal);
        await NoticeSent(1);
    }

    // RUN16: "a renewal one minute before the notice is a month old" became A_renewal_before_the_day_the_notice_named_is_not_used
    // (NotBefore is now the later of the month and the named day); the month itself: the theories below.

    [Fact]
    public async Task Nothing_is_scheduled_more_than_a_week_before_the_renewal()
    {
        Seed();
        await RunAsync();
        Shape(s => s.CurrentPeriodEnd = LaterRenewal);
        _clock.Now = new DateTimeOffset(LaterRenewal.AddDays(-(LaunchOfferStepUpRules.ScheduleAheadDays + 1)), TimeSpan.Zero);

        await RunAsync();

        StepUp().State.Should().Be(LaunchOfferStepUpState.Notified);
        await OfferSubscriptionNotTouched();
    }

    // RUN8 S5B-30: the later of one calendar month in Tirane and 30 whole days (Terms §6, "at least 30 days").
    [Theory]
    [InlineData("2026-12-03T12:00:00Z", "2027-01-03T12:00:00Z")] // same day and local time next month (CET): 31 days
    [InlineData("2027-03-15T10:00:00Z", "2027-04-15T09:00:00Z")] // 11:00 CET, then 11:00 CEST (31 days)
    [InlineData("2026-12-31T23:30:00Z", "2027-01-31T23:30:00Z")] // 1 Jan 00:30 in Tirane, so 1 Feb 00:30 there
    // Finance's done-when (10 Dec), notices at 10:00 Tirane (09:00 UTC in winter):
    [InlineData("2027-02-01T09:00:00Z", "2027-03-03T09:00:00Z")] // 1 Feb → 3 Mar 10:00, not 1 Mar (28 days)
    [InlineData("2027-01-31T09:00:00Z", "2027-03-02T09:00:00Z")] // 31 Jan → 2 Mar, not 1 Mar (29 days)
    [InlineData("2027-01-08T09:00:00Z", "2027-02-08T09:00:00Z")] // 8 Jan → 8 Feb: the calendar month is longer
    // Across the spring change (28 Mar 2027): 28 Feb 10:00 CET + 30 × 24 h = 30 Mar 09:00 UTC (11:00 CEST).
    [InlineData("2027-02-28T09:00:00Z", "2027-03-30T09:00:00Z")]
    public void The_minimum_notice_is_the_later_of_one_calendar_month_in_Tirane_and_30_days(string noticeUtc, string expectedUtc)
    {
        DateTime notice = DateTime.Parse(noticeUtc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        DateTime expected = DateTime.Parse(expectedUtc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);

        LaunchOfferStepUpRules.EarliestMove(notice).Should().Be(expected);
        LaunchOfferStepUpRules.EarliestMove(notice).Should().BeOnOrAfter(notice.AddDays(30));
    }

    [Fact]
    public void Every_notice_in_a_year_gets_at_least_30_days_and_at_least_a_calendar_month()
    {
        // Every hour of 2027 (both clock changes, every month end): never under 30 × 24 hours.
        for (DateTime notice = new(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc); notice.Year == 2027; notice = notice.AddHours(1))
            LaunchOfferStepUpRules.EarliestMove(notice).Should().BeOnOrAfter(notice.AddDays(30));
    }

    // ── the move (saved-card route off: the spec's "no" route) ───────────────────────────────────────────────

    [Fact]
    public async Task Near_the_renewal_the_offer_subscription_ends_at_its_period_end_with_the_same_plan_pending()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();

        await RunAsync();

        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, true, Arg.Any<CancellationToken>());
        Subscription row = Row();
        row.CancelAtPeriodEnd.Should().BeTrue();
        row.PlanId.Should().Be(PokPlanCatalog.SoloPlanId, "the paid period runs to its end");
        row.PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        row.PendingBillingInterval.Should().Be(BillingInterval.Monthly);
        _bed.Db.PokPeriodEndCharges.Should().BeEmpty("the saved-card route is off");
        _bed.Db.AuditLogEntries.AsNoTracking().Should().ContainSingle(a => a.Action == AuditActions.SubscriptionLaunchOfferStepUpScheduled);
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.ScheduledChargeSubject("Solo (monthly)", LaterRenewal,
                new PokChargeNotice(PokPeriodEndChargeKind.StepUp, 22m, "EUR", false)),
            Arg.Is<string>(b => b.Contains(MoneyText.Format(22m, "EUR")) && b.Contains("Free plan")),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task At_the_renewal_without_the_saved_card_the_studio_moves_to_Free_and_confirms_the_standard_price()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();
        await RunAsync();

        _clock.Now = new DateTimeOffset(LaterRenewal.AddMinutes(5), TimeSpan.Zero);
        await Sync().ApplyAsync(_bed.Studio.Id, PokLifecycleTestBed.Info("canceled", cycles: 2, periodEnd: LaterRenewal),
            new PokSyncSource("PokEvent"), default);
        _bed.Db.ChangeTracker.Clear();

        Subscription row = Row();
        row.PlanId.Should().Be(_bed.FreePlanId, "never kept on the offer price");
        row.PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId, "Billing offers Confirm with your card");
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PlanReadySubject("Solo (monthly)"), Arg.Any<string>(), Arg.Any<CancellationToken>());

        _clock.Now = new DateTimeOffset(LaterRenewal.AddDays(2), TimeSpan.Zero);
        await RunAsync();
        StepUp().State.Should().Be(LaunchOfferStepUpState.FellBack);
    }

    [Fact]
    public async Task A_studio_that_later_confirms_the_standard_price_is_recorded_as_moved()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();
        await RunAsync();
        Shape(s =>
        {
            s.PokSubscriptionId = "poksub-confirmed";
            s.PokSubscriptionPlanId = _bed.SoloEurMonthly.Id;
            s.BilledUnitAmount = 22m;
            s.CancelAtPeriodEnd = false;
            s.PendingPlanId = null;
        });

        await RunAsync();

        StepUp().State.Should().Be(LaunchOfferStepUpState.Moved);
        StepUp().Outcome.Should().Be("ConfirmedWithCard");
    }

    [Fact]
    public async Task Scheduling_twice_ends_the_offer_subscription_once()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();

        await RunAsync(savedCard: true);
        await RunAsync(savedCard: true);

        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, true, Arg.Any<CancellationToken>());
        _bed.Db.PokPeriodEndCharges.Count().Should().Be(1, "one charge for one period");
    }

    // ── never moved ──────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_studio_that_cancels_after_the_notice_is_never_moved()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();
        Shape(s => s.CancelAtPeriodEnd = true);

        await RunAsync(savedCard: true);

        StepUp().State.Should().Be(LaunchOfferStepUpState.Skipped);
        await OfferSubscriptionNotTouched();
        _bed.Db.PokPeriodEndCharges.Should().BeEmpty();
    }

    [Fact]
    public async Task A_past_due_studio_is_not_moved_while_its_payment_fails_it_waits()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();
        Shape(s => s.Status = SubscriptionStatus.PastDue);

        await RunAsync(savedCard: true);

        StepUp().State.Should().Be(LaunchOfferStepUpState.Notified);
        await OfferSubscriptionNotTouched();
        _bed.Db.PokPeriodEndCharges.Should().BeEmpty();
    }

    [Fact]
    public async Task A_studio_that_left_the_offer_price_after_the_notice_is_never_moved()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();
        Shape(s => { s.PokSubscriptionPlanId = _bed.SoloEurMonthly.Id; s.BilledUnitAmount = 22m; });

        await RunAsync(savedCard: true);

        StepUp().State.Should().Be(LaunchOfferStepUpState.Skipped);
        await OfferSubscriptionNotTouched();
        _bed.Db.PokPeriodEndCharges.Should().BeEmpty();
    }

    [Fact]
    public async Task A_standard_price_changed_since_the_notice_is_never_scheduled()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();
        PokSubscriptionPlan standard = _bed.Db.PokSubscriptionPlans.Single(p => p.Id == _bed.SoloEurMonthly.Id);
        standard.Amount = 25m;
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();

        await RunAsync(savedCard: true);

        StepUp().State.Should().Be(LaunchOfferStepUpState.Notified);
        await OfferSubscriptionNotTouched();
    }

    // ── the move with the saved card ─────────────────────────────────────────────────────────────────────────

    private PokPeriodEndCharger Charger() => new(
        _bed.Db, _bed.Pok, Sync(savedCard: true), LaunchOfferTestData.EndingAt(UtcNow.AddDays(-1)), _bed.Notifications, _clock,
        NullLogger<PokPeriodEndCharger>.Instance);

    private async Task AtTheRenewalWithTheSavedCardAsync(PokSavedCardOutcome outcome, bool lek = false)
    {
        Seed(lek: lek);
        await NoticeThenNearTheLaterRenewalAsync();
        await RunAsync(savedCard: true);
        _clock.Now = new DateTimeOffset(LaterRenewal.AddMinutes(2), TimeSpan.Zero);
        _bed.PokSays(PokLifecycleTestBed.Info("canceled", cycles: 2, periodEnd: LaterRenewal));
        _bed.Pok.CreateSubscriptionAsync(Merchant, lek ? "pokplan-solo-all-m" : "pokplan-solo-eur-m", StudioRef, Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub(NewPokId, "pending"));
        _bed.Pok.ConfirmWithSavedCardAsync(Merchant, NewPokId, PokLifecycleTestBed.PokId, StudioRef, Arg.Any<CancellationToken>())
            .Returns(new PokSavedCardResult(outcome, outcome == PokSavedCardOutcome.Charged
                ? PokLifecycleTestBed.Info("active", cycles: 1, periodEnd: LaterRenewal.AddMonths(1), id: NewPokId)
                : null));
        _bed.Pok.GetSubscriptionAsync(Merchant, NewPokId, Arg.Any<CancellationToken>()).Returns(PokSub(NewPokId, "pending"));
        await Charger().RunDueAsync(default);
        _bed.Db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task With_the_saved_card_route_on_the_standard_price_is_charged_at_the_renewal_and_the_move_is_recorded()
    {
        await AtTheRenewalWithTheSavedCardAsync(PokSavedCardOutcome.Charged);

        PokPeriodEndCharge charge = _bed.Db.PokPeriodEndCharges.AsNoTracking().Single();
        charge.Kind.Should().Be(PokPeriodEndChargeKind.StepUp);
        charge.Amount.Should().Be(22m);
        charge.Status.Should().Be(PokPeriodEndChargeStatus.Completed);
        Subscription row = Row();
        row.PokSubscriptionPlanId.Should().Be(_bed.SoloEurMonthly.Id);
        row.BilledUnitAmount.Should().Be(22m, "the standard price, from the stored plan row");
        row.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        StepUp().State.Should().Be(LaunchOfferStepUpState.Moved);
        StepUp().Outcome.Should().Be("SavedCard");
        await _bed.Pok.Received(1).ConfirmWithSavedCardAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // ── RUN8 Phase 8: the step-up in the revenue ledger (MRR2 remainder) ──────────────────────────────────────

    private List<SubscriptionRevenueEvent> Ledger() => _bed.Db.SubscriptionRevenueEvents.AsNoTracking()
        .OrderBy(e => e.OccurredAt).ThenBy(e => e.CreatedAt).ToList();

    [Fact]
    public async Task A_lek_step_up_on_the_saved_card_is_one_Expansion_in_lek_400_to_2000_when_the_standard_price_is_charged()
    {
        await AtTheRenewalWithTheSavedCardAsync(PokSavedCardOutcome.Charged, lek: true);

        Row().BilledUnitAmount.Should().Be(2_000m);
        Ledger().Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Type = RevenueEventType.Expansion,
            Currency = "all",
            PreviousCurrency = (string?)null,
            MrrBefore = 400m,
            MrrAfter = 2_000m,
        }, "the studio kept its plan until the charge, so this is an upgrade, never Churn + New");
    }

    [Fact]
    public async Task A_euro_step_up_on_the_saved_card_is_unchanged_one_Expansion_in_euros()
    {
        await AtTheRenewalWithTheSavedCardAsync(PokSavedCardOutcome.Charged);

        Ledger().Should().ContainSingle().Which.Should().BeEquivalentTo(new
        {
            Type = RevenueEventType.Expansion,
            Currency = "eur",
            MrrBefore = 4.4m,
            MrrAfter = 22m,
        });
    }

    [Fact]
    public async Task A_lek_step_up_by_Confirm_with_your_card_is_Churn_at_the_renewal_then_Reactivation_when_confirmed()
    {
        Seed(lek: true);
        await NoticeThenNearTheLaterRenewalAsync();
        await RunAsync();
        _clock.Now = new DateTimeOffset(LaterRenewal.AddMinutes(5), TimeSpan.Zero);
        await Sync().ApplyAsync(_bed.Studio.Id, PokLifecycleTestBed.Info("canceled", cycles: 2, periodEnd: LaterRenewal),
            new PokSyncSource("PokEvent"), default);
        _bed.Db.ChangeTracker.Clear();
        Row().PlanId.Should().Be(_bed.FreePlanId, "between the renewal and the confirmation the studio pays nothing");

        // The owner confirms the standard price with the card: the checkout stores the new POK subscription, which POK
        // then reports active after the first charge.
        PokSubscriptionPlan standardAll = _bed.Db.PokSubscriptionPlans.AsNoTracking().Single(p => p.PokPlanId == "pokplan-solo-all-m");
        Shape(s =>
        {
            s.PokSubscriptionId = "poksub-confirmed";
            s.PokSubscriptionPlanId = standardAll.Id;
            s.PokMerchantId = Merchant;
        });
        _clock.Now = new DateTimeOffset(LaterRenewal.AddDays(1), TimeSpan.Zero);
        await Sync().ApplyAsync(_bed.Studio.Id,
            PokLifecycleTestBed.Info("active", cycles: 1, periodEnd: LaterRenewal.AddDays(1).AddMonths(1), id: "poksub-confirmed"),
            new PokSyncSource("PokEvent"), default);
        _bed.Db.ChangeTracker.Clear();

        Row().BilledUnitAmount.Should().Be(2_000m);
        // RUN11: both rows carry the sync's clock, so the ledger reads in the order things happened.
        List<SubscriptionRevenueEvent> ledger = Ledger();
        ledger.Select(e => e.Type).Should().Equal(RevenueEventType.Churn, RevenueEventType.Reactivation);
        ledger[1].OccurredAt.Should().Be(LaterRenewal.AddDays(1));
        ledger.Single(e => e.Type == RevenueEventType.Churn).Should().BeEquivalentTo(
            new { Currency = "all", MrrBefore = 400m, MrrAfter = 0m });
        ledger.Single(e => e.Type == RevenueEventType.Reactivation).Should().BeEquivalentTo(
            new { Currency = "all", MrrBefore = 0m, MrrAfter = 2_000m });
    }

    [Fact]
    public async Task When_the_saved_card_cannot_be_charged_the_plan_is_kept_through_the_retries_then_Free_with_the_standard_price_to_confirm()
    {
        await AtTheRenewalWithTheSavedCardAsync(PokSavedCardOutcome.Declined);

        // #596 (a)/(b): kept (access as past due) while the card is tried on days 1, 3 and 7.
        Row().PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        Row().Status.Should().Be(SubscriptionStatus.Active);
        Row().PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        StepUp().State.Should().Be(LaunchOfferStepUpState.Scheduled, "still being charged");
        DateTime failedAt = _bed.Db.PokPeriodEndCharges.AsNoTracking().Single().FailedAt!.Value;

        _clock.Now = new DateTimeOffset(failedAt.AddDays(2), TimeSpan.Zero);
        await RunAsync(savedCard: true);
        StepUp().State.Should().Be(LaunchOfferStepUpState.Scheduled, "the step-up job leaves it to the charge");

        foreach (int day in PokPeriodEndCharger.RetryDays)
        {
            _clock.Now = new DateTimeOffset(failedAt.AddDays(day), TimeSpan.Zero);
            await Charger().RunDueAsync(default);
            _bed.Db.ChangeTracker.Clear();
        }

        Subscription row = Row();
        row.PlanId.Should().Be(_bed.FreePlanId, "never kept on the offer price for ever");
        row.PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId, "never silently without a plan to confirm");
        StepUp().State.Should().Be(LaunchOfferStepUpState.FellBack);
        StepUp().Outcome.Should().Be("RetriesFailed");
        await _bed.Pok.Received(4).ConfirmWithSavedCardAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        // One per declined charge: the renewal's (next try day 1), day 1's (day 3), day 3's (day 7), day 7's (Free).
        await _bed.Notifications.Received(4).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PeriodEndChargeFailedSubject("Solo (monthly)"), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // ── #596 (e): the database fails after POK accepted the end ──────────────────────────────────────────────

    /// <summary>The save that would record POK's period-end flag (the sync's, after POK accepted) fails once.</summary>
    private void TheSaveAfterPokAcceptsFails() =>
        _bed.SaveFault.FailWhen = context => context.ChangeTracker.Entries<Subscription>()
            .Any(e => e.State == EntityState.Modified && e.Entity.CancelAtPeriodEnd);

    private Task NoEmailWithSubject(string subject) =>
        _bed.Notifications.DidNotReceive().SendEmailAsync(Arg.Any<string>(), subject, Arg.Any<string>(), Arg.Any<CancellationToken>());

    [Fact]
    public async Task A_database_failure_after_POK_accepted_sends_no_email_and_logs_the_studio_and_subscription()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();
        Guid subscriptionId = Row().Id;
        TheSaveAfterPokAcceptsFails();
        _bed.Notifications.ClearReceivedCalls();

        LaunchOfferStepUpRun? run = await RunAsync();

        run!.Scheduled.Should().Be(0);
        _bed.SaveFault.Failed.Should().Be(1);
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, true, Arg.Any<CancellationToken>());
        _bed.Notifications.ReceivedCalls().Should().BeEmpty("neither the Free email nor any other");
        Row().CancelAtPeriodEnd.Should().BeFalse("the save failed");
        StepUp().State.Should().Be(LaunchOfferStepUpState.Notified);
        StepUp().EndRequestedAt.Should().NotBeNull("the request was marked before POK was asked");
        string error = _logs.Messages(LogLevel.Error).Should().ContainSingle().Subject;
        error.Should().Contain(_bed.Studio.Id.ToString()).And.Contain(subscriptionId.ToString()).And.Contain("no email sent");
        error.Should().NotContain(PokLifecycleTestBed.OwnerEmail);
    }

    [Fact]
    public async Task After_that_failure_POKs_event_stores_the_step_up_and_sends_its_email_not_a_cancellation()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();
        TheSaveAfterPokAcceptsFails();
        await RunAsync();
        _bed.Notifications.ClearReceivedCalls();

        // POK's "cancellation scheduled" event (or the hourly reconciliation) brings the flag.
        await Sync().ApplyAsync(_bed.Studio.Id,
            PokLifecycleTestBed.Info("active", cycles: 1, cancelAtPeriodEnd: true, periodEnd: LaterRenewal),
            new PokSyncSource("PokEvent"), default);
        _bed.Db.ChangeTracker.Clear();

        Row().CancelAtPeriodEnd.Should().BeTrue();
        Row().PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId, "the step-up's change, not the owner's cancellation");
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.ScheduledChargeSubject("Solo (monthly)", LaterRenewal,
                new PokChargeNotice(PokPeriodEndChargeKind.StepUp, 22m, "EUR", false)),
            Arg.Any<string>(), Arg.Any<CancellationToken>());
        await NoEmailWithSubject(PokBillingEmails.CancellationScheduledSubject("Solo", LaterRenewal, _bed.Studio.Timezone));

        // The next run finishes the step-up without asking POK again.
        await RunAsync();
        StepUp().State.Should().Be(LaunchOfferStepUpState.Scheduled);
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, true, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task After_that_failure_the_period_end_sends_confirm_with_your_card_never_the_Free_email()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();
        TheSaveAfterPokAcceptsFails();
        await RunAsync();
        _bed.Notifications.ClearReceivedCalls();

        _clock.Now = new DateTimeOffset(LaterRenewal.AddMinutes(5), TimeSpan.Zero);
        await Sync().ApplyAsync(_bed.Studio.Id, PokLifecycleTestBed.Info("canceled", cycles: 2, periodEnd: LaterRenewal),
            new PokSyncSource("PokEvent"), default);
        _bed.Db.ChangeTracker.Clear();

        Row().PlanId.Should().Be(_bed.FreePlanId);
        Row().PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PlanReadySubject("Solo (monthly)"), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await NoEmailWithSubject(PokBillingEmails.NowOnFreeSubject);
    }

    [Fact]
    public async Task When_only_the_step_ups_own_record_fails_the_next_run_finishes_it_with_one_call_and_one_email()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();
        _bed.SaveFault.FailWhen = context => context.ChangeTracker.Entries<LaunchOfferStepUp>()
            .Any(e => e.State == EntityState.Modified && e.Entity.State == LaunchOfferStepUpState.Scheduled);
        _bed.Notifications.ClearReceivedCalls();

        await RunAsync(savedCard: true);

        _bed.SaveFault.Failed.Should().Be(1);
        StepUp().State.Should().Be(LaunchOfferStepUpState.Notified);
        Row().CancelAtPeriodEnd.Should().BeTrue("the sync's change was committed before");
        _logs.Messages(LogLevel.Error).Should().ContainSingle().Which.Should().Contain(_bed.Studio.Id.ToString());

        await RunAsync(savedCard: true);

        StepUp().State.Should().Be(LaunchOfferStepUpState.Scheduled);
        _bed.Db.PokPeriodEndCharges.Count().Should().Be(1);
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, true, Arg.Any<CancellationToken>());
        await _bed.Notifications.Received(1).SendEmailAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task When_POK_refuses_the_end_the_request_mark_is_cleared_so_a_later_cancellation_is_the_owners()
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();
        _bed.Pok.CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, true, Arg.Any<CancellationToken>())
            .Throws(new PokSubscriptionRequestRejectedException(409, null));

        await RunAsync();

        StepUp().State.Should().Be(LaunchOfferStepUpState.Notified);
        StepUp().EndRequestedAt.Should().BeNull();
        _logs.Messages(LogLevel.Error).Should().BeEmpty();
    }
}
