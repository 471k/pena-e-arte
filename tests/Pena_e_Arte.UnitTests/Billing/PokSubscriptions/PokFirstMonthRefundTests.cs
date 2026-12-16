using FluentAssertions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Billing.PokSubscriptions;
using Pena_e_Arte.Application.Billing.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;
using static Pena_e_Arte.UnitTests.Billing.PokSubscriptions.PokCheckoutTestData;

namespace Pena_e_Arte.UnitTests.Billing.PokSubscriptions;

/// <summary>
/// W1 S4d (D21), dormant behind Billing:FirstMonthRefund:Enabled: a POK card studio cancelling during its first paid
/// period gets that first charge back in full, by bank transfer, once per studio, and the plan ends now. Off = the S4a/S4b
/// behaviour, unchanged.
/// </summary>
public class PokFirstMonthRefundTests
{
    private readonly PokLifecycleTestBed _bed = new();
    private readonly ICurrentUser _user = Substitute.For<ICurrentUser>();
    private readonly Guid _ownerId = Guid.NewGuid();

    public PokFirstMonthRefundTests() => _user.UserId.Returns(_ownerId);

    private async Task<CancellationQuoteResponse> Quote(IFirstMonthRefund firstMonth)
    {
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(_bed.Studio.Id);
        CancellationQuoteResponse quote = await new GetCancellationQuoteHandler(_bed.Db, tenant, _bed.Pok, _bed.Clock, firstMonth, _bed.Settings)
            .Handle(new GetCancellationQuoteQuery(), default);
        _bed.Db.ChangeTracker.Clear();
        return quote;
    }

    private async Task Cancel(IFirstMonthRefund firstMonth, CancellationQuoteResponse quote)
    {
        await new CancelMySubscriptionHandler(_bed.Db, _user, Substitute.For<ISender>(),
                _bed.Cancellation(), _bed.Clock, firstMonth, NullLogger<CancelMySubscriptionHandler>.Instance)
            .Handle(new CancelMySubscriptionCommand(_bed.Studio.Id,
                new CancelMySubscriptionRequest(quote.BillingInterval, quote.RefundAmount, quote.MonthsUsed, quote.AmountPaid, quote.InvoiceId)), default);
        _bed.Db.ChangeTracker.Clear();
    }

