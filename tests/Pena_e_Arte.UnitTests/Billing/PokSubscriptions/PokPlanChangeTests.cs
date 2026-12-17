using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

/// <summary>
/// W1 S4c: changing a card plan paid through POK. Upgrade (D15): a new POK subscription paid in full; the switch, the
/// refund owed for the unused days and the old subscription's cancel happen only once it's active. Downgrade (S4-4): a
/// cancel at the period end with the new plan pending, then "confirm with your card" after the drop to Free.
/// The bed: Solo monthly EUR 22, period end 10 days after "now" (3 Dec 2026 12:00 UTC).
/// </summary>
public class PokPlanChangeTests
{
    private const string NewPokId = "poksub-upgrade-0001";
    private const string ConfirmUrl = "https://pok.example.test/confirm/upgrade";
    private readonly PokLifecycleTestBed _bed = new();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly ICurrentUser _owner = Substitute.For<ICurrentUser>();
    private readonly Guid _ownerId = Guid.NewGuid();
    private PokSubscriptionPlan _studioMonthly = null!;
    private PokSubscriptionPlan _studioYearly = null!;

    public PokPlanChangeTests() => _owner.UserId.Returns(_ownerId);

    private Subscription SeedSolo(Action<Subscription>? shape = null, bool yearly = false)
    {
        Subscription subscription = _bed.SeedBilled(shape, yearly);
        _tenant.StudioId.Returns(_bed.Studio.Id);
        _bed.Db.Plans.Add(new Plan { Id = PokPlanCatalog.StudioPlanId, Name = "Studio" });
        _studioMonthly = PlanRow(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly, "EUR", 49m, "pokplan-studio-eur-m");
        _studioYearly = PlanRow(PokPlanCatalog.StudioPlanId, BillingInterval.Yearly, "EUR", 490m, "pokplan-studio-eur-y");
        _bed.Db.PokSubscriptionPlans.AddRange(_studioMonthly, _studioYearly);
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();
        return subscription;
    }

    /// <summary>The studio on Studio monthly EUR 49 through POK instead (for downgrades).</summary>
    private void SeedStudioPlan()
    {
        SeedSolo();
        Subscription row = _bed.Db.Subscriptions.Single(s => s.StudioId == _bed.Studio.Id);
        row.PlanId = PokPlanCatalog.StudioPlanId;
        row.PokSubscriptionPlanId = _studioMonthly.Id;
        row.BilledUnitAmount = 49m;
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();
    }

    private Task<PokPlanChangeQuoteResponse> Quote(Guid planId, BillingInterval interval) =>
        new GetPokPlanChangeQuoteHandler(_bed.Db, _tenant, PokTestSettings.Pok(Merchant), LaunchOfferTestData.Off, _bed.Clock,
                _bed.SavedCard(false))
            .Handle(new GetPokPlanChangeQuoteQuery(planId, interval.ToString()), default);

    private Task<PokPlanChangeResponse> Change(PokPlanChangeQuoteResponse quote, decimal? refundOverride = null) =>
        new ChangePokPlanHandler(_bed.Db, _owner, _bed.Pok, PokTestSettings.Pok(Merchant), LaunchOfferTestData.Off,
                _bed.Cancellation(), _bed.Clock, NullLogger<ChangePokPlanHandler>.Instance, _bed.SavedCard(false),
                _bed.SavedCardUpgrade(PokTestSettings.Pok(Merchant), LaunchOfferTestData.Off))
            .Handle(new ChangePokPlanCommand(_bed.Studio.Id, new ChangePokPlanRequest(
                quote.PlanId, quote.BillingInterval, quote.Kind, quote.NewPrice, refundOverride ?? quote.RefundAmount,
                quote.RefundChargeId, quote.EffectiveAt)), default);

    private void PokCreatesCheckout() =>
        _bed.Pok.CreateSubscriptionAsync(Merchant, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub(NewPokId, "pending", confirmUrl: ConfirmUrl));

    private static PokSubscriptionInfo NewSub(string status) =>
        PokLifecycleTestBed.Info(status, cycles: status == "active" ? 1 : 0, periodEnd: UtcNow.AddMonths(1), id: NewPokId);

