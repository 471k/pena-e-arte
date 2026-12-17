using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

/// <summary>
/// S4-auto: an upgrade charged to the saved card, behind <c>PokSubscriptions:SavedCardPlanChangeEnabled</c>. Off: the
/// plan change is today's (POK's checkout page) whatever the request says. On: the card of the studio's own current POK
/// subscription pays the new one with no page; anything but "charged" falls back to POK's page for the same
/// subscription. Every path ends in one charge or none.
/// The bed: Solo monthly EUR 22 (charge 20 days ago, 10 unused days), upgrading to Studio monthly EUR 49.
/// </summary>
public class PokSavedCardUpgradeTests
{
    private const string NewPokId = "poksub-upgrade-0001";
    private const string FreshPokId = "poksub-upgrade-0002";
    private const string ConfirmUrl = "https://pok.example.test/confirm/upgrade";
    private const string FreshConfirmUrl = "https://pok.example.test/confirm/fresh";
    private const string StudioPokPlan = "pokplan-studio-eur-m";
    private readonly PokLifecycleTestBed _bed = new();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _owner = Substitute.For<ICurrentUser>();
    private readonly Guid _ownerId = Guid.NewGuid();
    private readonly ListLogger<PokSavedCardUpgrade> _logs = new();
    private PokSubscriptionPlan _studioMonthly = null!;
    private ChangePokPlanCommand? _lastCommand;

    public PokSavedCardUpgradeTests() => _owner.UserId.Returns(_ownerId);

    private string StudioRef => _bed.Studio.Id.ToString();

    /// <summary>The studio on Solo monthly with its 22 EUR charge, the Studio rows, and POK ready to create the new subscription.</summary>
    private void Seed()
    {
        _bed.SeedBilled();
        _tenant.StudioId.Returns(_bed.Studio.Id);
        _bed.Db.Plans.Add(new Plan { Id = PokPlanCatalog.StudioPlanId, Name = "Studio" });
        _studioMonthly = PlanRow(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly, "EUR", 49m, StudioPokPlan);
        _bed.Db.PokSubscriptionPlans.AddRange(_studioMonthly,
            PlanRow(PokPlanCatalog.StudioPlanId, BillingInterval.Yearly, "EUR", 490m, "pokplan-studio-eur-y"));
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();
        _bed.SeedCharge(22m, UtcNow.AddDays(-20), null);
        _bed.Pok.CreateSubscriptionAsync(Merchant, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub(NewPokId, "pending", confirmUrl: ConfirmUrl), PokSub(FreshPokId, "pending", confirmUrl: FreshConfirmUrl));
    }

    private Task<PokPlanChangeQuoteResponse> Quote(
        bool switchOn = true, BillingInterval interval = BillingInterval.Monthly, Guid? planId = null, string merchant = Merchant) =>
        new GetPokPlanChangeQuoteHandler(_bed.Db, _tenant, PokTestSettings.Pok(merchant), LaunchOfferTestData.Off, _bed.Clock,
                _bed.SavedCard(switchOn))
            .Handle(new GetPokPlanChangeQuoteQuery(planId ?? PokPlanCatalog.StudioPlanId, interval.ToString()), default);

    private Task<PokPlanChangeResponse> Change(
        PokPlanChangeQuoteResponse quote, bool switchOn = true, bool? savedCard = true, Guid? studioId = null,
        ILogger<PokSavedCardUpgrade>? log = null)
    {
        IBillingProviderSettings settings = PokTestSettings.Pok(Merchant);
        _lastCommand = new ChangePokPlanCommand(studioId ?? _bed.Studio.Id, new ChangePokPlanRequest(
            quote.PlanId, quote.BillingInterval, quote.Kind, quote.NewPrice, quote.RefundAmount, quote.RefundChargeId,
            quote.EffectiveAt, savedCard));
        return new ChangePokPlanHandler(_bed.Db, _owner, _bed.Pok, settings, LaunchOfferTestData.Off, _bed.Cancellation(),
                _bed.Clock, NullLogger<ChangePokPlanHandler>.Instance, _bed.SavedCard(switchOn),
                new PokSavedCardUpgrade(_bed.Db, _bed.Pok, settings, LaunchOfferTestData.Off, _bed.Upgrades(),
                    _bed.Notifications, _bed.Clock, log ?? _logs))
            .Handle(_lastCommand, default);
    }

    private static PokSubscriptionInfo NewSub(string status, string id = NewPokId) =>
        PokLifecycleTestBed.Info(status, cycles: status == "active" ? 1 : 0, periodEnd: UtcNow.AddMonths(1), id: id);

    private void PokAnswersTheCharge(PokSavedCardOutcome outcome, int? http = null, long? code = null) =>
        _bed.Pok.ConfirmWithSavedCardAsync(Merchant, NewPokId, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new PokSavedCardResult(outcome, outcome == PokSavedCardOutcome.Charged ? NewSub("active") : null, http, code));