    private void PokCancelsNow() =>
        _bed.Pok.CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>())
            .Returns(PokLifecycleTestBed.Info("canceled", cycles: 1));

    private void PokCancelsAtPeriodEnd() =>
        _bed.Pok.CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, true, Arg.Any<CancellationToken>())
            .Returns(PokLifecycleTestBed.Info("active", cancelAtPeriodEnd: true));

    private Subscription Row() => _bed.Db.Subscriptions.AsNoTracking().Single(s => s.StudioId == _bed.Studio.Id);

    [Fact]
    public async Task Off_a_first_month_cancel_is_the_usual_monthly_cancel_at_the_period_end_with_no_refund()
    {
        _bed.SeedBilled();
        _bed.SeedCharge(22m, UtcNow.AddDays(-3), null);
        PokCancelsAtPeriodEnd();

        CancellationQuoteResponse quote = await Quote(FirstMonthRefundTestData.Off);
        await Cancel(FirstMonthRefundTestData.Off, quote);

        quote.Rule.Should().BeNull();
        quote.RefundAmount.Should().Be(0m);
        Row().CancelAtPeriodEnd.Should().BeTrue();
        Row().PokSubscriptionId.Should().Be(PokLifecycleTestBed.PokId);
        _bed.Db.SubscriptionRefunds.Should().BeEmpty();
    }

    [Fact]
    public async Task On_the_first_charge_comes_back_in_full_by_bank_transfer_and_the_plan_ends_now()
    {
        _bed.SeedBilled();
        SubscriptionInvoicePayment charge = _bed.SeedCharge(22m, UtcNow.AddDays(-3), null);
        PokCancelsNow();

        CancellationQuoteResponse quote = await Quote(FirstMonthRefundTestData.On);
        await Cancel(FirstMonthRefundTestData.On, quote);

        quote.Rule.Should().Be("FirstMonth");
        quote.RefundAmount.Should().Be(22m);
        quote.InvoiceId.Should().Be(charge.Id);
        quote.AccessEndDate.Should().Be(UtcNow);
        await _bed.Pok.Received(1).CancelSubscriptionAsync(Merchant, PokLifecycleTestBed.PokId, false, Arg.Any<CancellationToken>());
        Row().PlanId.Should().Be(_bed.FreePlanId);
        SubscriptionRefund refund = _bed.Db.SubscriptionRefunds.Single();
        refund.Rule.Should().Be(RefundRule.FirstMonth);
        refund.Amount.Should().Be(22m);
        refund.Method.Should().Be(RefundMethod.BankTransfer);
        refund.Status.Should().Be(RefundStatus.Pending);
        refund.InitiatedByUserId.Should().Be(_ownerId);
        await _bed.Notifications.Received(1).SendEmailAsync(PokLifecycleTestBed.OwnerEmail, "Your refund of 22.00 EUR",
            Arg.Any<string>(), Arg.Any<CancellationToken>());
    }

    // ── RUN8 HN4-FIX: a yearly plan's first payment comes back in full only within 30 days of that payment ──
    // Finance's done-when cases (10 Dec), with Finance's figures: yearly Solo 20,000 ALL (monthly reference 2,000),
    // and the launch-offer price 4,000 (reference 400). The bed's plans are in EUR; the rule doesn't read the currency.

    [Fact]
    public async Task On_a_yearly_first_charge_cancelled_on_day_29_comes_back_in_full_and_the_plan_ends_now()
    {
        _bed.SeedBilled(yearly: true);
        SubscriptionInvoicePayment charge = _bed.SeedCharge(20_000m, UtcNow.AddDays(-29), 2_000m);
        PokCancelsNow();

        CancellationQuoteResponse quote = await Quote(FirstMonthRefundTestData.On);
        await Cancel(FirstMonthRefundTestData.On, quote);

        quote.Rule.Should().Be("FirstMonth");
        quote.RefundAmount.Should().Be(20_000m, "the formula would give 20,000 − 1 × 2,000 = 18,000");
        quote.InvoiceId.Should().Be(charge.Id);
        quote.AccessEndDate.Should().Be(UtcNow);
        Row().PlanId.Should().Be(_bed.FreePlanId);
        SubscriptionRefund refund = _bed.Db.SubscriptionRefunds.Single();
        refund.Rule.Should().Be(RefundRule.FirstMonth);
        refund.Amount.Should().Be(20_000m);
    }

    [Fact]
    public async Task On_a_yearly_first_charge_cancelled_on_day_31_gets_the_yearly_formula_not_the_first_month()
    {
        _bed.SeedBilled(yearly: true);
        _bed.SeedCharge(20_000m, UtcNow.AddDays(-31), 2_000m);
        PokCancelsNow();

        CancellationQuoteResponse quote = await Quote(FirstMonthRefundTestData.On);
        await Cancel(FirstMonthRefundTestData.On, quote);

        quote.Rule.Should().BeNull();
        quote.BillingInterval.Should().Be("Yearly");
        quote.MonthsUsed.Should().Be(2);
        quote.RefundAmount.Should().Be(16_000m, "20,000 − 2 × 2,000");
        SubscriptionRefund refund = _bed.Db.SubscriptionRefunds.Single();
        refund.Rule.Should().Be(RefundRule.YearlyFormula);
        refund.Amount.Should().Be(16_000m);
        Row().PlanId.Should().Be(_bed.FreePlanId);
    }

    // RUN16 Phase 5 (counsel 4, clause 8A: "for a yearly plan, within 30 days of the first payment"): with the switch as
    // production sets it, a yearly plan cancelled 31 days after its first payment gets nothing under 8A.
    [Fact]
    public async Task With_the_production_switch_a_yearly_plan_past_30_days_gets_nothing_under_8A()
    {
        IFirstMonthRefund production = Architecture.FirstMonthRefundProductionSettingTests.ProductionSwitch();
        production.Enabled.Should().BeTrue();
        _bed.SeedBilled(yearly: true);
        _bed.SeedCharge(20_000m, UtcNow.AddDays(-31), 2_000m);
        PokCancelsNow();

        CancellationQuoteResponse quote = await Quote(production);
        await Cancel(production, quote);

        quote.Rule.Should().BeNull("8A's yearly window is 30 days");
        quote.RefundAmount.Should().Be(16_000m, "clause 8(b) instead: 20,000 − 2 × 2,000");
        _bed.Db.SubscriptionRefunds.Should().NotContain(r => r.Rule == RefundRule.FirstMonth);
    }

    [Fact]
    public async Task On_a_yearly_offer_price_cancelled_on_day_31_gets_the_formula_on_the_offer_reference()
    {
        _bed.SeedBilled(yearly: true);
        _bed.SeedCharge(4_000m, UtcNow.AddDays(-31), 400m);

        CancellationQuoteResponse quote = await Quote(FirstMonthRefundTestData.On);

        quote.Rule.Should().BeNull();
        quote.RefundAmount.Should().Be(3_200m, "4,000 − 2 × 400");
    }

    [Theory]
    [InlineData(0, "FirstMonth")]  // exactly 30 days after the payment: still inside
    [InlineData(1, null)]          // one second later: outside
    public async Task On_a_yearly_first_charge_the_30_day_window_includes_its_last_instant(int secondsPast, string? expectedRule)
    {
        _bed.SeedBilled(yearly: true);
        _bed.SeedCharge(20_000m, UtcNow.AddDays(-30).AddSeconds(-secondsPast), 2_000m);

        CancellationQuoteResponse quote = await Quote(FirstMonthRefundTestData.On);

        quote.Rule.Should().Be(expectedRule);
    }

    [Fact]
    public async Task On_a_monthly_first_charge_has_no_30_day_limit_its_first_period_is_its_window()
    {
        // A monthly plan with one charge 40 days ago (a renewal that never came, e.g. on a long period): unchanged by
        // the yearly limit, it still qualifies.
        _bed.SeedBilled();
        _bed.SeedCharge(2_000m, UtcNow.AddDays(-40), null);

        CancellationQuoteResponse quote = await Quote(FirstMonthRefundTestData.On);

        quote.Rule.Should().Be("FirstMonth");
        quote.RefundAmount.Should().Be(2_000m);
    }

    [Fact]
    public async Task Off_a_yearly_cancel_on_day_29_is_the_yearly_formula_the_switch_stays_off()
    {
        _bed.SeedBilled(yearly: true);
        _bed.SeedCharge(20_000m, UtcNow.AddDays(-29), 2_000m);

        CancellationQuoteResponse quote = await Quote(FirstMonthRefundTestData.Off);

        quote.Rule.Should().BeNull();
        quote.RefundAmount.Should().Be(18_000m, "20,000 − 1 × 2,000");
    }

    [Fact]
    public void The_window_rule_itself_yearly_30_days_monthly_unlimited()
    {
        SubscriptionInvoicePayment first = new() { PaidAt = UtcNow.AddDays(-30) };

        Pena_e_Arte.Application.Billing.CancellationQuotes.WithinFirstPaymentWindow(BillingInterval.Yearly, first, UtcNow)
            .Should().BeTrue();
        Pena_e_Arte.Application.Billing.CancellationQuotes.WithinFirstPaymentWindow(BillingInterval.Yearly, first, UtcNow.AddTicks(1))
            .Should().BeFalse();
        Pena_e_Arte.Application.Billing.CancellationQuotes.WithinFirstPaymentWindow(BillingInterval.Monthly, first, UtcNow.AddYears(1))
            .Should().BeTrue();
    }

    [Fact]
    public async Task On_after_a_second_charge_the_usual_rules_apply()
    {
        _bed.SeedBilled();
        _bed.SeedCharge(22m, UtcNow.AddDays(-33), null, id: "chg-0001");
        _bed.SeedCharge(22m, UtcNow.AddDays(-3), null, id: "chg-0002");

        CancellationQuoteResponse quote = await Quote(FirstMonthRefundTestData.On);

        quote.Rule.Should().BeNull();
        quote.RefundAmount.Should().Be(0m);
    }

    [Fact]
    public async Task On_a_studio_refunded_its_first_month_before_never_gets_it_twice_after_resubscribing()
    {
        Subscription seeded = _bed.SeedBilled();
        // The earlier first-month refund, on a charge of an earlier subscription period, and this studio's charges since
        // were pruned: only the new first charge is left, yet the studio-wide record still says "already refunded".
        SubscriptionInvoicePayment newCharge = _bed.SeedCharge(22m, UtcNow.AddDays(-3), null, id: "chg-new");
        _bed.Db.SubscriptionRefunds.Add(new SubscriptionRefund
        {
            SubscriptionId = seeded.Id,
            StudioId = _bed.Studio.Id,
            SubscriptionInvoicePaymentId = Guid.NewGuid(),
            Method = RefundMethod.BankTransfer,
            Amount = 22m,
            Currency = "eur",
            Rule = RefundRule.FirstMonth,
            Status = RefundStatus.Succeeded,
        });
        _bed.Db.SaveChanges();
        _bed.Db.ChangeTracker.Clear();

        CancellationQuoteResponse quote = await Quote(FirstMonthRefundTestData.On);

        quote.Rule.Should().BeNull();
        quote.InvoiceId.Should().NotBe(newCharge.Id);
    }

    [Fact]
    public async Task On_a_plan_already_set_to_end_keeps_the_ending_message_rather_than_offering_a_refund()
    {
        _bed.SeedBilled(s => s.CancelAtPeriodEnd = true);
        _bed.SeedCharge(22m, UtcNow.AddDays(-3), null);

        CancellationQuoteResponse quote = await Quote(FirstMonthRefundTestData.On);

        quote.Rule.Should().BeNull();
    }
}