    /// <summary>Starts an upgrade Solo monthly → Studio monthly, with a 22 EUR charge whose period began 20 days ago.</summary>
    private async Task<PokPlanChangeQuoteResponse> StartUpgradeAsync()
    {
        SeedSolo();
        _bed.SeedCharge(22m, UtcNow.AddDays(-20), null);
        PokCreatesCheckout();
        PokPlanChangeQuoteResponse quote = await Quote(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly);
        await Change(quote);
        _bed.Db.ChangeTracker.Clear();
        return quote;
    }

    private Subscription Row() => _bed.Db.Subscriptions.AsNoTracking().Single(s => s.StudioId == _bed.Studio.Id);

    // RUN17 (D1): an upgrade charges now and a downgrade later; without invoice details neither starts, and POK is never asked.
    [Fact]
    public async Task A_plan_change_without_business_details_is_refused_before_POK_is_called()
    {
        SeedSolo();
        _bed.SeedCharge(22m, UtcNow.AddDays(-20), null);
        PokCreatesCheckout();
        PokPlanChangeQuoteResponse quote = await Quote(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly);
        _bed.Db.StudioBillingDetails.RemoveRange(_bed.Db.StudioBillingDetails);
        await _bed.Db.SaveChangesAsync();
        _bed.Pok.ClearReceivedCalls();

        Func<Task> act = () => Change(quote);

        await act.Should().ThrowAsync<BillingDetailsRequiredException>();
        _bed.Pok.ReceivedCalls().Should().BeEmpty();
        Row().PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
    }

    // ── the rules ────────────────────────────────────────────────────────────────────────────────────────────

    [Theory]
    [InlineData("solo", BillingInterval.Monthly, "studio", BillingInterval.Monthly, PokPlanChangeKind.Upgrade)]
    [InlineData("solo", BillingInterval.Monthly, "solo", BillingInterval.Yearly, PokPlanChangeKind.Upgrade)]
    [InlineData("solo", BillingInterval.Monthly, "plus", BillingInterval.Yearly, PokPlanChangeKind.Upgrade)]
    [InlineData("studio", BillingInterval.Monthly, "solo", BillingInterval.Monthly, PokPlanChangeKind.Downgrade)]
    [InlineData("solo", BillingInterval.Yearly, "solo", BillingInterval.Monthly, PokPlanChangeKind.Downgrade)]
    [InlineData("solo", BillingInterval.Yearly, "plus", BillingInterval.Monthly, PokPlanChangeKind.Downgrade)] // yearly → monthly waits
    [InlineData("studio", BillingInterval.Yearly, "solo", BillingInterval.Yearly, PokPlanChangeKind.Downgrade)]
    [InlineData("studio", BillingInterval.Monthly, "solo", BillingInterval.Yearly, PokPlanChangeKind.Downgrade)]
    public void Upgrades_are_higher_plans_or_monthly_to_yearly_and_yearly_to_monthly_always_waits(
        string from, BillingInterval fromInterval, string to, BillingInterval toInterval, PokPlanChangeKind expected) =>
        PokPlanChanges.Classify(Tier(from), fromInterval, Tier(to), toInterval).Should().Be(expected);

    [Fact]
    public void The_same_plan_and_interval_is_no_change() =>
        PokPlanChanges.Classify(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, PokPlanCatalog.SoloPlanId, BillingInterval.Monthly)
            .Should().BeNull();

    private static Guid Tier(string name) => name switch
    {
        "solo" => PokPlanCatalog.SoloPlanId,
        "studio" => PokPlanCatalog.StudioPlanId,
        _ => PokPlanCatalog.StudioPlusPlanId,
    };

    [Theory]
    [InlineData("eur", 22, 10.0, 7.33)]   // 22 × 10 ÷ 30 = 7.333… → down to the cent
    [InlineData("all", 2000, 10.0, 666)]  // 2000 × 10 ÷ 30 = 666.67 → down to the whole lek
    [InlineData("eur", 22, 10.9, 7.33)]   // a part day left isn't an unused day
    [InlineData("eur", 22, 0.5, 0)]       // the last day: nothing unused
    [InlineData("all", 4500, 29.99, 4350)] // 29 unused days of 30
    public void Monthly_unused_days_refund_is_paid_times_unused_days_over_period_days_rounded_down(
        string currency, double paid, double daysLeft, double expected)
    {
        Subscription subscription = new() { BillingInterval = BillingInterval.Monthly, CurrentPeriodEnd = UtcNow.AddDays(daysLeft) };
        SubscriptionInvoicePayment charge = new()
        {
            AmountPaid = (decimal)paid,
            Currency = currency,
            PeriodStart = subscription.CurrentPeriodEnd.AddDays(-30),
        };

        PokUpgradeRefund? refund = PokPlanChanges.UpgradeRefund(subscription, charge, UtcNow);

        refund!.Amount.Should().Be((decimal)expected);
        refund.Rule.Should().Be(RefundRule.UpgradeUnusedDays);
        refund.DaysInPeriod.Should().Be(30);
    }