    /// <summary>What POK's GET says about the new subscription after the charge call (pending keeps its checkout page).</summary>
    private void PokNowSays(string status) =>
        _bed.PokSays(status == "pending" ? PokSub(NewPokId, "pending", confirmUrl: ConfirmUrl) : NewSub(status));

    private Subscription Row() => _bed.Db.Subscriptions.AsNoTracking().Single(s => s.StudioId == _bed.Studio.Id);

    private void NothingChanged()
    {
        Subscription row = Row();
        row.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        row.PokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId);
        row.BilledUnitAmount.Should().Be(22m);
        _bed.Db.SubscriptionRefunds.Should().BeEmpty();
        _bed.Db.SubscriptionRevenueEvents.Should().BeEmpty();
    }

    private Task OldSubscriptionWasNotCancelled() =>
        _bed.Pok.DidNotReceive().CancelSubscriptionAsync(Arg.Any<string>(), PokLifecycleTestBed.PokId, Arg.Any<bool>(), Arg.Any<CancellationToken>());

    private Task ChargeEventArrives(string eventId, string chargeId = "chg-new-1") =>
        _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.ChargedEvent, rawBody: PokLifecycleTestBed.ChargedBody(chargeId, 49m),
            eventId: eventId, pokPlanId: StudioPokPlan, pokSubscriptionId: NewPokId));

    // ── the switch ───────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task With_the_switch_off_the_quote_never_offers_the_saved_card()
    {
        Seed();

        (await Quote(switchOn: false)).SavedCardCharge.Should().BeFalse();
    }

    [Fact]
    public async Task With_the_switch_on_an_upgrade_quote_offers_the_saved_card_and_the_figures_are_the_same()
    {
        Seed();

        PokPlanChangeQuoteResponse off = await Quote(switchOn: false);
        PokPlanChangeQuoteResponse on = await Quote(switchOn: true);

        on.SavedCardCharge.Should().BeTrue();
        on.Should().Be(off with { SavedCardCharge = true });
    }

    [Fact]
    public async Task With_the_switch_on_a_downgrade_quote_offers_the_saved_card_at_the_period_end()
    {
        Seed();
        Subscription row = _bed.Db.Subscriptions.Single(s => s.StudioId == _bed.Studio.Id);
        row.PlanId = PokPlanCatalog.StudioPlanId;
        row.PokSubscriptionPlanId = _studioMonthly.Id;
        row.BilledUnitAmount = 49m;
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();

        PokPlanChangeQuoteResponse quote = await Quote(planId: PokPlanCatalog.SoloPlanId);

        quote.Kind.Should().Be("Downgrade");
        quote.SavedCardCharge.Should().BeTrue("the saved card pays the new plan at the period end (PokPeriodEndCharger)");
    }

    [Fact]
    public async Task A_new_subscription_under_another_merchant_never_uses_the_saved_card()
    {
        Seed();
        const string otherMerchant = "merchant-other";
        PokSubscriptionPlan studioOther = PlanRow(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly, "EUR", 49m, "pokplan-studio-other");
        studioOther.PokMerchantId = otherMerchant;
        _bed.Db.PokSubscriptionPlans.Add(studioOther);
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();

        (await Quote(merchant: otherMerchant)).SavedCardCharge.Should().BeFalse();
    }

    [Fact]
    public async Task With_the_switch_off_a_request_asking_for_the_saved_card_gets_POKs_page_exactly_as_before()
    {
        Seed();

        PokPlanChangeResponse response = await Change(await Quote(switchOn: false), switchOn: false, savedCard: true);

        response.Should().Be(new PokPlanChangeResponse("Upgrade", ConfirmUrl, null));
        await _bed.Pok.DidNotReceiveWithAnyArgs().ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
        await _bed.Pok.Received(1).CreateSubscriptionAsync(Merchant, StudioPokPlan, StudioRef,
            CreatePokSubscriptionCheckoutHandler.CheckoutExpiresAfterMinutes, Arg.Any<CancellationToken>());
        _bed.Db.PokUpgrades.Single().Status.Should().Be(PokUpgradeStatus.Open);
        NothingChanged();
        _lastCommand!.SavedCardResult.Should().BeNull();
        AuditMetadataBuilder.Build(_lastCommand).Should().NotContain("savedCard", "the audit entry is unchanged while the switch is off");
    }

    [Theory]
    [InlineData(null)]  // a page loaded before the deploy doesn't send the field
    [InlineData(false)]
    public async Task With_the_switch_on_a_request_that_does_not_ask_for_the_saved_card_gets_POKs_page(bool? savedCard)
    {
        Seed();

        PokPlanChangeResponse response = await Change(await Quote(), savedCard: savedCard);

        response.Should().Be(new PokPlanChangeResponse("Upgrade", ConfirmUrl, null));
        await _bed.Pok.DidNotReceiveWithAnyArgs().ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
        _bed.Db.PokUpgrades.Single().Status.Should().Be(PokUpgradeStatus.Open);
        NothingChanged();
    }

    // ── charged ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_charged_saved_card_moves_the_studio_at_once_with_no_page_the_refund_owed_and_the_old_subscription_cancelled()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);
        PokPlanChangeQuoteResponse quote = await Quote();

        PokPlanChangeResponse response = await Change(quote);

        response.Kind.Should().Be("Upgrade");
        response.SavedCard.Should().Be(PokSavedCardUpgrade.Charged);
        response.ConfirmUrl.Should().BeNull("the owner stays in the app");
        response.Subscription!.PlanId.Should().Be(PokPlanCatalog.StudioPlanId);

        Subscription row = Row();
        row.PlanId.Should().Be(PokPlanCatalog.StudioPlanId);
        row.PokSubscriptionId.Should().Be(NewPokId);
        row.PokSubscriptionPlanId.Should().Be(_studioMonthly.Id);
        row.BilledUnitAmount.Should().Be(quote.NewPrice, "what the owner confirmed is what is billed");
        row.CurrentPeriodEnd.Should().Be(UtcNow.AddMonths(1));
        row.Status.Should().Be(SubscriptionStatus.Active);

        SubscriptionRefund refund = _bed.Db.SubscriptionRefunds.Single();
        refund.Amount.Should().Be(quote.RefundAmount).And.Be(7.33m);
        refund.Rule.Should().Be(RefundRule.UpgradeUnusedDays);
        refund.Status.Should().Be(RefundStatus.Pending);
        refund.InitiatedByUserId.Should().Be(_ownerId);
        _bed.Db.SubscriptionRevenueEvents.Where(e => e.Type == RevenueEventType.Expansion).Should().ContainSingle();

        PokUpgrade upgrade = _bed.Db.PokUpgrades.AsNoTracking().Single();
        upgrade.Status.Should().Be(PokUpgradeStatus.Completed);
        upgrade.ReplacedCancelledAt.Should().Be(UtcNow);
        await _bed.Pok.Received(1).CreateSubscriptionAsync(Merchant, StudioPokPlan, StudioRef,
            CreatePokSubscriptionCheckoutHandler.CheckoutExpiresAfterMinutes, Arg.Any<CancellationToken>());
        await _bed.Pok.Received(1).ConfirmWithSavedCardAsync(Merchant, NewPokId, PokLifecycleTestBed.PokId, StudioRef, Arg.Any<CancellationToken>());
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>());
        _lastCommand!.SavedCardResult.Should().Be("charged");
        AuditMetadataBuilder.Build(_lastCommand).Should().Contain("\"savedCard\":\"charged\"");
    }

    [Fact]
    public async Task The_old_subscription_is_cancelled_only_after_the_new_one_is_charged()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);

        await Change(await Quote());

        Received.InOrder(() =>
        {
            _bed.Pok.CreateSubscriptionAsync(Merchant, StudioPokPlan, StudioRef, Arg.Any<int>(), Arg.Any<CancellationToken>());
            _bed.Pok.ConfirmWithSavedCardAsync(Merchant, NewPokId, PokLifecycleTestBed.PokId, StudioRef, Arg.Any<CancellationToken>());
            _bed.Pok.CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>());
        });
    }

    [Fact]
    public async Task A_charged_saved_card_is_confirmed_to_the_owner_by_email_with_the_plan_and_the_amount()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);

        await Change(await Quote());

        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.SavedCardChargedSubject("Studio (monthly)"),
            Arg.Is<string>(b => b.Contains("49.00 EUR") && b.Contains("3 December 2026") && b.Contains("card saved for your previous plan")),
            Arg.Any<CancellationToken>());
        _bed.Db.NotificationLogs.Count(n => n.Subject == "Your plan is now Studio (monthly)").Should().Be(1);
    }

    // ── not charged: POK's page for the same subscription ───────────────────────────────────────────────────

    [Theory]
    [InlineData(PokSavedCardOutcome.Declined, 400, 99553422L)]        // the bank declined
    [InlineData(PokSavedCardOutcome.Declined, 406, 99553412L)]        // 3-D Secure needed: the customer must be there
    [InlineData(PokSavedCardOutcome.CardUnavailable, 404, null)]      // "Card not found"
    [InlineData(PokSavedCardOutcome.CardUnavailable, null, null)]     // the current subscription has no saved card
    public async Task A_card_that_was_not_charged_changes_nothing_and_offers_POKs_page_for_the_same_subscription(
        PokSavedCardOutcome outcome, int? http, long? code)
    {
        Seed();
        PokAnswersTheCharge(outcome, http, code);
        PokNowSays("pending");

        PokPlanChangeResponse response = await Change(await Quote());

        response.Should().Be(new PokPlanChangeResponse("Upgrade", ConfirmUrl, null, PokSavedCardUpgrade.Failed));
        NothingChanged();
        await OldSubscriptionWasNotCancelled();
        await _bed.Pok.ReceivedWithAnyArgs(1).CreateSubscriptionAsync(default!, default!, default!, default, default);
        PokUpgrade upgrade = _bed.Db.PokUpgrades.AsNoTracking().Single();
        upgrade.Status.Should().Be(PokUpgradeStatus.Open, "paying on POK's page still completes this upgrade");
        upgrade.PokSubscriptionId.Should().Be(NewPokId);
        await _bed.Notifications.DidNotReceiveWithAnyArgs().SendEmailAsync(default!, default!, default!, default);
        _lastCommand!.SavedCardResult.Should().Be("failed");
    }

    [Fact]
    public async Task Paying_on_POKs_page_after_a_failed_saved_card_completes_the_same_upgrade_once()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Declined, 400, 99553422);
        PokNowSays("pending");
        await Change(await Quote());
        _bed.Db.ChangeTracker.Clear();
        PokNowSays("active");

        await ChargeEventArrives("evt-paid-on-page");

        Row().PokSubscriptionId.Should().Be(NewPokId);
        _bed.Db.SubscriptionRefunds.Should().ContainSingle();
        _bed.Db.SubscriptionInvoicePayments.Count(p => p.PokChargeId == "chg-new-1").Should().Be(1);
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>());
    }

    // ── no clear answer: POK's state decides ────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_timeout_where_POK_then_reports_the_subscription_active_completes_the_upgrade()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        PokNowSays("active");

        PokPlanChangeResponse response = await Change(await Quote());

        response.SavedCard.Should().Be(PokSavedCardUpgrade.Charged);
        response.ConfirmUrl.Should().BeNull();
        Row().PokSubscriptionId.Should().Be(NewPokId);
        _bed.Db.SubscriptionRefunds.Should().ContainSingle();
        await _bed.Pok.Received(1).ConfirmWithSavedCardAsync(Merchant, NewPokId, PokLifecycleTestBed.PokId, StudioRef, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task A_timeout_where_POK_then_reports_the_subscription_pending_offers_the_same_subscriptions_page_and_starts_no_other()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        PokNowSays("pending");

        PokPlanChangeResponse response = await Change(await Quote());

        response.Should().Be(new PokPlanChangeResponse("Upgrade", ConfirmUrl, null, PokSavedCardUpgrade.Failed));
        NothingChanged();
        await _bed.Pok.ReceivedWithAnyArgs(1).CreateSubscriptionAsync(default!, default!, default!, default, default);
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task A_timeout_where_POK_cannot_be_read_either_answers_503_leaves_the_upgrade_open_and_cancels_nothing()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        _bed.Pok.GetSubscriptionAsync(Merchant, NewPokId, Arg.Any<CancellationToken>()).ThrowsAsync(new ServiceUnavailableException("POK down"));

        Func<Task> act = async () => await Change(await Quote());

        (await act.Should().ThrowAsync<ServiceUnavailableException>()).WithMessage(PokSavedCardUpgrade.CouldNotConfirm);
        NothingChanged();
        _bed.Db.PokUpgrades.AsNoTracking().Single().Status.Should().Be(PokUpgradeStatus.Open, "the webhook job completes it if the card was charged");
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
        await _bed.Pok.ReceivedWithAnyArgs(1).CreateSubscriptionAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task The_webhook_completes_an_upgrade_whose_answer_was_lost()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        _bed.Pok.GetSubscriptionAsync(Merchant, NewPokId, Arg.Any<CancellationToken>()).ThrowsAsync(new ServiceUnavailableException("POK down"));
        Func<Task> act = async () => await Change(await Quote());
        await act.Should().ThrowAsync<ServiceUnavailableException>();
        _bed.Db.ChangeTracker.Clear();
        _bed.PokSays(NewSub("active"));

        await ChargeEventArrives("evt-after-lost-answer");

        Row().PokSubscriptionId.Should().Be(NewPokId);
        _bed.Db.SubscriptionRefunds.Should().ContainSingle();
        _bed.Db.SubscriptionInvoicePayments.Count(p => p.PokChargeId == "chg-new-1").Should().Be(1);
        _bed.Db.PokUpgrades.AsNoTracking().Single().Status.Should().Be(PokUpgradeStatus.Completed);
    }

    // ── a subscription that is neither active nor payable ───────────────────────────────────────────────────

    [Fact]
    public async Task An_expired_new_subscription_is_abandoned_and_replaced_by_one_fresh_checkout()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Declined, 410, 99553410);
        PokNowSays("expired");
        PokPlanChangeQuoteResponse quote = await Quote();

        PokPlanChangeResponse response = await Change(quote);

        response.Should().Be(new PokPlanChangeResponse("Upgrade", FreshConfirmUrl, null, PokSavedCardUpgrade.Failed));
        NothingChanged();
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
        _bed.Db.PokUpgrades.AsNoTracking().Single(u => u.PokSubscriptionId == NewPokId).Status.Should().Be(PokUpgradeStatus.Abandoned);
        PokUpgrade fresh = _bed.Db.PokUpgrades.AsNoTracking().Single(u => u.Status == PokUpgradeStatus.Open);
        fresh.PokSubscriptionId.Should().Be(FreshPokId);
        fresh.RefundAmount.Should().Be(quote.RefundAmount);
        fresh.RefundChargeId.Should().Be(quote.RefundChargeId!.Value);
        fresh.RequestedByUserId.Should().Be(_ownerId);
    }

    [Fact]
    public async Task A_new_subscription_left_past_due_is_cancelled_on_POK_before_a_fresh_checkout_so_it_is_never_charged_later()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        PokNowSays("past_due");

        PokPlanChangeResponse response = await Change(await Quote());

        response.ConfirmUrl.Should().Be(FreshConfirmUrl);
        Received.InOrder(() =>
        {
            _bed.Pok.CreateSubscriptionAsync(Merchant, StudioPokPlan, StudioRef, Arg.Any<int>(), Arg.Any<CancellationToken>());
            _bed.Pok.CancelSubscriptionAsync(Merchant, NewPokId, false, Arg.Any<CancellationToken>());
            _bed.Pok.CreateSubscriptionAsync(Merchant, StudioPokPlan, StudioRef, Arg.Any<int>(), Arg.Any<CancellationToken>());
        });
        await OldSubscriptionWasNotCancelled();
        _bed.Db.PokUpgrades.AsNoTracking().Count(u => u.Status == PokUpgradeStatus.Open).Should().Be(1);
    }

    [Fact]
    public async Task If_POK_will_not_cancel_such_a_subscription_no_second_one_is_started()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        PokNowSays("past_due");
        _bed.Pok.CancelSubscriptionAsync(Merchant, NewPokId, false, Arg.Any<CancellationToken>())
            .ThrowsAsync(new PokSubscriptionRequestRejectedException(409, null));

        Func<Task> act = async () => await Change(await Quote());

        (await act.Should().ThrowAsync<ServiceUnavailableException>()).WithMessage(PokSavedCardUpgrade.CouldNotConfirm);
        await _bed.Pok.ReceivedWithAnyArgs(1).CreateSubscriptionAsync(default!, default!, default!, default, default);
        _bed.Db.PokUpgrades.AsNoTracking().Single().Status.Should().Be(PokUpgradeStatus.Open);
        NothingChanged();
    }

    // ── the answer and the webhook, in both orders ──────────────────────────────────────────────────────────

    [Fact]
    public async Task Answer_first_then_the_webhook_records_one_payment_one_refund_and_one_revenue_event()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);
        await Change(await Quote());
        _bed.Db.ChangeTracker.Clear();
        _bed.PokSays(NewSub("active"));

        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CreatedEvent, pokPlanId: StudioPokPlan, pokSubscriptionId: NewPokId));
        await ChargeEventArrives("evt-charged-1");
        await ChargeEventArrives("evt-charged-1-again"); // POK sends an event again after a slow answer

        _bed.Db.SubscriptionInvoicePayments.Count(p => p.PokChargeId == "chg-new-1").Should().Be(1);
        _bed.Db.SubscriptionRefunds.Should().ContainSingle();
        _bed.Db.SubscriptionRevenueEvents.Where(e => e.Type == RevenueEventType.Expansion).Should().ContainSingle();
        _bed.Db.SubscriptionRevenueEvents.Where(e => e.Type == RevenueEventType.Churn).Should().BeEmpty();
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>());
        Row().PokSubscriptionId.Should().Be(NewPokId);
    }

    [Fact]
    public async Task Webhook_first_then_the_answer_records_one_payment_one_refund_and_one_revenue_event()
    {
        Seed();
        _bed.Pok.ConfirmWithSavedCardAsync(Merchant, NewPokId, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(async _ =>
            {
                // POK's events are processed before its HTTP answer reaches the request.
                _bed.PokSays(NewSub("active"));
                await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CreatedEvent, pokPlanId: StudioPokPlan, pokSubscriptionId: NewPokId));
                await ChargeEventArrives("evt-charged-first");
                return new PokSavedCardResult(PokSavedCardOutcome.Charged, NewSub("active"));
            });

        PokPlanChangeResponse response = await Change(await Quote());

        response.SavedCard.Should().Be(PokSavedCardUpgrade.Charged);
        response.Subscription!.PlanId.Should().Be(PokPlanCatalog.StudioPlanId);
        _bed.Db.SubscriptionInvoicePayments.Count(p => p.PokChargeId == "chg-new-1").Should().Be(1);
        _bed.Db.SubscriptionRefunds.Should().ContainSingle();
        _bed.Db.SubscriptionRevenueEvents.Where(e => e.Type == RevenueEventType.Expansion).Should().ContainSingle();
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>());
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail, "Your refund of 7.33 EUR",
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // ── two clicks, two tabs ────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task A_second_confirm_after_a_charged_one_is_refused_and_charges_nothing()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);
        PokPlanChangeQuoteResponse quote = await Quote();
        await Change(quote);
        _bed.Db.ChangeTracker.Clear();

        Func<Task> again = () => Change(quote);

        (await again.Should().ThrowAsync<BusinessRuleViolationException>()).WithMessage(PokPlanChanges.AlreadyOnPlan);
        await _bed.Pok.ReceivedWithAnyArgs(1).ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
        await _bed.Pok.ReceivedWithAnyArgs(1).CreateSubscriptionAsync(default!, default!, default!, default, default);
        _bed.Db.SubscriptionRefunds.Should().ContainSingle();
    }

    [Fact]
    public async Task A_second_confirm_of_the_same_change_within_five_minutes_gets_the_same_page_and_no_second_charge_attempt()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        PokNowSays("pending");
        PokPlanChangeQuoteResponse quote = await Quote();
        await Change(quote);
        _bed.Db.ChangeTracker.Clear();

        PokPlanChangeResponse second = await Change(quote);

        second.Should().Be(new PokPlanChangeResponse("Upgrade", ConfirmUrl, null, PokSavedCardUpgrade.Failed));
        await _bed.Pok.ReceivedWithAnyArgs(1).ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
        await _bed.Pok.ReceivedWithAnyArgs(1).CreateSubscriptionAsync(default!, default!, default!, default, default);
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
        _bed.Db.PokUpgrades.AsNoTracking().Single().Status.Should().Be(PokUpgradeStatus.Open);
    }

    [Fact]
    public async Task Another_change_within_five_minutes_is_refused_and_the_pending_subscription_is_never_cancelled()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        PokNowSays("pending");
        await Change(await Quote());
        _bed.Db.ChangeTracker.Clear();

        Func<Task> other = async () => await Change(await Quote(interval: BillingInterval.Yearly));

        (await other.Should().ThrowAsync<ConflictException>()).WithMessage(PokSavedCardUpgrade.StillSettling);
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
        await _bed.Pok.ReceivedWithAnyArgs(1).CreateSubscriptionAsync(default!, default!, default!, default, default);
        await _bed.Pok.ReceivedWithAnyArgs(1).ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
    }

    [Fact]
    public async Task After_five_minutes_a_new_confirm_cancels_the_old_pending_checkout_first_and_tries_the_card_once_more()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Declined, 400, 99553422);
        PokNowSays("pending");
        PokPlanChangeQuoteResponse quote = await Quote();
        await Change(quote);
        PokUpgrade first = _bed.Db.PokUpgrades.Single();
        first.CreatedAt = UtcNow.AddMinutes(-(PokSavedCardUpgrade.SettleMinutes + 1));
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();
        _bed.Pok.ConfirmWithSavedCardAsync(Merchant, FreshPokId, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new PokSavedCardResult(PokSavedCardOutcome.Charged, NewSub("active", FreshPokId)));

        PokPlanChangeResponse second = await Change(quote);

        second.SavedCard.Should().Be(PokSavedCardUpgrade.Charged);
        Received.InOrder(() =>
        {
            _bed.Pok.CreateSubscriptionAsync(Merchant, StudioPokPlan, StudioRef, Arg.Any<int>(), Arg.Any<CancellationToken>());
            _bed.Pok.CancelSubscriptionAsync(Merchant, NewPokId, false, Arg.Any<CancellationToken>());
            _bed.Pok.CreateSubscriptionAsync(Merchant, StudioPokPlan, StudioRef, Arg.Any<int>(), Arg.Any<CancellationToken>());
            _bed.Pok.ConfirmWithSavedCardAsync(Merchant, FreshPokId, PokLifecycleTestBed.PokId, StudioRef, Arg.Any<CancellationToken>());
        });
        _bed.Db.PokUpgrades.AsNoTracking().Single(u => u.PokSubscriptionId == NewPokId).Status.Should().Be(PokUpgradeStatus.Abandoned);
        Row().PokSubscriptionId.Should().Be(FreshPokId);
        _bed.Db.SubscriptionRefunds.Should().ContainSingle();
    }

    [Fact]
    public async Task An_open_upgrade_POK_already_reports_paid_blocks_a_new_one()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Unknown);
        PokNowSays("pending");
        PokPlanChangeQuoteResponse quote = await Quote();
        await Change(quote);
        _bed.Db.ChangeTracker.Clear();
        PokNowSays("active"); // the charge went through after all; the webhook hasn't been processed yet

        Func<Task> again = () => Change(quote);

        (await again.Should().ThrowAsync<BusinessRuleViolationException>()).WithMessage(PokSavedCardUpgrade.StillConfirming);
        await _bed.Pok.ReceivedWithAnyArgs(1).CreateSubscriptionAsync(default!, default!, default!, default, default);
        await _bed.Pok.ReceivedWithAnyArgs(1).ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
    }

    [Fact]
    public async Task An_upgrade_another_request_replaced_before_the_charge_is_stopped_and_POK_is_not_asked_to_charge()
    {
        Seed();
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);
        HookLogger hook = new("started for studio", () =>
        {
            _bed.Db.PokUpgrades.Single().Status = PokUpgradeStatus.Abandoned;
            _bed.Db.SaveChanges();
            _bed.Db.ChangeTracker.Clear();
        });

        Func<Task> act = async () => await Change(await Quote(), log: hook);

        (await act.Should().ThrowAsync<ConflictException>()).WithMessage(PokSavedCardUpgrade.Replaced);
        await _bed.Pok.DidNotReceiveWithAnyArgs().ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
        NothingChanged();
    }

    [Fact]
    public async Task A_stale_quote_is_refused_before_POK_is_called()
    {
        Seed();
        PokPlanChangeQuoteResponse quote = await Quote();

        Func<Task> stale = () => Change(quote with { RefundAmount = 8m });

        (await stale.Should().ThrowAsync<ConflictException>()).WithMessage(PokPlanChanges.QuoteChanged);
        await _bed.Pok.DidNotReceiveWithAnyArgs().CreateSubscriptionAsync(default!, default!, default!, default, default);
        await _bed.Pok.DidNotReceiveWithAnyArgs().ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
    }

    // ── whose card ──────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A second studio paying through POK on its own subscription, with its own charge.</summary>
    private Studio SeedOtherStudio(string pokSubscriptionId)
    {
        Studio other = new() { Id = Guid.NewGuid(), Name = "Other studio", Slug = $"s-{Guid.NewGuid():N}", Currency = "EUR" };
        Subscription subscription = new()
        {
            StudioId = other.Id,
            Status = SubscriptionStatus.Active,
            PlanId = PokPlanCatalog.SoloPlanId,
            BillingInterval = BillingInterval.Monthly,
            BilledUnitAmount = 22m,
            BilledQuantity = 1,
            BilledCurrency = "eur",
            PokSubscriptionId = pokSubscriptionId,
            PokMerchantId = Merchant,
            PokSubscriptionPlanId = _bed.SoloEurMonthly.Id,
            CurrentPeriodEnd = UtcNow.AddDays(10),
            GracePeriodEnd = UtcNow.AddDays(17),
        };
        _bed.Db.Studios.Add(other);
        _bed.Db.StudioBillingDetails.Add(BillingDetailsTestData.Complete(other.Id)); // RUN17: a paying studio has them
        _bed.Db.Subscriptions.Add(subscription);
        _bed.Db.SubscriptionInvoicePayments.Add(new SubscriptionInvoicePayment
        {
            SubscriptionId = subscription.Id,
            StudioId = other.Id,
            PokChargeId = "chg-other-1",
            AmountPaid = 22m,
            Currency = "eur",
            PaidAt = UtcNow.AddDays(-20),
            PeriodStart = UtcNow.AddDays(-20),
        });
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();
        return other;
    }

    [Fact]
    public async Task The_card_charged_is_always_the_one_of_the_callers_own_current_subscription_never_another_studios()
    {
        Seed();
        const string otherPokId = "poksub-other-9999";
        Studio other = SeedOtherStudio(otherPokId);
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);

        await Change(await Quote());

        await _bed.Pok.Received(1).ConfirmWithSavedCardAsync(Merchant, NewPokId, PokLifecycleTestBed.PokId, StudioRef, Arg.Any<CancellationToken>());
        await _bed.Pok.DidNotReceive().ConfirmWithSavedCardAsync(
            Arg.Any<string>(), Arg.Any<string>(), otherPokId, Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _bed.Pok.DidNotReceive().ConfirmWithSavedCardAsync(
            Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), other.Id.ToString(), Arg.Any<CancellationToken>());
        Subscription otherRow = _bed.Db.Subscriptions.AsNoTracking().Single(s => s.StudioId == other.Id);
        otherRow.PokSubscriptionId.Should().Be(otherPokId);
        otherRow.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        _bed.Db.SubscriptionRefunds.Should().OnlyContain(r => r.StudioId == _bed.Studio.Id);
    }

    [Fact]
    public async Task A_quote_made_for_one_studio_confirmed_as_another_is_rebuilt_for_the_caller_and_refused()
    {
        Seed();
        Studio other = SeedOtherStudio("poksub-other-9999");
        PokAnswersTheCharge(PokSavedCardOutcome.Charged);
        PokPlanChangeQuoteResponse quoteOfFirstStudio = await Quote();

        Func<Task> act = () => Change(quoteOfFirstStudio, studioId: other.Id);

        (await act.Should().ThrowAsync<ConflictException>()).WithMessage(PokPlanChanges.QuoteChanged);
        await _bed.Pok.DidNotReceiveWithAnyArgs().ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
        await _bed.Pok.DidNotReceiveWithAnyArgs().CreateSubscriptionAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task If_the_studios_current_subscription_changed_before_the_charge_the_card_is_not_charged()
    {
        Seed();
        PokNowSays("pending");
        HookLogger hook = new("started for studio", () =>
        {
            _bed.Db.Subscriptions.Single(s => s.StudioId == _bed.Studio.Id).PokSubscriptionId = "poksub-someone-elses";
            _bed.Db.SaveChanges();
            _bed.Db.ChangeTracker.Clear();
        });

        PokPlanChangeResponse response = await Change(await Quote(), log: hook);

        response.SavedCard.Should().Be(PokSavedCardUpgrade.Failed);
        response.ConfirmUrl.Should().Be(ConfirmUrl);
        await _bed.Pok.DidNotReceiveWithAnyArgs().ConfirmWithSavedCardAsync(default!, default!, default!, default!, default);
    }

    [Fact]
    public void A_plan_change_request_can_say_yes_or_no_to_the_saved_card_but_can_never_name_a_card_or_a_POK_id()
    {
        typeof(ChangePokPlanRequest).GetProperties().Select(p => (p.Name, p.PropertyType)).Should().BeEquivalentTo(new[]
        {
            (nameof(ChangePokPlanRequest.PlanId), typeof(Guid)),
            (nameof(ChangePokPlanRequest.BillingInterval), typeof(string)),
            (nameof(ChangePokPlanRequest.Kind), typeof(string)),
            (nameof(ChangePokPlanRequest.NewPrice), typeof(decimal)),
            (nameof(ChangePokPlanRequest.RefundAmount), typeof(decimal)),
            (nameof(ChangePokPlanRequest.RefundChargeId), typeof(Guid?)),
            (nameof(ChangePokPlanRequest.EffectiveAt), typeof(DateTime)),
            (nameof(ChangePokPlanRequest.SavedCardCharge), typeof(bool?)),
        });
    }

    [Fact]
    public void The_new_request_field_is_optional_for_the_validator()
    {
        ChangePokPlanValidator validator = new();
        ChangePokPlanRequest oldShape = new(PokPlanCatalog.StudioPlanId, "Monthly", "Upgrade", 49m, 7.33m, Guid.NewGuid(), UtcNow);

        validator.Validate(new ChangePokPlanCommand(Guid.NewGuid(), oldShape)).IsValid.Should().BeTrue();
        validator.Validate(new ChangePokPlanCommand(Guid.NewGuid(), oldShape with { SavedCardCharge = true })).IsValid.Should().BeTrue();
    }

    // ── logs ────────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData(PokSavedCardOutcome.Charged)]
    [InlineData(PokSavedCardOutcome.Declined)]
    [InlineData(PokSavedCardOutcome.Unknown)]
    public async Task The_saved_card_path_logs_the_studio_and_POK_ids_by_prefix_only_never_an_address(PokSavedCardOutcome outcome)
    {
        Seed();
        PokAnswersTheCharge(outcome, outcome == PokSavedCardOutcome.Declined ? 400 : null, outcome == PokSavedCardOutcome.Declined ? 99553422 : null);
        PokNowSays(outcome == PokSavedCardOutcome.Charged ? "active" : "pending");

        await Change(await Quote());

        _logs.Entries.Should().NotBeEmpty();
        _logs.Entries.Select(e => e.Message).Should().OnlyContain(m =>
            !m.Contains(NewPokId) && !m.Contains(PokLifecycleTestBed.PokId) && !m.Contains(PokLifecycleTestBed.OwnerEmail)
            && !m.Contains(Merchant) && !m.Contains("Test studio"));
        _logs.Entries.Should().Contain(e => e.Message.Contains(PokIds.Prefix(NewPokId)) && e.Message.Contains(_bed.Studio.Id.ToString()));
    }

    /// <summary>Runs <paramref name="then"/> once, when the first log line containing <paramref name="marker"/> is written:
    /// the one place between the upgrade row's commit and the charge where a test can act as "another request".</summary>
    private sealed class HookLogger(string marker, Action then) : ILogger<PokSavedCardUpgrade>
    {
        private bool _done;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (_done || !formatter(state, exception).Contains(marker))
                return;
            _done = true;
            then();
        }
    }
}
