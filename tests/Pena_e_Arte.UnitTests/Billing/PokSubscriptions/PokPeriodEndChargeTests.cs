using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Application.Platform.Queries;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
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
/// S4-auto: a downgrade paid with the saved card at the period end, behind
/// <c>PokSubscriptions:SavedCardPlanChangeEnabled</c>. The bed: Solo yearly EUR 220 through POK, period end 10 days
/// after "now", scheduling Solo monthly EUR 22. Every path ends in one charge or none, and anything but "active" leaves
/// the studio on Free with "Confirm with your card" and an email.
/// </summary>
public class PokPeriodEndChargeTests
{
    private const string NewPokId = "poksub-periodend-0001";
    private const string MonthlyPokPlan = "pokplan-solo-eur-m";
    private readonly PokLifecycleTestBed _bed = new();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _owner = Substitute.For<ICurrentUser>();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly MovableClock _clock = new(Now);
    private readonly ListLogger<RunPokPeriodEndChargesHandler> _logs = new();
    private readonly ListLogger<PokPeriodEndCharger> _chargerLogs = new();

    public PokPeriodEndChargeTests() => _owner.UserId.Returns(_ownerId);

    private string StudioRef => _bed.Studio.Id.ToString();
    private DateTime PeriodEnd => UtcNow.AddDays(10);

