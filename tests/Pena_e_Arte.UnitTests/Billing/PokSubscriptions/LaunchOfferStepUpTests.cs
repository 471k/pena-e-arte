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

    /// <summary>The notice the bed's first run sends: the move never happens at a renewal before this.</summary>
    private static DateTime NotBefore => LaunchOfferStepUpRules.EarliestMove(UtcNow);

    /// <summary>A renewal after the notice is a month old (13 Jan 2027), and a moment within a week of it.</summary>
    private static DateTime LaterRenewal => UtcNow.AddDays(41);

    private void Seed(Action<Subscription>? shape = null, bool onOffer = true)
    {
        _offer = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "EUR", 4.4m, "pokplan-solo-eur-offer");
        _offer.IsLaunchOffer = true;
        _bed.Db.PokSubscriptionPlans.Add(_offer);
        _bed.SeedBilled(s =>
        {
            if (onOffer)
            {
                s.PokSubscriptionPlanId = _offer.Id;
                s.BilledUnitAmount = 4.4m;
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

    private async Task<LaunchOfferStepUpRun?> RunAsync(bool on = true, bool savedCard = false, ILaunchOffer? offer = null)
    {
        LaunchOfferStepUpRun? run = await new RunLaunchOfferStepUpHandler(
                _bed.Db, Switch(on), offer ?? LaunchOfferTestData.EndingAt(UtcNow.AddDays(-1)), _bed.SavedCard(savedCard),
                new PokCancellation(
                    _bed.Db, _bed.Pok, Sync(savedCard), _bed.Notifications, TestPokCancellation.PokMode(),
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
            PokBillingEmails.LaunchOfferStepUpNoticeSubject, Arg.Any<string>(), Arg.Any<CancellationToken>());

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
            PokBillingEmails.LaunchOfferStepUpNoticeSubject,
            Arg.Is<string>(b => b.Contains(MoneyText.Format(22m, "EUR")) && b.Contains("Solo") && b.Contains("cancel")),
            Arg.Any<CancellationToken>());
        await OfferSubscriptionNotTouched();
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
        StepUp().NotBefore.Should().Be(LaunchOfferStepUpRules.EarliestMove(UtcNow.AddHours(1)));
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

    [Fact]
    public async Task A_renewal_one_minute_before_the_notice_is_a_month_old_is_not_used()
    {
        Seed();
        await RunAsync();
        Shape(s => s.CurrentPeriodEnd = NotBefore.AddMinutes(-1));
        _clock.Now = new DateTimeOffset(NotBefore.AddDays(-2), TimeSpan.Zero);

        await RunAsync();

        StepUp().State.Should().Be(LaunchOfferStepUpState.Notified);
        await OfferSubscriptionNotTouched();
    }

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

    [Theory]
    [InlineData("2026-12-03T12:00:00Z", "2027-01-03T12:00:00Z")] // same day and local time next month (CET)
    [InlineData("2027-01-31T10:00:00Z", "2027-03-01T10:00:00Z")] // no 31 February: the 1st of the month after
    [InlineData("2027-03-15T10:00:00Z", "2027-04-15T09:00:00Z")] // 11:00 CET, then 11:00 CEST
    [InlineData("2026-12-31T23:30:00Z", "2027-01-31T23:30:00Z")] // 1 Jan 00:30 in Tirane, so 1 Feb 00:30 there
    public void The_minimum_notice_is_one_calendar_month_in_Tirane(string noticeUtc, string expectedUtc)
    {
        DateTime notice = DateTime.Parse(noticeUtc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);
        DateTime expected = DateTime.Parse(expectedUtc, null, System.Globalization.DateTimeStyles.AdjustToUniversal);

        LaunchOfferStepUpRules.EarliestMove(notice).Should().Be(expected);
        LaunchOfferStepUpRules.EarliestMove(notice).Should().BeOnOrAfter(notice.AddDays(28));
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

    private async Task AtTheRenewalWithTheSavedCardAsync(PokSavedCardOutcome outcome)
    {
        Seed();
        await NoticeThenNearTheLaterRenewalAsync();
        await RunAsync(savedCard: true);
        _clock.Now = new DateTimeOffset(LaterRenewal.AddMinutes(2), TimeSpan.Zero);
        _bed.PokSays(PokLifecycleTestBed.Info("canceled", cycles: 2, periodEnd: LaterRenewal));
        _bed.Pok.CreateSubscriptionAsync(Merchant, "pokplan-solo-eur-m", StudioRef, Arg.Any<int>(), Arg.Any<CancellationToken>())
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

    [Fact]
    public async Task When_the_saved_card_cannot_be_charged_the_studio_is_on_Free_with_the_standard_price_to_confirm()
    {
        await AtTheRenewalWithTheSavedCardAsync(PokSavedCardOutcome.Declined);

        Subscription row = Row();
        row.PlanId.Should().Be(_bed.FreePlanId, "never kept on the offer price for ever");
        row.PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId, "never silently without a plan to confirm");
        StepUp().State.Should().Be(LaunchOfferStepUpState.FellBack);
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PeriodEndChargeFailedSubject("Solo (monthly)"), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }
}