    [Fact]
    public void A_yearly_current_plan_uses_the_yearly_formula_and_refuses_without_its_inputs()
    {
        Subscription subscription = new() { BillingInterval = BillingInterval.Yearly, CurrentPeriodEnd = UtcNow.AddMonths(9) };
        SubscriptionInvoicePayment charge = new()
        {
            AmountPaid = 220m,
            Currency = "eur",
            PeriodStart = UtcNow.AddMonths(-2).AddDays(-10),
            MonthlyReferencePrice = 22m,
        };

        PokUpgradeRefund? refund = PokPlanChanges.UpgradeRefund(subscription, charge, UtcNow);

        refund!.Amount.Should().Be(154m, "220 − 3 started months × 22");
        refund.Rule.Should().Be(RefundRule.YearlyFormula);
        refund.MonthsUsed.Should().Be(3);
        PokPlanChanges.UpgradeRefund(subscription, new SubscriptionInvoicePayment { AmountPaid = 220m, Currency = "eur" }, UtcNow)
            .Should().BeNull();
    }

    // ── upgrade ──────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public async Task The_upgrade_quote_shows_the_new_price_in_full_and_the_unused_days_refund_on_the_current_charge()
    {
        SeedSolo();
        SubscriptionInvoicePayment charge = _bed.SeedCharge(22m, UtcNow.AddDays(-20), null);

        PokPlanChangeQuoteResponse quote = await Quote(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly);

        quote.Kind.Should().Be("Upgrade");
        quote.NewPrice.Should().Be(49m);
        quote.Currency.Should().Be("EUR");
        quote.RefundAmount.Should().Be(7.33m);
        quote.RefundRule.Should().Be("UpgradeUnusedDays");
        quote.RefundChargeId.Should().Be(charge.Id);
        quote.UnusedDays.Should().Be(10);
        quote.DaysInPeriod.Should().Be(30);
    }