    private void Seed()
    {
        _bed.SeedBilled(yearly: true);
        _tenant.StudioId.Returns(_bed.Studio.Id);
        _bed.Pok.CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, true, Arg.Any<CancellationToken>())
            .Returns(PokLifecycleTestBed.Info("active", cancelAtPeriodEnd: true));
        _bed.Pok.CreateSubscriptionAsync(Merchant, MonthlyPokPlan, Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub(NewPokId, "pending"));
    }

    private Task<PokPlanChangeQuoteResponse> Quote(bool switchOn = true) =>
        new GetPokPlanChangeQuoteHandler(_bed.Db, _tenant, PokTestSettings.Pok(Merchant), LaunchOfferTestData.Off, _bed.Clock,
                _bed.SavedCard(switchOn))
            .Handle(new GetPokPlanChangeQuoteQuery(PokPlanCatalog.SoloPlanId, nameof(BillingInterval.Monthly)), default);

    /// <summary>Seeds, quotes and confirms the downgrade to Solo monthly.</summary>
    private async Task<ChangePokPlanCommand> ScheduleAsync(bool switchOn = true, bool? savedCard = true)
    {
        Seed();
        PokPlanChangeQuoteResponse quote = await Quote(switchOn);
        quote.Kind.Should().Be("Downgrade");
        ChangePokPlanCommand command = new(_bed.Studio.Id, new ChangePokPlanRequest(
            quote.PlanId, quote.BillingInterval, quote.Kind, quote.NewPrice, quote.RefundAmount, quote.RefundChargeId,
            quote.EffectiveAt, savedCard));
        await new ChangePokPlanHandler(_bed.Db, _owner, _bed.Pok, PokTestSettings.Pok(Merchant), LaunchOfferTestData.Off,
                _bed.Cancellation(), _bed.Clock, NullLogger<ChangePokPlanHandler>.Instance, _bed.SavedCard(switchOn),
                _bed.SavedCardUpgrade(PokTestSettings.Pok(Merchant), LaunchOfferTestData.Off))
            .Handle(command, default);
        _bed.Db.ChangeTracker.Clear();
        return command;
    }

    private PokSubscriptionSync Sync(bool switchOn = true) =>
        new(_bed.Db, _bed.Access, _bed.Notifications, _clock, NullLogger<PokSubscriptionSync>.Instance, _bed.SavedCard(switchOn));

    private PokPeriodEndCharger Charger(bool switchOn = true) => new(
        _bed.Db, _bed.Pok, Sync(switchOn), LaunchOfferTestData.Off, _bed.Notifications, _clock, _chargerLogs);

    private async Task<PokPeriodEndRun?> RunAsync(bool switchOn = true)
    {
        PokPeriodEndRun? run = await new RunPokPeriodEndChargesHandler(_bed.SavedCard(switchOn), Charger(switchOn), _logs)
            .Handle(new RunPokPeriodEndChargesCommand(), default);
        _bed.Db.ChangeTracker.Clear();
        return run;
    }

    private void AtPeriodEnd(int minutesAfter = 1) => _clock.Now = new DateTimeOffset(PeriodEnd.AddMinutes(minutesAfter), TimeSpan.Zero);

    /// <summary>POK reports the old subscription ended at its period end.</summary>
    private void OldSubscriptionEnded(string status = "canceled") =>
        _bed.PokSays(PokLifecycleTestBed.Info(status, cycles: 1, periodEnd: PeriodEnd));

    private static PokSubscriptionInfo NewSub(string status) =>
        status == "pending"
            ? PokSub(NewPokId, "pending")
            : PokLifecycleTestBed.Info(status, cycles: status == "active" ? 1 : 0, periodEnd: UtcNow.AddDays(41), id: NewPokId);

    private void PokAnswersTheCharge(PokSavedCardOutcome outcome) =>
        _bed.Pok.ConfirmWithSavedCardAsync(Merchant, NewPokId, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new PokSavedCardResult(outcome, outcome == PokSavedCardOutcome.Charged ? NewSub("active") : null));

    private void PokNowSays(string status) =>
        _bed.Pok.GetSubscriptionAsync(Merchant, NewPokId, Arg.Any<CancellationToken>()).Returns(NewSub(status));

    private Subscription Row() => _bed.Db.Subscriptions.AsNoTracking().Single(s => s.StudioId == _bed.Studio.Id);

    private PokPeriodEndCharge Charge() => _bed.Db.PokPeriodEndCharges.AsNoTracking().Single();

    private Task Emailed(string subject, int times = 1) =>
        _bed.Notifications.Received(times).SendEmailAsync(PokLifecycleTestBed.OwnerEmail, subject, Arg.Any<string>(), Arg.Any<CancellationToken>());

    private Task NotEmailed(string subject) =>
        _bed.Notifications.DidNotReceive().SendEmailAsync(Arg.Any<string>(), subject, Arg.Any<string>(), Arg.Any<CancellationToken>());

    private Task NeverCharged() =>
        _bed.Pok.DidNotReceive().ConfirmWithSavedCardAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

    private Task NoNewSubscription() =>
        _bed.Pok.DidNotReceive().CreateSubscriptionAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());

    private DateTime Clock() => _clock.GetUtcNow().UtcDateTime;

    /// <summary>#596 (a)/(b): still on Solo yearly at EUR 220, active, with Solo monthly pending.</summary>
    private void StudioKeepsItsPlan()
    {
        Subscription row = Row();
        row.Status.Should().Be(SubscriptionStatus.Active);
        row.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        row.BillingInterval.Should().Be(BillingInterval.Yearly, "no Free window: the plan is kept");
        row.BilledUnitAmount.Should().Be(220m);
        row.PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        row.PendingBillingInterval.Should().Be(BillingInterval.Monthly);
        row.CancelAtPeriodEnd.Should().BeFalse();
    }

    private Task RetryEmailed(int times) =>
        _bed.Notifications.Received(times).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PeriodEndChargeFailedSubject("Solo (monthly)"),
            Arg.Is<string>(b => b.Contains("You keep your current plan until")), Arg.Any<CancellationToken>());

    private void Shape(Action<Subscription> shape)
    {
        Subscription row = _bed.Db.Subscriptions.Single(s => s.StudioId == _bed.Studio.Id);
        shape(row);
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();
    }

    // ── the switch ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Switched_off_the_job_does_nothing_at_all_and_logs_one_line()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        OldSubscriptionEnded();
        _bed.Pok.ClearReceivedCalls();

        PokPeriodEndRun? run = await RunAsync(switchOn: false);

        run.Should().BeNull();
        _bed.Pok.ReceivedCalls().Should().BeEmpty("no read of POK, no new subscription, no charge");
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Scheduled);
        Row().PokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId);
        _logs.Entries.Should().ContainSingle().Which.Level.Should().Be(LogLevel.Information);
    }

    [Fact]
    public async Task Switched_off_a_downgrade_stores_no_charge_even_when_the_request_asks_for_one()
    {
        ChangePokPlanCommand command = await ScheduleAsync(switchOn: false, savedCard: true);

        _bed.Db.PokPeriodEndCharges.Should().BeEmpty();
        command.SavedCardResult.Should().BeNull();
        Row().PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId, "the downgrade is scheduled exactly as before");
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PlanChangeScheduledSubject("Solo (monthly)", PeriodEnd),
            Arg.Is<string>(b => !b.Contains("automatic charge")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Switched_off_the_quote_does_not_offer_the_saved_card_for_a_downgrade()
    {
        Seed();
        (await Quote(switchOn: false)).SavedCardCharge.Should().BeFalse();
    }

    [Fact]
    public async Task Switched_on_the_quote_offers_the_saved_card_at_the_period_end()
    {
        Seed();
        PokPlanChangeQuoteResponse quote = await Quote();
        quote.Kind.Should().Be("Downgrade");
        quote.SavedCardCharge.Should().BeTrue();
        quote.EffectiveAt.Should().Be(PeriodEnd);
    }

    [Fact]
    public async Task Switched_on_without_the_owner_confirming_the_saved_card_wording_no_charge_is_stored()
    {
        await ScheduleAsync(savedCard: null);

        _bed.Db.PokPeriodEndCharges.Should().BeEmpty();
        Row().PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);
    }

    // ── scheduling ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task Scheduling_stores_the_agreed_price_and_the_studios_own_subscription_and_says_so_by_email()
    {
        ChangePokPlanCommand command = await ScheduleAsync();

        PokPeriodEndCharge charge = Charge();
        charge.Kind.Should().Be(PokPeriodEndChargeKind.Downgrade);
        charge.Status.Should().Be(PokPeriodEndChargeStatus.Scheduled);
        charge.StudioId.Should().Be(_bed.Studio.Id);
        charge.SourcePokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId, "the card is the studio's own, from its row");
        charge.PokMerchantId.Should().Be(Merchant);
        charge.PokSubscriptionPlanId.Should().Be(_bed.SoloEurMonthly.Id);
        charge.Amount.Should().Be(22m, "the stored plan price");
        charge.Currency.Should().Be("EUR");
        charge.DueAt.Should().Be(PeriodEnd);
        charge.RequestedByUserId.Should().Be(_ownerId);
        charge.ChargeAttemptedAt.Should().BeNull();
        command.SavedCardResult.Should().Be(PokSavedCardUpgrade.ScheduledForPeriodEnd);
        await NoNewSubscription();
        await NeverCharged();
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PlanChangeScheduledSubject("Solo (monthly)", PeriodEnd),
            Arg.Is<string>(b => b.Contains("stop the automatic charge") && b.Contains(MoneyText.Format(22m, "EUR"))),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Nothing_happens_before_the_period_end()
    {
        await ScheduleAsync();
        OldSubscriptionEnded();

        PokPeriodEndRun? run = await RunAsync();

        run!.Due.Should().Be(0);
        await NoNewSubscription();
        await NeverCharged();
    }

    [Fact]
    public async Task Nothing_is_charged_while_POK_still_runs_the_old_subscription()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        _bed.PokSays(PokLifecycleTestBed.Info("active", cycles: 1, cancelAtPeriodEnd: true));

        PokPeriodEndRun? run = await RunAsync();

        run!.Waiting.Should().Be(1);
        await NoNewSubscription();
        await NeverCharged();
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Scheduled);
        Row().PokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId);
    }

    // ── the charge ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task At_the_period_end_the_saved_card_pays_the_new_plan_once_and_the_owner_is_told()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        OldSubscriptionEnded();
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);

        PokPeriodEndRun? run = await RunAsync();

        run!.Charged.Should().Be(1);
        await _bed.Pok.Received(1).ConfirmWithSavedCardAsync(Merchant, NewPokId, PokLifecycleTestBed.PokId, StudioRef, Arg.Any<CancellationToken>());
        Subscription row = Row();
        row.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        row.BillingInterval.Should().Be(BillingInterval.Monthly);
        row.BilledUnitAmount.Should().Be(22m);
        row.PokSubscriptionId.Should().Be(NewPokId);
        row.PokSubscriptionPlanId.Should().Be(_bed.SoloEurMonthly.Id);
        row.PendingPlanId.Should().BeNull();
        row.Status.Should().Be(SubscriptionStatus.Active);
        PokPeriodEndCharge charge = Charge();
        charge.Status.Should().Be(PokPeriodEndChargeStatus.Completed);
        charge.NewPokSubscriptionId.Should().Be(NewPokId);
        await Emailed(PokBillingEmails.PeriodEndChargedSubject("Solo (monthly)"));
        await NotEmailed(PokBillingEmails.PlanReadySubject("Solo (monthly)"));
        _bed.Db.AuditLogEntries.AsNoTracking().Should().ContainSingle(a => a.Action == AuditActions.SubscriptionPokPeriodEndChargeSettled)
            .Which.Metadata.Should().Contain("\"status\":\"completed\"").And.NotContain(NewPokId);

        _clock.Now = _clock.Now.AddHours(1);
        await RunAsync();
        await _bed.Pok.Received(1).ConfirmWithSavedCardAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _bed.Pok.Received(1).CreateSubscriptionAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(PokSavedCardOutcome.Declined)]
    [InlineData(PokSavedCardOutcome.CardUnavailable)]
    public async Task A_card_that_is_not_charged_keeps_the_plan_starts_the_retries_and_emails_the_owner(
        PokSavedCardOutcome outcome)
    {
        await ScheduleAsync();
        AtPeriodEnd();
        OldSubscriptionEnded();
        PokAnswersTheCharge(outcome);
        PokNowSays("pending");

        PokPeriodEndRun? run = await RunAsync();

        run!.Retrying.Should().Be(1);
        StudioKeepsItsPlan();
        Row().PokSubscriptionId.Should().Be(NewPokId, "the unpaid subscription is the checkout the owner can confirm");
        PokPeriodEndCharge charge = Charge();
        charge.Status.Should().Be(PokPeriodEndChargeStatus.Retrying);
        charge.FailedAt.Should().Be(Clock());
        charge.RetryCount.Should().Be(0);
        charge.NextRetryAt.Should().Be(Clock().AddDays(1));
        await RetryEmailed(1);
        await NotEmailed(PokBillingEmails.PlanReadySubject("Solo (monthly)"));
        await _bed.Pok.DidNotReceive().CancelSubscriptionAsync(Merchant, NewPokId, Arg.Any<bool>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_unclear_answer_is_settled_from_POKs_state_and_a_charge_that_went_through_counts()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        OldSubscriptionEnded();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        PokNowSays("active");

        await RunAsync();

        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Completed);
        Row().PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        await Emailed(PokBillingEmails.PeriodEndChargedSubject("Solo (monthly)"));
    }

    [Fact]
    public async Task When_the_charged_event_activates_the_studio_first_the_job_completes_without_a_second_activation()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        OldSubscriptionEnded();
        _bed.Pok.ConfirmWithSavedCardAsync(Merchant, NewPokId, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(_ =>
            {
                // The webhook path wins the race: the same sync activates the studio before the answer is read.
                Sync().ApplyAsync(_bed.Studio.Id, NewSub("active"), new PokSyncSource("PokEvent"), default).GetAwaiter().GetResult();
                return new PokSavedCardResult(PokSavedCardOutcome.Charged, NewSub("active"));
            });

        await RunAsync();

        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Completed);
        Row().PokSubscriptionId.Should().Be(NewPokId);
        Row().PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        await Emailed(PokBillingEmails.PeriodEndChargedSubject("Solo (monthly)"));
    }

    [Fact]
    public async Task A_recorded_attempt_is_never_charged_again_only_read_after_the_settle_window()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        OldSubscriptionEnded();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        _bed.Pok.GetSubscriptionAsync(Merchant, NewPokId, Arg.Any<CancellationToken>())
            .Throws(new ServiceUnavailableException("POK down"));

        (await RunAsync())!.Waiting.Should().Be(1);
        Charge().ChargeAttemptedAt.Should().NotBeNull();

        _clock.Now = _clock.Now.AddMinutes(2);
        await RunAsync();
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Scheduled, "a fresh attempt is left to the worker that made it");

        _clock.Now = _clock.Now.AddMinutes(PokPeriodEndCharger.SettleMinutes + 1);
        _bed.Pok.GetSubscriptionAsync(Merchant, NewPokId, Arg.Any<CancellationToken>()).Returns(NewSub("active"));
        await RunAsync();

        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Completed);
        await _bed.Pok.Received(1).ConfirmWithSavedCardAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_second_worker_that_finds_the_attempt_recorded_never_asks_POK_to_charge()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        OldSubscriptionEnded();
        // The first worker started the new subscription and recorded its attempt, then stopped.
        await Sync().ApplyAsync(_bed.Studio.Id, PokLifecycleTestBed.Info("canceled", cycles: 1, periodEnd: PeriodEnd),
            new PokSyncSource("test"), default);
        _bed.Db.ChangeTracker.Clear();
        Shape(s => { s.PokSubscriptionId = NewPokId; s.PokSubscriptionPlanId = _bed.SoloEurMonthly.Id; });
        PokPeriodEndCharge stored = _bed.Db.PokPeriodEndCharges.Single();
        stored.NewPokSubscriptionId = NewPokId;
        stored.ChargeAttemptedAt = _clock.GetUtcNow().UtcDateTime.AddMinutes(-10);
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();
        PokNowSays("pending");

        await RunAsync();

        await NeverCharged();
        await NoNewSubscription();
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Retrying, "#596 (b): not paid, so the retry days begin");
        StudioKeepsItsPlan();
    }

    [Fact]
    public async Task A_new_subscription_neither_paid_nor_pending_is_ended_on_POK_so_it_is_never_charged_later()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        OldSubscriptionEnded();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        PokNowSays("past_due");
        _bed.Pok.CancelSubscriptionAsync(Merchant, NewPokId, false, Arg.Any<CancellationToken>()).Returns(NewSub("canceled"));

        await RunAsync();

        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, NewPokId, false, Arg.Any<CancellationToken>());
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Retrying);
        await RetryEmailed(1);
    }

    // ── the owner's stop ─────────────────────────────────────────────────────────────────────────────────────

    private Task StopAsync() =>
        new StopPokAutomaticChargeHandler(_bed.Db, _owner, _clock, NullLogger<StopPokAutomaticChargeHandler>.Instance)
            .Handle(new StopPokAutomaticChargeCommand(_bed.Studio.Id), default);

    [Fact]
    public async Task The_owner_can_stop_the_charge_and_the_period_end_then_works_as_without_the_saved_card()
    {
        await ScheduleAsync();

        await StopAsync();
        _bed.Db.ChangeTracker.Clear();

        PokPeriodEndCharge charge = Charge();
        charge.Status.Should().Be(PokPeriodEndChargeStatus.Stopped);
        charge.StoppedByUserId.Should().Be(_ownerId);

        AtPeriodEnd();
        await Sync().ApplyAsync(_bed.Studio.Id, PokLifecycleTestBed.Info("canceled", cycles: 1, periodEnd: PeriodEnd),
            new PokSyncSource("PokEvent"), default);
        _bed.Db.ChangeTracker.Clear();
        await RunAsync();

        await NoNewSubscription();
        await NeverCharged();
        Row().PlanId.Should().Be(_bed.FreePlanId);
        Row().PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        await Emailed(PokBillingEmails.PlanReadySubject("Solo (monthly)"));
    }

    [Fact]
    public async Task Stopping_is_audited_under_its_own_action()
    {
        new StopPokAutomaticChargeCommand(Guid.NewGuid()).AuditAction.Should().Be(AuditActions.SubscriptionPokAutomaticChargeStopped);
        (await new StopPokAutomaticChargeValidator().ValidateAsync(new StopPokAutomaticChargeCommand(Guid.Empty))).IsValid.Should().BeFalse();
    }

    [Fact]
    public async Task There_is_nothing_to_stop_without_a_scheduled_charge()
    {
        Seed();
        Func<Task> act = StopAsync;
        await act.Should().ThrowAsync<ConflictException>().WithMessage(StopPokAutomaticChargeHandler.NothingToStop);
    }

    [Fact]
    public async Task A_charge_that_has_started_can_no_longer_be_stopped()
    {
        await ScheduleAsync();
        PokPeriodEndCharge stored = _bed.Db.PokPeriodEndCharges.Single();
        stored.ChargeAttemptedAt = UtcNow;
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();

        Func<Task> act = StopAsync;

        await act.Should().ThrowAsync<ConflictException>().WithMessage(StopPokAutomaticChargeHandler.AlreadyStarted);
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Scheduled);
    }

    [Fact]
    public async Task One_studio_cannot_stop_another_studios_charge()
    {
        await ScheduleAsync();

        Func<Task> act = () => new StopPokAutomaticChargeHandler(_bed.Db, _owner, _clock, NullLogger<StopPokAutomaticChargeHandler>.Instance)
            .Handle(new StopPokAutomaticChargeCommand(Guid.NewGuid()), default);

        await act.Should().ThrowAsync<ConflictException>();
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Scheduled);
    }

    // ── never charged ────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_plan_ended_well_before_its_period_end_is_never_followed_by_a_charge()
    {
        await ScheduleAsync();
        // An admin's cancel now, a day before the period end.
        _clock.Now = new DateTimeOffset(PeriodEnd.AddDays(-1), TimeSpan.Zero);
        await Sync().ApplyAsync(_bed.Studio.Id, PokLifecycleTestBed.Info("canceled", cycles: 1, periodEnd: PeriodEnd),
            new PokSyncSource("Admin"), default);
        _bed.Db.ChangeTracker.Clear();

        AtPeriodEnd();
        await RunAsync();

        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded);
        await NoNewSubscription();
        await NeverCharged();
    }

    [Fact]
    public async Task A_plan_that_ended_unpaid_is_never_followed_by_a_charge()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        OldSubscriptionEnded("unpaid");

        await RunAsync();

        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded);
        await NoNewSubscription();
        await NeverCharged();
        await Emailed(PokBillingEmails.NowOnFreeSubject);
    }

    [Fact]
    public async Task A_switch_turned_off_before_the_period_end_drops_the_charge_and_the_owner_confirms_the_plan()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        await Sync(switchOn: false).ApplyAsync(_bed.Studio.Id, PokLifecycleTestBed.Info("canceled", cycles: 1, periodEnd: PeriodEnd),
            new PokSyncSource("PokEvent"), default);
        _bed.Db.ChangeTracker.Clear();

        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded);
        Charge().Outcome.Should().Be("SwitchedOff");
        await Emailed(PokBillingEmails.PlanReadySubject("Solo (monthly)"));
    }

    [Fact]
    public async Task A_changed_price_is_never_charged_the_plan_is_kept_and_the_owner_is_asked_to_confirm_at_todays_price()
    {
        await ScheduleAsync();
        PokSubscriptionPlan monthly = _bed.Db.PokSubscriptionPlans.Single(p => p.Id == _bed.SoloEurMonthly.Id);
        monthly.Amount = 25m;
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();
        AtPeriodEnd();
        OldSubscriptionEnded();

        await RunAsync();

        PokPeriodEndCharge charge = Charge();
        charge.Status.Should().Be(PokPeriodEndChargeStatus.Retrying);
        charge.Outcome.Should().Be("PriceChanged");
        await NoNewSubscription();
        await NeverCharged();
        StudioKeepsItsPlan();
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PeriodEndChargeFailedSubject("Solo (monthly)"),
            Arg.Is<string>(b => b.Contains("price has changed") && !b.Contains("We try your card again")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_checkout_the_owner_started_while_the_plan_is_kept_wins_and_nothing_is_charged()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        await Sync().ApplyAsync(_bed.Studio.Id, PokLifecycleTestBed.Info("canceled", cycles: 1, periodEnd: PeriodEnd),
            new PokSyncSource("PokEvent"), default);
        _bed.Db.ChangeTracker.Clear();
        Shape(s => { s.PokSubscriptionId = "poksub-owner-checkout"; s.PokSubscriptionPlanId = _bed.SoloEurMonthly.Id; });

        await RunAsync();

        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded);
        await NoNewSubscription();
        await NeverCharged();
        Row().PlanId.Should().Be(_bed.FreePlanId, "the kept plan ends with its charge");
        Row().PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        Row().PokSubscriptionId.Should().Be("poksub-owner-checkout", "paying the owner's checkout still activates the studio");
        await Emailed(PokBillingEmails.PlanReadySubject("Solo (monthly)"));
    }

    [Fact]
    public async Task A_charge_that_could_not_start_within_a_day_of_the_period_end_is_not_started_then_and_the_retries_begin()
    {
        await ScheduleAsync();
        AtPeriodEnd(minutesAfter: (PokPeriodEndCharger.OverdueAfterHours + 1) * 60);
        OldSubscriptionEnded();

        await RunAsync();

        Charge().Outcome.Should().Be("Overdue");
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Retrying);
        await NoNewSubscription();
        await NeverCharged();
        StudioKeepsItsPlan();
    }

    // ── #596 (a): no Free window before the charge ───────────────────────────────────────────────────────────

    [Fact]
    public async Task At_the_period_end_the_studio_keeps_its_plan_until_the_charge_has_an_outcome()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        _bed.Notifications.ClearReceivedCalls();

        PokSyncResult result = await Sync().ApplyAsync(_bed.Studio.Id,
            PokLifecycleTestBed.Info("canceled", cycles: 1, periodEnd: PeriodEnd), new PokSyncSource("PokEvent"), default);
        _bed.Db.ChangeTracker.Clear();

        result.Outcome.Should().Be(PokSyncOutcome.PlanKept);
        StudioKeepsItsPlan();
        Row().PokSubscriptionId.Should().BeNull("the ended subscription is forgotten");
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Scheduled);
        Charge().PlanKeptAt.Should().Be(Clock());
        _bed.Notifications.ReceivedCalls().Should().BeEmpty("the email waits for the charge's outcome");
        _bed.Db.SubscriptionRevenueEvents.AsNoTracking().Should().NotContain(e => e.Type == RevenueEventType.Churn);
    }

    [Fact]
    public async Task A_kept_plan_can_no_longer_be_stopped_by_the_owner()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        await Sync().ApplyAsync(_bed.Studio.Id, PokLifecycleTestBed.Info("canceled", cycles: 1, periodEnd: PeriodEnd),
            new PokSyncSource("PokEvent"), default);
        _bed.Db.ChangeTracker.Clear();

        Func<Task> act = StopAsync;

        await act.Should().ThrowAsync<ConflictException>().WithMessage(StopPokAutomaticChargeHandler.AlreadyStarted);
    }

    [Fact]
    public async Task No_outcome_within_24_hours_of_the_period_end_counts_as_failed_and_starts_the_retries()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        OldSubscriptionEnded();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        _bed.Pok.GetSubscriptionAsync(Merchant, NewPokId, Arg.Any<CancellationToken>())
            .Throws(new ServiceUnavailableException("POK down"));
        (await RunAsync())!.Waiting.Should().Be(1);
        StudioKeepsItsPlan();

        AtPeriodEnd(minutesAfter: 12 * 60);
        await RunAsync();
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Scheduled, "within 24 hours the plan is kept and POK is read again");

        AtPeriodEnd(minutesAfter: (PokPeriodEndCharger.OverdueAfterHours * 60) + 1);
        PokPeriodEndRun? run = await RunAsync();

        run!.Retrying.Should().Be(1);
        PokPeriodEndCharge charge = Charge();
        charge.Status.Should().Be(PokPeriodEndChargeStatus.Retrying);
        charge.Outcome.Should().Be("NoOutcome");
        charge.NextRetryAt.Should().Be(Clock().AddDays(1));
        StudioKeepsItsPlan();
        await RetryEmailed(1);
        await _bed.Pok.Received(1).ConfirmWithSavedCardAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // ── #596 (b): days 1, 3 and 7, then Free ─────────────────────────────────────────────────────────────────

    /// <summary>The period-end charge is declined: the retries begin. Returns when the first failure was recorded.</summary>
    private async Task<DateTime> DeclinedAtThePeriodEndAsync()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        OldSubscriptionEnded();
        PokAnswersTheCharge(PokSavedCardOutcome.Declined);
        PokNowSays("pending");
        await RunAsync();
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Retrying);
        return Charge().FailedAt!.Value;
    }

    private void At(DateTime utc) => _clock.Now = new DateTimeOffset(utc, TimeSpan.Zero);

    private Task ChargeAsked(int times) =>
        _bed.Pok.Received(times).ConfirmWithSavedCardAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>());

    [Fact]
    public async Task Day_1_tries_the_card_once_keeps_the_plan_and_says_when_the_next_try_is()
    {
        DateTime failedAt = await DeclinedAtThePeriodEndAsync();

        At(failedAt.AddHours(23));
        await RunAsync();
        await ChargeAsked(1);

        At(failedAt.AddDays(1));
        PokPeriodEndRun? run = await RunAsync();

        run!.Retrying.Should().Be(1);
        await ChargeAsked(2);
        await _bed.Pok.Received(1).CreateSubscriptionAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        PokPeriodEndCharge charge = Charge();
        charge.RetryCount.Should().Be(1);
        charge.NextRetryAt.Should().Be(failedAt.AddDays(3));
        StudioKeepsItsPlan();
        await RetryEmailed(2);
    }

    [Fact]
    public async Task A_second_run_on_the_same_day_does_nothing_twice()
    {
        DateTime failedAt = await DeclinedAtThePeriodEndAsync();
        At(failedAt.AddDays(1));
        await RunAsync();

        At(failedAt.AddDays(1).AddHours(3));
        await RunAsync();
        await RunAsync();

        await ChargeAsked(2);
        await RetryEmailed(2);
        Charge().RetryCount.Should().Be(1);
    }

    [Fact]
    public async Task Day_3_tries_again_and_day_7_moves_the_studio_to_Free_with_confirm_with_your_card()
    {
        DateTime failedAt = await DeclinedAtThePeriodEndAsync();
        At(failedAt.AddDays(1));
        await RunAsync();

        At(failedAt.AddDays(3));
        await RunAsync();
        await ChargeAsked(3);
        Charge().RetryCount.Should().Be(2);
        Charge().NextRetryAt.Should().Be(failedAt.AddDays(7));
        StudioKeepsItsPlan();
        await RetryEmailed(3);

        At(failedAt.AddDays(7));
        PokPeriodEndRun? run = await RunAsync();

        run!.FellBack.Should().Be(1);
        await ChargeAsked(4);
        PokPeriodEndCharge charge = Charge();
        charge.Status.Should().Be(PokPeriodEndChargeStatus.Failed);
        charge.Outcome.Should().Be("RetriesFailed");
        Subscription row = Row();
        row.PlanId.Should().Be(_bed.FreePlanId);
        row.PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId, "Billing offers Confirm with your card");
        row.PokSubscriptionId.Should().Be(NewPokId, "the unpaid subscription is the checkout the owner confirms");
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PeriodEndChargeFailedSubject("Solo (monthly)"),
            Arg.Is<string>(b => b.Contains("several times over a week") && b.Contains("Free plan for now")), Arg.Any<CancellationToken>());
        _bed.Db.SubscriptionRevenueEvents.AsNoTracking().Count(e => e.Type == RevenueEventType.Churn).Should().Be(1);
        _bed.Db.AuditLogEntries.AsNoTracking().Should().ContainSingle(a => a.Action == AuditActions.SubscriptionPokPeriodEndChargeSettled)
            .Which.Metadata.Should().Contain("\"status\":\"failed\"").And.Contain("\"retries\":3");

        At(failedAt.AddDays(8));
        await RunAsync();
        await ChargeAsked(4);
    }

    [Fact]
    public async Task Success_on_day_3_activates_the_new_plan_and_stops_the_sequence()
    {
        DateTime failedAt = await DeclinedAtThePeriodEndAsync();
        At(failedAt.AddDays(1));
        await RunAsync();

        At(failedAt.AddDays(3));
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);
        PokPeriodEndRun? run = await RunAsync();

        run!.Charged.Should().Be(1);
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Completed);
        Subscription row = Row();
        row.BillingInterval.Should().Be(BillingInterval.Monthly);
        row.BilledUnitAmount.Should().Be(22m);
        row.PokSubscriptionId.Should().Be(NewPokId);
        row.PendingPlanId.Should().BeNull();
        await Emailed(PokBillingEmails.PeriodEndChargedSubject("Solo (monthly)"));

        At(failedAt.AddDays(7));
        await RunAsync();
        await ChargeAsked(3);
        Row().PlanId.Should().Be(PokPlanCatalog.SoloPlanId, "never moved to Free after the success");
        await NotEmailed(PokBillingEmails.PlanReadySubject("Solo (monthly)"));
    }

    [Fact]
    public async Task A_charge_that_went_through_unseen_is_completed_at_the_next_step_never_charged_again()
    {
        DateTime failedAt = await DeclinedAtThePeriodEndAsync();
        // POK charged it after all (a late success), and its event has not arrived.
        PokNowSays("active");

        At(failedAt.AddDays(1));
        await RunAsync();

        await ChargeAsked(1);
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Completed);
        Row().BillingInterval.Should().Be(BillingInterval.Monthly);
    }

    [Fact]
    public async Task An_owner_who_confirms_with_a_card_during_the_retries_is_never_charged_again()
    {
        DateTime failedAt = await DeclinedAtThePeriodEndAsync();
        const string ownerCheckout = "poksub-owner-paid";
        Shape(s => { s.PokSubscriptionId = ownerCheckout; s.PokSubscriptionPlanId = _bed.SoloEurMonthly.Id; });
        await Sync().ApplyAsync(_bed.Studio.Id,
            PokLifecycleTestBed.Info("active", cycles: 1, periodEnd: UtcNow.AddDays(41), id: ownerCheckout),
            new PokSyncSource("PokEvent"), default);
        _bed.Db.ChangeTracker.Clear();

        At(failedAt.AddDays(1));
        await RunAsync();

        await ChargeAsked(1);
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded);
        Charge().Outcome.Should().Be("ConfirmedByOwner");
        Row().PokSubscriptionId.Should().Be(ownerCheckout);
        Row().BilledUnitAmount.Should().Be(22m);
    }

    [Fact]
    public async Task Switched_off_during_the_retries_the_studio_moves_to_Free_and_nothing_is_charged()
    {
        DateTime failedAt = await DeclinedAtThePeriodEndAsync();
        _bed.Pok.ClearReceivedCalls();

        At(failedAt.AddDays(1));
        PokPeriodEndRun? run = await RunAsync(switchOn: false);

        run.Should().BeNull();
        _bed.Pok.ReceivedCalls().Should().BeEmpty("no call to POK while switched off");
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded);
        Charge().Outcome.Should().Be("SwitchedOff");
        Row().PlanId.Should().Be(_bed.FreePlanId);
        Row().PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        await Emailed(PokBillingEmails.PlanReadySubject("Solo (monthly)"));
        _logs.Entries.Should().Contain(e => e.Level == LogLevel.Warning);
    }

    // ── S5B-A: an admin's cancel or a suspension is never followed by the charge ───────────────────────────────

    /// <summary>The POK-first cancel over the switched-on sync (the bed's own has no switch).</summary>
    private PokCancellation CancellationOn() =>
        new(_bed.Db, _bed.Pok, Sync(), _bed.Notifications, _bed.Settings, NullLogger<PokCancellation>.Instance);

    /// <summary>The admin reviews and confirms a cancel (formula refund), as the admin page does.</summary>
    private async Task AdminCancelsAsync(bool clearAfter = true, string? rule = null)
    {
        AdminCancellationQuoteResponse review = await new GetAdminCancellationQuoteHandler(_bed.Db, _clock)
            .Handle(new GetAdminCancellationQuoteQuery(_bed.Studio.Id), default);
        decimal amount = rule == "AdminFull" ? review.FullRefund : review.FormulaRefund;
        await new CancelSubscriptionHandler(_bed.Db, _owner, _clock, CancellationOn(), NullLogger<CancelSubscriptionHandler>.Instance)
            .Handle(new CancelSubscriptionCommand(_bed.Studio.Id, rule, rule is null ? null : "charged after the cancel",
                new AdminCancellationConfirmation(review.Status, review.InvoiceId, amount)), default);
        if (clearAfter)
            _bed.Db.ChangeTracker.Clear();
    }

    private async Task SuspendsAsync()
    {
        await new SuspendStudioHandler(_bed.Db, _bed.Access, CancellationOn(), _bed.Jobs, NullLogger<SuspendStudioHandler>.Instance)
            .Handle(new SuspendStudioCommand(_bed.Studio.Id), default);
        _bed.Db.ChangeTracker.Clear();
    }

    /// <summary>POK ends the old subscription now (an admin's cancel, a suspension).</summary>
    private void PokCancelsTheOldSubscriptionNow() =>
        _bed.Pok.CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>())
            .Returns(PokLifecycleTestBed.Info("canceled", cycles: 1, periodEnd: PeriodEnd));

    /// <summary>POK's own end at the period end, applied by its event: the plan is kept for the charge (#596 (a)).</summary>
    private async Task PlanKeptByPoksEventAsync()
    {
        (await Sync().ApplyAsync(_bed.Studio.Id, PokLifecycleTestBed.Info("canceled", cycles: 1, periodEnd: PeriodEnd),
            new PokSyncSource("PokEvent"), default)).Outcome.Should().Be(PokSyncOutcome.PlanKept);
        _bed.Db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task An_admin_cancel_a_minute_before_the_period_end_is_never_followed_by_a_charge()
    {
        await ScheduleAsync();
        At(PeriodEnd.AddMinutes(-1));
        PokCancelsTheOldSubscriptionNow();

        await AdminCancelsAsync();

        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded, "the cancel closes the charge, whatever the hour");
        Charge().Outcome.Should().Be("SkippedCancelled");
        Row().PlanId.Should().Be(_bed.FreePlanId, "the plan ends now; it is not kept for a charge");
        AtPeriodEnd();
        OldSubscriptionEnded();
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);
        await RunAsync();
        await NoNewSubscription();
        await NeverCharged();
    }

    [Fact]
    public async Task A_suspension_a_minute_before_the_period_end_is_never_followed_by_a_charge()
    {
        await ScheduleAsync();
        At(PeriodEnd.AddMinutes(-1));
        PokCancelsTheOldSubscriptionNow();

        await SuspendsAsync();

        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded);
        Charge().Outcome.Should().Be("SkippedCancelled");
        AtPeriodEnd();
        OldSubscriptionEnded();
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);
        await RunAsync();
        await NoNewSubscription();
        await NeverCharged();
    }

    [Fact]
    public async Task POKs_event_applied_between_the_admins_cancel_and_its_own_sync_still_closes_the_charge()
    {
        await ScheduleAsync();
        At(PeriodEnd.AddMinutes(-1));
        // POK's canceled event is processed while POK is answering the admin's cancel: it keeps the plan for the charge,
        // and the admin's own sync then finds the row moved on.
        _bed.Pok.CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await PlanKeptByPoksEventAsync();
                return PokLifecycleTestBed.Info("canceled", cycles: 1, periodEnd: PeriodEnd);
            });

        await AdminCancelsAsync();

        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded);
        Charge().Outcome.Should().Be("SkippedCancelled");
        Row().PlanId.Should().Be(_bed.FreePlanId, "the plan kept for the charge ends with it");
        AtPeriodEnd();
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);
        await RunAsync();
        await NoNewSubscription();
        await NeverCharged();
    }

    [Fact]
    public async Task A_suspension_while_the_plan_is_kept_for_the_charge_stops_it_and_nothing_is_charged()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        await PlanKeptByPoksEventAsync();
        await SuspendsAsync();
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);
        _bed.Notifications.ClearReceivedCalls();

        PokPeriodEndRun? run = await RunAsync();

        run!.Closed.Should().Be(1);
        await NoNewSubscription();
        await NeverCharged();
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded);
        Charge().Outcome.Should().Be("SkippedSuspended");
        Row().PlanId.Should().Be(_bed.FreePlanId, "a suspended studio does not keep a paid plan for nothing");
        _bed.Notifications.ReceivedCalls().Should().BeEmpty("the suspension is its own notice");
    }

    [Fact]
    public async Task A_suspension_during_the_retries_stops_them_and_nothing_is_charged()
    {
        DateTime failedAt = await DeclinedAtThePeriodEndAsync();
        await SuspendsAsync();

        At(failedAt.AddDays(1));
        PokPeriodEndRun? run = await RunAsync();
        At(failedAt.AddDays(3));
        await RunAsync();

        run!.Closed.Should().Be(1);
        await ChargeAsked(1);
        await _bed.Pok.Received(1).CreateSubscriptionAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>());
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded);
        Charge().Outcome.Should().Be("SkippedSuspended");
        Charge().NextRetryAt.Should().BeNull();
        Row().PlanId.Should().Be(_bed.FreePlanId);
        await RetryEmailed(1);
    }

    [Fact]
    public async Task An_admin_cancel_after_the_charge_was_prepared_but_before_POK_is_asked_is_never_charged()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        await PlanKeptByPoksEventAsync();
        // The admin's cancel lands while the job prepares the charge (the new subscription is being created).
        _bed.Pok.CreateSubscriptionAsync(Merchant, MonthlyPokPlan, Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await AdminCancelsAsync(clearAfter: false);
                return PokSub(NewPokId, "pending");
            });
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);

        PokPeriodEndRun? run = await RunAsync();

        run!.Closed.Should().Be(1);
        await NeverCharged();
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded);
        Charge().Outcome.Should().Be("SkippedCancelled");
        Row().Status.Should().Be(SubscriptionStatus.Cancelled);
    }

    [Fact]
    public async Task An_admin_cancel_while_POK_is_already_charging_is_followed_by_the_admin_cancel_on_POK_and_its_refund()
    {
        await ScheduleAsync();
        AtPeriodEnd();
        await PlanKeptByPoksEventAsync();
        // In flight: POK has been asked when the admin's cancel lands.
        _bed.Pok.ConfirmWithSavedCardAsync(Merchant, NewPokId, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                await AdminCancelsAsync();
                return new PokSavedCardResult(PokSavedCardOutcome.Charged, NewSub("active"));
            });

        await RunAsync();

        // POK took the money, so POK's state decides: the studio pays on the new subscription, and the job says so loudly.
        await ChargeAsked(1);
        Row().Status.Should().Be(SubscriptionStatus.Active);
        Row().PokSubscriptionId.Should().Be(NewPokId);
        (await PokBilledSubscription.TryLoadAsync(_bed.Db, _bed.Studio.Id, default))!.BilledOnPok.Should().BeTrue(
            "the admin's next cancel takes the POK path, which records the refund");
        _chargerLogs.Entries.Should().Contain(e => e.Level == LogLevel.Error && e.Message.Contains("while the account was ended"));

        // The existing refund path: the admin cancels on POK with a full refund, owed by bank transfer.
        SubscriptionInvoicePayment paid = _bed.SeedCharge(22m, Clock(), null, "chg-periodend");
        _bed.Pok.CancelSubscriptionAsync(Merchant, NewPokId, false, Arg.Any<CancellationToken>())
            .Returns(PokLifecycleTestBed.Info("canceled", cycles: 1, periodEnd: UtcNow.AddDays(41), id: NewPokId));
        await AdminCancelsAsync(rule: "AdminFull");

        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, NewPokId, false, Arg.Any<CancellationToken>());
        SubscriptionRefund refund = await _bed.Db.SubscriptionRefunds.AsNoTracking().SingleAsync();
        refund.SubscriptionInvoicePaymentId.Should().Be(paid.Id);
        refund.Amount.Should().Be(22m);
        refund.Method.Should().Be(RefundMethod.BankTransfer);
        refund.Status.Should().Be(RefundStatus.Pending);
    }

    [Fact]
    public async Task A_subscription_POK_ends_now_at_TattooOS_request_never_keeps_the_plan_for_a_charge()
    {
        await ScheduleAsync();
        At(PeriodEnd.AddMinutes(-1));

        PokSyncResult result = await Sync().ApplyAsync(_bed.Studio.Id,
            PokLifecycleTestBed.Info("canceled", cycles: 1, periodEnd: PeriodEnd), new PokSyncSource("Admin", EndedNow: true), default);
        _bed.Db.ChangeTracker.Clear();

        result.Outcome.Should().Be(PokSyncOutcome.DroppedToFree);
        Charge().Status.Should().Be(PokPeriodEndChargeStatus.Superseded);
        Charge().Outcome.Should().Be("SkippedCancelled");
        Charge().PlanKeptAt.Should().BeNull();
    }

    [Fact]
    public async Task Billing_shows_the_kept_plan_the_deadline_and_the_next_try()
    {
        DateTime failedAt = await DeclinedAtThePeriodEndAsync();

        SubscriptionResponse shown = await new Pena_e_Arte.Application.Billing.Queries.GetSubscriptionHandler(
                _bed.Db, _tenant, PokTestSettings.Pok(Merchant), _clock, _bed.SavedCard(true))
            .Handle(new Pena_e_Arte.Application.Billing.Queries.GetSubscriptionQuery(), default);

        shown.PokChargeHold.Should().Be("retrying");
        shown.PokPlanKeptUntil.Should().Be(failedAt.AddDays(7));
        shown.PokChargeNextTryAt.Should().Be(failedAt.AddDays(1));
        shown.PokScheduledChargeKind.Should().BeNull("the period-end card is for before the period end");
        shown.PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);

        SubscriptionResponse switchedOff = await new Pena_e_Arte.Application.Billing.Queries.GetSubscriptionHandler(
                _bed.Db, _tenant, PokTestSettings.Pok(Merchant), _clock, _bed.SavedCard(false))
            .Handle(new Pena_e_Arte.Application.Billing.Queries.GetSubscriptionQuery(), default);
        switchedOff.PokChargeHold.Should().BeNull();
    }

    [Fact]
    public void The_retry_days_are_1_3_and_7_and_the_plan_is_kept_until_day_7()
    {
        PokPeriodEndCharger.RetryDays.Should().Equal(1, 3, 7);
        DateTime failedAt = new(2027, 1, 3, 11, 0, 0, DateTimeKind.Utc);
        PokPeriodEndCharger.RetryStepAt(failedAt, 1).Should().Be(failedAt.AddDays(1));
        PokPeriodEndCharger.RetryStepAt(failedAt, 2).Should().Be(failedAt.AddDays(3));
        PokPeriodEndCharger.KeptUntil(failedAt).Should().Be(failedAt.AddDays(7));
        PokPeriodEndCharger.IsOpen(PokPeriodEndChargeStatus.Retrying).Should().BeTrue();
        PokPeriodEndCharger.IsOpen(PokPeriodEndChargeStatus.Failed).Should().BeFalse();
    }

    [Fact]
    public void Applies_only_with_the_switch_on_and_the_same_merchant()
    {
        PokSubscriptionPlan row = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "EUR", 22m, MonthlyPokPlan);
        PokPeriodEndCharger.Applies(true, Merchant, row).Should().BeTrue();
        PokPeriodEndCharger.Applies(false, Merchant, row).Should().BeFalse();
        PokPeriodEndCharger.Applies(true, "merchant-other", row).Should().BeFalse();
        PokPeriodEndCharger.Applies(true, null, row).Should().BeFalse();
    }
}

/// <summary>A clock the test moves (FixedTimeProvider can't).</summary>
internal sealed class MovableClock(DateTimeOffset start) : TimeProvider
{
    public DateTimeOffset Now { get; set; } = start;

    public override DateTimeOffset GetUtcNow() => Now;
}
