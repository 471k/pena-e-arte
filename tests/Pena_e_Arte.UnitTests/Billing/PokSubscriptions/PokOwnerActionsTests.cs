using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Billing.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Xunit;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokLifecycleTestBed;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

// W1 S3 Phases 2 and 4: the owner's card change and retry (R12, R13), the subscription read's POK states, and the
// return page's idempotency.
public class PokOwnerActionsTests
{
    private readonly PokLifecycleTestBed _bed = new();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();

    private void AsOwner() => _tenant.StudioId.Returns(_bed.Studio.Id);

    private RetryPokPaymentHandler Retry(BillingProvider provider = BillingProvider.Pok) => new(
        _bed.Db, _tenant, _bed.Pok, PokTestSettings.Pok(Merchant, provider), _bed.Sync(), NullLogger<RetryPokPaymentHandler>.Instance);

    private StartPokCardUpdateHandler Card(BillingProvider provider = BillingProvider.Pok) => new(
        _bed.Db, _tenant, _bed.Pok, PokTestSettings.Pok(Merchant, provider), NullLogger<StartPokCardUpdateHandler>.Instance);

    private void PastDue() => _bed.SeedBilled(s => { s.Status = SubscriptionStatus.PastDue; s.PastDueSince = UtcNow.AddDays(-1); });

    // ---- retry (R13) ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_paid_retry_makes_the_studio_active_and_records_Recovered()
    {
        PastDue();
        AsOwner();
        _bed.Pok.RetryChargeAsync(Merchant, PokId, Arg.Any<CancellationToken>())
            .Returns(new PokRetryChargeResult(Info("active", cycles: 2), Charged: true, FailureReason: null));
        _bed.PokSays(Info("active", cycles: 2, periodEnd: UtcNow.AddDays(30)));

        PokRetryPaymentResponse result = await Retry().Handle(new RetryPokPaymentCommand(), default);

        result.Charged.Should().BeTrue();
        result.Status.Should().Be("Active");
        result.Message.Should().BeNull();
        _bed.Db.ChangeTracker.Clear();
        (await _bed.Db.Subscriptions.SingleAsync()).Status.Should().Be(SubscriptionStatus.Active);
        (await _bed.Db.SubscriptionRevenueEvents.SingleAsync()).Type.Should().Be(RevenueEventType.Recovered);
    }

    [Fact]
    public async Task A_declined_retry_stays_past_due_with_a_fixed_message_never_the_banks_reason()
    {
        PastDue();
        AsOwner();
        _bed.Pok.RetryChargeAsync(Merchant, PokId, Arg.Any<CancellationToken>())
            .Returns(new PokRetryChargeResult(Info("past_due", cycles: 1), Charged: false, FailureReason: "INSUFFICIENT_FUND"));
        _bed.PokSays(Info("past_due", cycles: 1));

        PokRetryPaymentResponse result = await Retry().Handle(new RetryPokPaymentCommand(), default);

        result.Charged.Should().BeFalse();
        result.Status.Should().Be("PastDue");
        result.Message.Should().Be(RetryPokPaymentHandler.DeclinedMessage);
        (await _bed.Db.SubscriptionRevenueEvents.AnyAsync()).Should().BeFalse();
    }

    [Fact]
    public async Task Retry_applies_a_fresh_read_so_a_scheduled_cancel_survives_the_short_retry_answer()
    {
        _bed.SeedBilled(s => { s.Status = SubscriptionStatus.PastDue; s.PastDueSince = UtcNow.AddDays(-1); s.CancelAtPeriodEnd = true; });
        AsOwner();
        // POK's retry answer has no cancelAtPeriodEnd (parsed false); the GET has the truth.
        _bed.Pok.RetryChargeAsync(Merchant, PokId, Arg.Any<CancellationToken>())
            .Returns(new PokRetryChargeResult(Info("active", cycles: 2, cancelAtPeriodEnd: false), true, null));
        _bed.PokSays(Info("active", cycles: 2, cancelAtPeriodEnd: true));

        await Retry().Handle(new RetryPokPaymentCommand(), default);

        _bed.Db.ChangeTracker.Clear();
        (await _bed.Db.Subscriptions.SingleAsync()).CancelAtPeriodEnd.Should().BeTrue();
    }

    [Fact]
    public async Task Retry_is_refused_when_the_payment_is_not_overdue()
    {
        _bed.SeedBilled();
        AsOwner();

        Func<Task> act = () => Retry().Handle(new RetryPokPaymentCommand(), default);

        await act.Should().ThrowAsync<ConflictException>();
        await _bed.Pok.DidNotReceiveWithAnyArgs().RetryChargeAsync(default!, default!, default);
    }