    [Fact]
    public async Task Starting_an_upgrade_opens_a_new_checkout_and_changes_nothing_else_yet()
    {
        PokPlanChangeQuoteResponse quote = await StartUpgradeAsync();

        await _bed.Pok.Received(1).CreateSubscriptionAsync(Merchant, "pokplan-studio-eur-m", _bed.Studio.Id.ToString(),
            CreatePokSubscriptionCheckoutHandler.CheckoutExpiresAfterMinutes, Arg.Any<CancellationToken>());
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
        Subscription row = Row();
        row.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        row.PokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId);
        PokUpgrade upgrade = _bed.Db.PokUpgrades.Single();
        upgrade.Status.Should().Be(PokUpgradeStatus.Open);
        upgrade.PokSubscriptionId.Should().Be(NewPokId);
        upgrade.ReplacedPokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId);
        upgrade.RefundAmount.Should().Be(quote.RefundAmount);
        upgrade.RefundChargeId.Should().Be(quote.RefundChargeId!.Value);
        upgrade.RequestedByUserId.Should().Be(_ownerId);
        _bed.Db.SubscriptionRefunds.Should().BeEmpty();
    }

    [Fact]
    public async Task The_upgrade_answers_with_POKs_checkout_page()
    {
        SeedSolo();
        _bed.SeedCharge(22m, UtcNow.AddDays(-20), null);
        PokCreatesCheckout();

        PokPlanChangeResponse response = await Change(await Quote(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly));

        response.Kind.Should().Be("Upgrade");
        response.ConfirmUrl.Should().Be(ConfirmUrl);
    }

    [Fact]
    public async Task A_stale_quote_is_refused_before_POK_is_called()
    {
        SeedSolo();
        _bed.SeedCharge(22m, UtcNow.AddDays(-20), null);
        PokPlanChangeQuoteResponse quote = await Quote(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly);

        Func<Task> stale = () => Change(quote, refundOverride: 8m);

        (await stale.Should().ThrowAsync<ConflictException>()).WithMessage(PokPlanChanges.QuoteChanged);
        await _bed.Pok.DidNotReceiveWithAnyArgs().CreateSubscriptionAsync(default!, default!, default!, default, default);
    }

    [Fact]
    public async Task A_plan_already_ending_or_past_due_cannot_be_changed()
    {
        SeedSolo(s => s.CancelAtPeriodEnd = true);
        Func<Task> ending = () => Quote(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly);
        await ending.Should().ThrowAsync<ConflictException>();

        Subscription row = _bed.Db.Subscriptions.Single(s => s.StudioId == _bed.Studio.Id);
        row.CancelAtPeriodEnd = false;
        row.Status = SubscriptionStatus.PastDue;
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();
        Func<Task> pastDue = () => Quote(PokPlanCatalog.StudioPlanId, BillingInterval.Monthly);
        (await pastDue.Should().ThrowAsync<BusinessRuleViolationException>()).WithMessage(PokPlanChanges.NeedsActivePlan);
    }

    [Fact]
    public async Task An_upgrades_payment_is_confirmed_by_email_with_the_new_plan()
    {
        await StartUpgradeAsync();
        _bed.PokSays(NewSub("active"));

        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.ChargedEvent,
            rawBody: PokLifecycleTestBed.ChargedBody("chg-upgrade-1", 49m), pokPlanId: "pokplan-studio-eur-m", pokSubscriptionId: NewPokId));

        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            "Payment received: 49.00 EUR for TattooOS Studio (monthly)",
            Arg.Is<string>(b => b.Contains("Your plan renews on 3 January 2027")), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Paying_the_new_plan_switches_the_studio_records_the_refund_owed_and_cancels_the_old_subscription()
    {
        await StartUpgradeAsync();
        _bed.PokSays(NewSub("active"));

        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CreatedEvent, pokSubscriptionId: NewPokId));

        Subscription row = Row();
        row.PlanId.Should().Be(PokPlanCatalog.StudioPlanId);
        row.PokSubscriptionId.Should().Be(NewPokId);
        row.PokSubscriptionPlanId.Should().Be(_studioMonthly.Id);
        row.BilledUnitAmount.Should().Be(49m);
        row.CurrentPeriodEnd.Should().Be(UtcNow.AddMonths(1));
        row.Status.Should().Be(SubscriptionStatus.Active);

        SubscriptionRefund refund = _bed.Db.SubscriptionRefunds.Single();
        refund.Method.Should().Be(RefundMethod.BankTransfer);
        refund.Status.Should().Be(RefundStatus.Pending);
        refund.Amount.Should().Be(7.33m);
        refund.Rule.Should().Be(RefundRule.UpgradeUnusedDays);
        refund.InitiatedByUserId.Should().Be(_ownerId);

        _bed.Db.SubscriptionRevenueEvents.Where(e => e.Type == RevenueEventType.Expansion).Should().ContainSingle();
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>());
        PokUpgrade upgrade = _bed.Db.PokUpgrades.Single();
        upgrade.Status.Should().Be(PokUpgradeStatus.Completed);
        upgrade.ReplacedCancelledAt.Should().Be(UtcNow);
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail, "Your refund of 7.33 EUR",
            Arg.Is<string>(b => b.Contains("You moved to a higher plan")), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData("ALL", "ALL", RevenueEventType.Expansion)]
    [InlineData("EUR", "ALL", RevenueEventType.CurrencyChange)]
    public async Task An_upgrade_to_a_lek_plan_is_in_the_revenue_history_in_lek(
        string from, string to, RevenueEventType expected)
    {
        await StartUpgradeAsync();
        Subscription solo = await _bed.Db.Subscriptions.SingleAsync(s => s.StudioId == _bed.Studio.Id);
        (solo.BilledCurrency, solo.BilledUnitAmount) = (from.ToLowerInvariant(), 2000m);
        PokSubscriptionPlan bought = await _bed.Db.PokSubscriptionPlans.SingleAsync(p => p.Id == _studioMonthly.Id);
        (bought.Currency, bought.Amount) = (to, 4000m);
        await _bed.Db.SaveChangesAsync();
        _bed.Db.ChangeTracker.Clear();
        _bed.PokSays(NewSub("active"));

        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CreatedEvent, pokSubscriptionId: NewPokId));

        SubscriptionRevenueEvent row = await _bed.Db.SubscriptionRevenueEvents.AsNoTracking().SingleAsync();
        row.Type.Should().Be(expected);
        (row.MrrBefore, row.MrrAfter, row.Currency).Should().Be((2000m, 4000m, "all"));
        row.PreviousCurrency.Should().Be(from == to ? null : "eur");
    }

    [Fact]
    public async Task The_old_subscriptions_canceled_event_after_the_switch_never_drops_the_studio_to_Free()
    {
        await StartUpgradeAsync();
        _bed.PokSays(NewSub("active"));
        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CreatedEvent, pokSubscriptionId: NewPokId));
        _bed.PokSays(PokLifecycleTestBed.Info("canceled", cycles: 3));

        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CanceledEvent, status: "canceled"));

        Subscription row = Row();
        row.PlanId.Should().Be(PokPlanCatalog.StudioPlanId);
        row.PokSubscriptionId.Should().Be(NewPokId);
        _bed.Db.SubscriptionRevenueEvents.Where(e => e.Type == RevenueEventType.Churn).Should().BeEmpty();
        await _bed.Notifications.DidNotReceive().SendEmailAsync(Arg.Any<string>(), PokBillingEmails.NowOnFreeSubject,
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_return_page_and_the_webhook_together_complete_the_upgrade_once()
    {
        await StartUpgradeAsync();
        _bed.PokSays(NewSub("active"));
        FinalizePokCheckoutHandler finalize = new(_bed.Db, _tenant, _bed.Pok, PokTestSettings.Pok(Merchant), _bed.Clock,
            _bed.Upgrades(), NullLogger<FinalizePokCheckoutHandler>.Instance);

        PokCheckoutStatusResponse page = await finalize.Handle(new FinalizePokCheckoutCommand(NewPokId), default);
        _bed.Db.ChangeTracker.Clear();
        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CreatedEvent, pokSubscriptionId: NewPokId));

        page.Status.Should().Be("active");
        page.Subscription!.PlanId.Should().Be(PokPlanCatalog.StudioPlanId);
        _bed.Db.SubscriptionRefunds.Should().ContainSingle();
        _bed.Db.SubscriptionRevenueEvents.Where(e => e.Type == RevenueEventType.Expansion).Should().ContainSingle();
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Another_studios_upgrade_checkout_answers_like_not_found()
    {
        await StartUpgradeAsync();
        ICurrentTenant other = Substitute.For<ICurrentTenant>();
        Guid otherStudio = Guid.NewGuid();
        other.StudioId.Returns(otherStudio);
        _bed.Db.Subscriptions.Add(new Subscription { StudioId = otherStudio, Status = SubscriptionStatus.Active, CurrentPeriodEnd = UtcNow.AddDays(5) });
        _bed.Db.SaveChanges();
        FinalizePokCheckoutHandler finalize = new(_bed.Db, other, _bed.Pok, PokTestSettings.Pok(Merchant), _bed.Clock,
            _bed.Upgrades(), NullLogger<FinalizePokCheckoutHandler>.Instance);

        Func<Task> peek = () => finalize.Handle(new FinalizePokCheckoutCommand(NewPokId), default);

        await peek.Should().ThrowAsync<NotFoundException>();
        await _bed.Pok.DidNotReceive().GetSubscriptionAsync(Arg.Any<string>(), NewPokId, Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task An_abandoned_checkout_changes_nothing()
    {
        await StartUpgradeAsync();
        _bed.PokSays(NewSub("expired"));

        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.ExpiredEvent, status: "expired", pokSubscriptionId: NewPokId));

        Subscription row = Row();
        row.PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        row.PokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId);
        _bed.Db.PokUpgrades.Single().Status.Should().Be(PokUpgradeStatus.Abandoned);
        _bed.Db.SubscriptionRefunds.Should().BeEmpty();
        await _bed.Pok.DidNotReceiveWithAnyArgs().CancelSubscriptionAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task POK_not_answering_the_old_cancel_keeps_the_switch_and_queues_the_retry()
    {
        await StartUpgradeAsync();
        _bed.PokSays(NewSub("active"));
        _bed.Pok.CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>())
            .ThrowsAsync(new ServiceUnavailableException("POK down"));

        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CreatedEvent, pokSubscriptionId: NewPokId));

        Row().PokSubscriptionId.Should().Be(NewPokId);
        PokUpgrade upgrade = _bed.Db.PokUpgrades.Single();
        upgrade.ReplacedCancelledAt.Should().BeNull();
        _bed.Jobs.Received(1).EnqueuePokCancelReplacedSubscription(upgrade.Id);

        _bed.Pok.CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>())
            .Returns(PokLifecycleTestBed.Info("canceled", cycles: 1));
        await new CancelReplacedPokSubscriptionHandler(_bed.Upgrades())
            .Handle(new CancelReplacedPokSubscriptionCommand(upgrade.Id), default);
        _bed.Db.ChangeTracker.Clear();
        _bed.Db.PokUpgrades.Single().ReplacedCancelledAt.Should().Be(UtcNow);
    }

    [Fact]
    public async Task Starting_a_second_upgrade_cancels_the_first_open_checkout_on_POK()
    {
        await StartUpgradeAsync();
        _bed.PokSays(NewSub("pending"));
        _bed.Pok.CreateSubscriptionAsync(Merchant, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(PokSub("poksub-upgrade-0002", "pending", confirmUrl: ConfirmUrl));

        await Change(await Quote(PokPlanCatalog.StudioPlanId, BillingInterval.Yearly));

        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, NewPokId, false, Arg.Any<CancellationToken>());
        _bed.Db.PokUpgrades.AsNoTracking().Single(u => u.PokSubscriptionId == NewPokId).Status.Should().Be(PokUpgradeStatus.Abandoned);
        _bed.Db.PokUpgrades.AsNoTracking().Single(u => u.PokSubscriptionId == "poksub-upgrade-0002").Status.Should().Be(PokUpgradeStatus.Open);
    }

    // ── downgrade ────────────────────────────────────────────────────────────────────────────────────────────

    private async Task ScheduleDowngradeAsync()
    {
        SeedStudioPlan();
        _bed.Pok.CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, true, Arg.Any<CancellationToken>())
            .Returns(PokLifecycleTestBed.Info("active", cancelAtPeriodEnd: true));
        PokPlanChangeQuoteResponse quote = await Quote(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly);
        quote.Kind.Should().Be("Downgrade");
        quote.EffectiveAt.Should().Be(UtcNow.AddDays(10));
        quote.RefundAmount.Should().Be(0m);
        await Change(quote);
        _bed.Db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task A_downgrade_cancels_on_POK_at_the_period_end_with_the_new_plan_pending_and_says_so()
    {
        await ScheduleDowngradeAsync();

        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, true, Arg.Any<CancellationToken>());
        Subscription row = Row();
        row.CancelAtPeriodEnd.Should().BeTrue();
        row.PlanId.Should().Be(PokPlanCatalog.StudioPlanId, "the current plan runs to the period end");
        row.PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        row.PendingBillingInterval.Should().Be(BillingInterval.Monthly);
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PlanChangeScheduledSubject("Solo (monthly)", UtcNow.AddDays(10)), Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task At_the_period_end_the_studio_moves_to_Free_keeps_the_pending_plan_and_is_asked_to_confirm_it()
    {
        await ScheduleDowngradeAsync();
        _bed.PokSays(PokLifecycleTestBed.Info("canceled", cycles: 1));

        await _bed.RunAsync(_bed.StoreEvent(ProcessPokSubscriptionEventHandler.CanceledEvent, status: "canceled"));

        Subscription row = Row();
        row.PlanId.Should().Be(_bed.FreePlanId);
        row.PokSubscriptionId.Should().BeNull();
        row.PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);
        row.PendingBillingInterval.Should().Be(BillingInterval.Monthly);
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PlanReadySubject("Solo (monthly)"), Arg.Any<string>(), Arg.Any<CancellationToken>());
        await _bed.Notifications.DidNotReceive().SendEmailAsync(Arg.Any<string>(), PokBillingEmails.NowOnFreeSubject,
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Confirming_the_pending_plan_with_a_card_clears_it()
    {
        Subscription seeded = SeedSolo(s =>
        {
            s.PendingPlanId = PokPlanCatalog.SoloPlanId;
            s.PendingBillingInterval = BillingInterval.Monthly;
            s.Status = SubscriptionStatus.Active;
            s.PlanId = _bed.FreePlanId;
            s.BilledUnitAmount = 0m;
        });

        PokActivationResult result = await PokActivation.ActivateAsync(_bed.Db, seeded.StudioId,
            PokLifecycleTestBed.Info("active"), _bed.Clock, "test", NullLogger.Instance, default);

        result.Outcome.Should().Be(PokActivationOutcome.Activated);
        _bed.Db.ChangeTracker.Clear();
        Row().PendingPlanId.Should().BeNull();
        Row().PlanId.Should().Be(PokPlanCatalog.SoloPlanId);
    }

    [Fact]
    public async Task Keep_current_plan_is_refused_for_a_scheduled_POK_change_because_POK_cannot_undo_it()
    {
        await ScheduleDowngradeAsync();

        Func<Task> keep = () => new CancelPlanChangeHandler(_bed.Db, _tenant,
            NullLogger<CancelPlanChangeHandler>.Instance).Handle(new CancelPlanChangeCommand(), default);

        (await keep.Should().ThrowAsync<ConflictException>()).WithMessage("POK can't undo*");
        Row().PendingPlanId.Should().Be(PokPlanCatalog.SoloPlanId);
    }

    // ── reminders ────────────────────────────────────────────────────────────────────────────────────────────

    private Task<int> Remind() => new SendPokPlanChangeRemindersHandler(_bed.Db, _bed.Notifications, _bed.Clock,
        NullLogger<SendPokPlanChangeRemindersHandler>.Instance).Handle(new SendPokPlanChangeRemindersCommand(), default);

    private void Scheduled(TimeSpan left) => SeedSolo(s =>
    {
        s.CancelAtPeriodEnd = true;
        s.PendingPlanId = PokPlanCatalog.SoloPlanId;
        s.PendingBillingInterval = BillingInterval.Yearly;
        s.CurrentPeriodEnd = UtcNow + left;
    });

    [Fact]
    public async Task A_week_before_the_change_one_reminder_goes_out_once()
    {
        Scheduled(TimeSpan.FromDays(6.5));

        int first = await Remind();
        int second = await Remind();

        first.Should().Be(1);
        second.Should().Be(0);
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PlanChangeReminderSubject("Solo (yearly)", UtcNow.AddDays(6.5), tomorrow: false),
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task The_day_before_the_change_the_tomorrow_reminder_goes_out()
    {
        Scheduled(TimeSpan.FromHours(20));

        (await Remind()).Should().Be(1);

        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail,
            PokBillingEmails.PlanChangeReminderSubject("Solo (yearly)", UtcNow.AddHours(20), tomorrow: true),
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    [Theory]
    [InlineData(3.0)]  // between the two reminders
    [InlineData(8.0)]  // more than a week ahead
    public async Task No_reminder_outside_the_two_windows(double daysLeft)
    {
        Scheduled(TimeSpan.FromDays(daysLeft));

        (await Remind()).Should().Be(0);
    }

    [Fact]
    public async Task A_plain_cancellation_gets_no_change_reminder()
    {
        SeedSolo(s => { s.CancelAtPeriodEnd = true; s.CurrentPeriodEnd = UtcNow.AddDays(6.5); });

        (await Remind()).Should().Be(0);
    }

    // ── audit ────────────────────────────────────────────────────────────────────────────────────────────────

    [Fact]
    public void The_change_is_audited_as_what_it_is_with_amounts_and_no_POK_id()
    {
        ChangePokPlanCommand up = new(Guid.NewGuid(), new ChangePokPlanRequest(PokPlanCatalog.StudioPlanId, "Monthly", "Upgrade", 49m, 7.33m, Guid.NewGuid(), UtcNow));
        ChangePokPlanCommand down = up with { Request = up.Request with { Kind = "Downgrade" } };

        up.AuditAction.Should().Be(AuditActions.SubscriptionUpgradeStartedOnPok);
        down.AuditAction.Should().Be(AuditActions.SubscriptionDowngradeScheduledOnPok);
        string metadata = Pena_e_Arte.Application.Common.AuditMetadataBuilder.Build(up)!;
        metadata.Should().Contain("7.33").And.Contain("49").And.NotContain("poksub");
    }
}
