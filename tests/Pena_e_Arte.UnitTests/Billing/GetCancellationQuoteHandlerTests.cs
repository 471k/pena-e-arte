using FluentAssertions;
using NSubstitute;
using Pena_e_Arte.Application.Billing.Queries;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing;

public class GetCancellationQuoteHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentTenant _tenant = Substitute.For<ICurrentTenant>();
    private readonly Guid _studioId = Guid.NewGuid();

    public GetCancellationQuoteHandlerTests() => _tenant.StudioId.Returns(_studioId);

    private GetCancellationQuoteHandler CreateSut() => new(_db, _tenant, Substitute.For<IPokSubscriptionClient>(), TimeProvider.System, FirstMonthRefundTestData.Off, TestPokCancellation.PokMode());

    [Fact]
    public async Task Handle_PaidMonthlyRowWithAStoredStripeId_IsACashPlan_ZeroRefund_EndingAtThePeriodEnd()
    {
        // W9: a stored Stripe subscription id is history; a paid row that carries one is quoted as a cash plan.
        Guid subId = await SeedSubscription(BillingInterval.Monthly, "sub_monthly");
        await SetBilled(subId, 59m);

        CancellationQuoteResponse result = await CreateSut().Handle(new GetCancellationQuoteQuery(), default);

        result.BillingInterval.Should().Be("Monthly");
        result.RefundAmount.Should().Be(0m);
        result.MonthsUsed.Should().BeNull();
        result.InvoiceId.Should().BeNull();
        result.AccessEndDate.Should().BeCloseTo(DateTime.UtcNow.AddDays(10), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Handle_NoStripeNothingBilled_ReturnsZeroRefundQuote_EndingToday()
    {
        await SeedSubscription(BillingInterval.Yearly, stripeId: null);

        CancellationQuoteResponse result = await CreateSut().Handle(new GetCancellationQuoteQuery(), default);

        // A plan not billed through POK is always reported Monthly in this system (§3 flag).
        result.BillingInterval.Should().Be("Monthly");
        result.RefundAmount.Should().Be(0m);
        // Not a paid cash plan (nothing billed): the cancel ends it now, so the quote says today.
        result.AccessEndDate.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Handle_CashBilledPaidPlan_ReturnsZeroRefundQuote_EndingAtThePeriodEnd()
    {
        Guid subId = await SeedSubscription(BillingInterval.Monthly, stripeId: null);
        await SetBilled(subId, 59m);

        CancellationQuoteResponse result = await CreateSut().Handle(new GetCancellationQuoteQuery(), default);

        result.BillingInterval.Should().Be("Monthly");
        result.RefundAmount.Should().Be(0m);
        // W5: a cash/transfer plan keeps access to the end of the period that was paid.
        result.AccessEndDate.Should().BeCloseTo(DateTime.UtcNow.AddDays(10), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Handle_CashBilledPaidPlan_PeriodAlreadyOver_EndsToday_NotInThePast()
    {
        Guid subId = await SeedSubscription(BillingInterval.Monthly, stripeId: null);
        await SetBilled(subId, 59m);
        Subscription sub = _db.Subscriptions.Single(s => s.Id == subId);
        sub.CurrentPeriodEnd = DateTime.UtcNow.AddDays(-3);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        CancellationQuoteResponse result = await CreateSut().Handle(new GetCancellationQuoteQuery(), default);

        result.AccessEndDate.Should().BeCloseTo(DateTime.UtcNow, TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Handle_YearlyRowWithAStoredStripeInvoice_ReturnsNoRefundQuote()
    {
        // W9: before, this was the Stripe yearly formula quote (790 paid, 3 months used at 79, so 553 back through
        // Stripe). Nothing refunds through Stripe any more: the quote is the cash one, and it names no invoice.
        const string stripeId = "sub_yearly_quote";
        Guid subId = await SeedSubscription(BillingInterval.Yearly, stripeId);
        Guid invoiceId = Guid.NewGuid();
        _db.SubscriptionInvoicePayments.Add(new SubscriptionInvoicePayment
        {
            Id = invoiceId,
            SubscriptionId = subId,
            StudioId = _studioId,
            StripeInvoiceId = "in_1",
            AmountPaid = 790m,
            Currency = "eur",
            // MonthsUsed is 3 on any day, month-end clamping included: see
            // CancelMySubscriptionHandlerTests.SeedYearly's comment for why and how it was checked.
            PaidAt = DateTime.UtcNow.AddMonths(-2).AddDays(-15),
            PeriodStart = DateTime.UtcNow.AddMonths(-2).AddDays(-15),
            MonthlyReferencePrice = 79m,
            StripePaymentIntentId = "pi_1",
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await SetBilled(subId, 790m);

        CancellationQuoteResponse result = await CreateSut().Handle(new GetCancellationQuoteQuery(), default);

        result.BillingInterval.Should().Be("Monthly");
        result.MonthsUsed.Should().BeNull();
        result.RefundAmount.Should().Be(0m);
        result.AmountPaid.Should().BeNull();
        result.InvoiceId.Should().BeNull();
        result.InvoiceId.Should().NotBe(invoiceId);
        result.AccessEndDate.Should().BeCloseTo(DateTime.UtcNow.AddDays(10), TimeSpan.FromMinutes(1));
    }

    [Fact]
    public async Task Handle_NoSubscription_ThrowsNotFoundException()
    {
        Func<Task> act = () => CreateSut().Handle(new GetCancellationQuoteQuery(), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    private async Task SetBilled(Guid subscriptionId, decimal amount)
    {
        Subscription sub = _db.Subscriptions.Single(s => s.Id == subscriptionId);
        sub.BilledUnitAmount = amount;
        sub.BilledQuantity = 1;
        sub.BilledCurrency = "eur";
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private async Task<Guid> SeedSubscription(BillingInterval interval, string? stripeId)
    {
        Subscription sub = new()
        {
            StudioId = _studioId,
            Status = SubscriptionStatus.Active,
            BillingInterval = interval,
            StripeSubscriptionId = stripeId,
            TrialExpiresAt = null,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
            GracePeriodEnd = DateTime.UtcNow.AddDays(-13),
        };
        _db.Subscriptions.Add(sub);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return sub.Id;
    }
}