    [Fact]
    public async Task A_retry_while_another_charge_runs_answers_a_clear_conflict()
    {
        PastDue();
        AsOwner();
        _bed.Pok.RetryChargeAsync(Merchant, PokId, Arg.Any<CancellationToken>())
            .ThrowsAsync(new PokSubscriptionRequestRejectedException(409, PokSubscriptionRequestRejectedException.ChargeInProgress));

        Func<Task> act = () => Retry().Handle(new RetryPokPaymentCommand(), default);

        (await act.Should().ThrowAsync<ConflictException>()).WithMessage("*already running*");
    }

    [Fact]
    public async Task In_None_mode_retry_is_refused_and_POK_is_never_called()
    {
        PastDue();
        AsOwner();

        Func<Task> act = () => Retry(BillingProvider.None).Handle(new RetryPokPaymentCommand(), default);

        await act.Should().ThrowAsync<PaidPlansUnavailableException>();
        await _bed.Pok.DidNotReceiveWithAnyArgs().RetryChargeAsync(default!, default!, default);
    }

    [Theory]
    [InlineData("INSUFFICIENT_FUND", "INSUFFICIENT_FUND")]
    [InlineData("Card of Jane Doe declined", "unrecognised")]
    [InlineData(null, "unrecognised")]
    public void Only_code_shaped_failure_reasons_are_logged(string? reason, string logged) =>
        RetryPokPaymentHandler.FailureCode(reason).Should().Be(logged);

    // ---- card (R12) ----------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(SubscriptionStatus.Active)]
    [InlineData(SubscriptionStatus.PastDue)]
    public async Task Update_card_returns_POKs_card_page_while_paying_by_card(SubscriptionStatus status)
    {
        _bed.SeedBilled(s => s.Status = status);
        AsOwner();
        _bed.Pok.StartCardUpdateAsync(Merchant, PokId, 30, Arg.Any<CancellationToken>())
            .Returns(Info("active") with { ConfirmUrl = "https://pay-staging.pokpay.io/card/abc" });

        PokCardUpdateResponse result = await Card().Handle(new StartPokCardUpdateCommand(), default);

        result.ConfirmUrl.Should().Be("https://pay-staging.pokpay.io/card/abc");
    }

    [Fact]
    public async Task Update_card_is_refused_for_a_checkout_that_never_activated()
    {
        _bed.SeedCheckoutOnly();
        AsOwner();

        Func<Task> act = () => Card().Handle(new StartPokCardUpdateCommand(), default);

        await act.Should().ThrowAsync<ConflictException>();
        await _bed.Pok.DidNotReceiveWithAnyArgs().StartCardUpdateAsync(default!, default!, default, default);
    }

    [Fact]
    public async Task In_None_mode_update_card_is_refused_and_POK_is_never_called()
    {
        _bed.SeedBilled();
        AsOwner();

        Func<Task> act = () => Card(BillingProvider.None).Handle(new StartPokCardUpdateCommand(), default);

        await act.Should().ThrowAsync<PaidPlansUnavailableException>();
        await _bed.Pok.DidNotReceiveWithAnyArgs().StartCardUpdateAsync(default!, default!, default, default);
    }

    // ---- the subscription read -----------------------------------------------------------------------------------------

    private async Task<SubscriptionResponse> Read() =>
        await new GetSubscriptionHandler(_bed.Db, _tenant, PokTestSettings.Pok(Merchant), _bed.Clock)
            .Handle(new GetSubscriptionQuery(), default);

    [Theory]
    [InlineData(SubscriptionStatus.Active, false, "active")]
    [InlineData(SubscriptionStatus.Active, true, "cancelling")]
    [InlineData(SubscriptionStatus.PastDue, false, "past_due")]
    public async Task The_read_names_the_POK_state(SubscriptionStatus status, bool cancelling, string expected)
    {
        _bed.SeedBilled(s => { s.Status = status; s.CancelAtPeriodEnd = cancelling; s.PastDueSince = status == SubscriptionStatus.PastDue ? UtcNow.AddDays(-1) : null; });
        AsOwner();

        SubscriptionResponse response = await Read();

        response.PokSubscriptionState.Should().Be(expected);
        response.PokBilled.Should().BeTrue();
        response.PastDueSince.Should().Be(status == SubscriptionStatus.PastDue ? UtcNow.AddDays(-1) : null);
    }

    // W1 S5a: the billing card shows what the studio is actually charged (an offer subscriber keeps the offer price
    // after the offer ends), so the read carries the billed amount; never for a studio not billed on POK.
    [Fact]
    public async Task The_read_carries_the_billed_POK_amount_only_while_billed_on_POK()
    {
        // An offer subscriber: billed 4.40 on the Solo EUR offer row (BilledBy compares the billed amount to that row's).
        PokSubscriptionPlan offer = PlanRow(PokPlanCatalog.SoloPlanId, BillingInterval.Monthly, "EUR", 4.40m, "pokplan-solo-eur-m-offer");
        offer.IsLaunchOffer = true;
        _bed.SeedBilled(s => { s.PokSubscriptionPlanId = offer.Id; s.BilledUnitAmount = 4.40m; });
        _bed.Db.PokSubscriptionPlans.Add(offer);
        await _bed.Db.SaveChangesAsync();
        AsOwner();

        SubscriptionResponse response = await Read();

        response.PokBilledAmount.Should().Be(4.40m);
        response.PokBilledCurrency.Should().Be("EUR");
    }

    [Fact]
    public async Task A_checkout_that_never_activated_has_no_billed_amount()
    {
        _bed.SeedCheckoutOnly();
        AsOwner();

        SubscriptionResponse response = await Read();

        response.PokBilledAmount.Should().BeNull();
        response.PokBilledCurrency.Should().BeNull();
    }

    [Fact]
    public async Task A_late_renewal_still_reads_active_not_pending()
    {
        _bed.SeedBilled(s => s.CurrentPeriodEnd = UtcNow.AddHours(-5)); // POK's billing run hasn't charged yet
        AsOwner();

        (await Read()).PokSubscriptionState.Should().Be("active");
    }

    [Fact]
    public async Task A_checkout_that_never_activated_still_reads_pending()
    {
        _bed.SeedCheckoutOnly();
        AsOwner();

        SubscriptionResponse response = await Read();
        response.PokSubscriptionState.Should().Be("pending");
        response.PokBilled.Should().BeFalse();
    }

    [Fact]
    public async Task A_cash_studio_with_a_card_switch_waiting_reads_active_but_is_not_billed_on_POK()
    {
        // Cash Solo EUR 25 (not the POK row's 22): the S2 switch is confirmed, the first card charge comes later.
        _bed.SeedBilled(s => s.BilledUnitAmount = 25m);
        AsOwner();

        SubscriptionResponse response = await Read();
        response.PokSubscriptionState.Should().Be("active");
        response.PokBilled.Should().BeFalse();
    }

    [Fact]
    public async Task A_studio_that_once_paid_by_Stripe_and_is_now_billed_on_POK_reads_as_POK()
    {
        // Rulings §2: nothing clears a stored StripeSubscriptionId (history since W9; old databases only).
        _bed.SeedBilled(s => { s.Status = SubscriptionStatus.PastDue; s.PastDueSince = UtcNow.AddDays(-1); s.StripeSubscriptionId = "sub_stripe_ended"; });
        AsOwner();

        SubscriptionResponse response = await Read();
        response.PokBilled.Should().BeTrue();
        response.PokSubscriptionState.Should().Be("past_due");
    }

    [Theory]
    [InlineData(null, 22, "Pok")]
    [InlineData("sub_stripe_ended", 22, "Pok")]     // old Stripe id, billed on the POK plan row
    [InlineData("sub_stripe_history", 25, "Cash")]  // W9: a stored Stripe id is ignored, so another price reads as cash (was "Stripe")
    [InlineData(null, 25, "Cash")]
    public void BilledBy_asks_POK_first_and_never_answers_Stripe(string? stripeId, int billedAmount, string expected)
    {
        PokSubscriptionPlan plan = new()
        {
            PlanId = PokPlanCatalog.SoloPlanId,
            BillingInterval = BillingInterval.Monthly,
            Currency = "EUR",
            Amount = 22m,
        };
        Subscription subscription = new()
        {
            Status = SubscriptionStatus.PastDue,
            PokSubscriptionId = PokId,
            PokSubscriptionPlanId = plan.Id,
            StripeSubscriptionId = stripeId,
            PlanId = plan.PlanId,
            BillingInterval = BillingInterval.Monthly,
            BilledUnitAmount = billedAmount,
            BilledCurrency = "eur",
        };

        PokSubscriptionStates.BilledBy(subscription, plan).Should().Be(expected);
        PokSubscriptionStates.KeepsAccessWhenPastDue(subscription, plan).Should().Be(expected == "Pok");
    }

    // ---- return page ---------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Finalize_answers_an_already_active_subscription_with_success_and_no_second_activation()
    {
        _bed.SeedBilled();
        AsOwner();
        _bed.PokSays(Info("active", cycles: 2));
        FinalizePokCheckoutHandler finalize = new(_bed.Db, _tenant, _bed.Pok, PokTestSettings.Pok(Merchant), _bed.Clock,
            _bed.Upgrades(), NullLogger<FinalizePokCheckoutHandler>.Instance);

        PokCheckoutStatusResponse result = await finalize.Handle(new FinalizePokCheckoutCommand(PokId), default);

        result.Status.Should().Be("active");
        (await _bed.Db.SubscriptionRevenueEvents.AnyAsync()).Should().BeFalse();
    }
}
