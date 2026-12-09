using FluentAssertions;
using MediatR;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Billing.Queries;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing;

/// <summary>
/// The owner's cancel for a plan that is NOT billed through POK (the POK paths are in PokCancelTests and
/// PokFirstMonthRefundTests). W9 (9 Dec 2026): the Stripe branches are gone, so there are two outcomes left: a cash or
/// transfer paid plan ends at its period end, and a row with nothing billed (the Free plan) ends now. Never a refund.
/// </summary>
public class CancelMySubscriptionHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ICurrentUser _currentUser = Substitute.For<ICurrentUser>();
    private readonly ISender _sender = Substitute.For<ISender>();
    private readonly IPokSubscriptionClient _pok = Substitute.For<IPokSubscriptionClient>();
    private readonly Guid _studioId = Guid.NewGuid();

    public CancelMySubscriptionHandlerTests() => _currentUser.UserId.Returns(Guid.NewGuid());

    private CancelMySubscriptionHandler CreateSut() =>
        new(_db, _currentUser, _sender, TestPokCancellation.Create(_db, _pok), TimeProvider.System, FirstMonthRefundTestData.Off, NullLogger<CancelMySubscriptionHandler>.Instance);

    [Fact]
    public async Task Handle_NothingBilled_ImmediateCancel_NoProviderCalls()
    {
        // No billed amount: not a paid cash plan (W5 covers only those), so it still ends now.
        await SeedSubscription(BillingInterval.Monthly, SubscriptionStatus.Active, stripeId: null);

        SubscriptionResponse result = await CreateSut().Handle(await Confirmed(), default);

        result.Status.Should().Be(SubscriptionStatus.Cancelled.ToString());
        _pok.ReceivedCalls().Should().BeEmpty();
    }

    // ── W5: a cash/transfer plan keeps access to the end of the paid period ─────────────────

    [Fact]
    public async Task Handle_CashBilledPaidPlan_CancelsAtPeriodEnd_StatusAndPeriodEndUnchanged_NoChurn_NoProviderCalls()
    {
        await SeedSubscription(BillingInterval.Monthly, SubscriptionStatus.Active, stripeId: null);
        await SetBilled(59m);
        DateTime periodEnd = _db.Subscriptions.Single(s => s.StudioId == _studioId).CurrentPeriodEnd;

        SubscriptionResponse result = await CreateSut().Handle(await Confirmed(), default);

        result.Status.Should().Be(SubscriptionStatus.Active.ToString());
        result.CancelAtPeriodEnd.Should().BeTrue();
        Subscription sub = _db.Subscriptions.Single(s => s.StudioId == _studioId);
        sub.Status.Should().Be(SubscriptionStatus.Active);
        sub.CancelAtPeriodEnd.Should().BeTrue();
        sub.CurrentPeriodEnd.Should().Be(periodEnd);
        _db.SubscriptionRevenueEvents.Should().BeEmpty("the churn is recorded when the period ends, by the sweep");
        _db.SubscriptionRefunds.Should().BeEmpty();
        _pok.ReceivedCalls().Should().BeEmpty("a cash plan has no provider subscription to call");
    }

    // W9: a stored Stripe subscription id is history (old development and staging databases only). Nothing bills
    // through Stripe, so the row is a cash plan: period-end cancel, no refund, whatever its interval. Before W9 a
    // yearly Stripe plan ended at once with the formula refund sent to Stripe.
    [Theory]
    [InlineData(BillingInterval.Monthly, 59)]
    [InlineData(BillingInterval.Yearly, 590)]
    public async Task Handle_PaidPlanStillCarryingAStripeId_IsACashPlan_PeriodEndCancel_NoRefund(
        BillingInterval interval, int billed)
    {
        await SeedSubscription(interval, SubscriptionStatus.Active, stripeId: "sub_w9_history");
        await SetBilled(billed);
        DateTime periodEnd = _db.Subscriptions.Single(s => s.StudioId == _studioId).CurrentPeriodEnd;

        CancelMySubscriptionCommand command = await Confirmed();
        command.ConfirmedQuote.Should().Be(new CancelMySubscriptionRequest("Monthly", 0m, null, null, null));
        SubscriptionResponse result = await CreateSut().Handle(command, default);

        result.Status.Should().Be(SubscriptionStatus.Active.ToString());
        result.CancelAtPeriodEnd.Should().BeTrue();
        result.StripeSubscriptionId.Should().BeNull("the response never carries a Stripe id any more");
        Subscription sub = _db.Subscriptions.Single(s => s.StudioId == _studioId);
        sub.CurrentPeriodEnd.Should().Be(periodEnd);
        _db.SubscriptionRefunds.Should().BeEmpty();
        _db.SubscriptionRevenueEvents.Should().BeEmpty();
        await _sender.Received(1).Send(
            Arg.Is<SendSubscriptionCancelledNotificationCommand>(c =>
                c.AccessEndDate == periodEnd && c.MovesToFreeAfter && c.RefundAmount == 0m && c.MonthsUsed == null),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_CashBilledPaidPlan_EmailSaysAccessLastsUntilThePeriodEnd_ThenFree()
    {
        await SeedSubscription(BillingInterval.Monthly, SubscriptionStatus.Active, stripeId: null);
        await SetBilled(59m);
        DateTime periodEnd = _db.Subscriptions.Single(s => s.StudioId == _studioId).CurrentPeriodEnd;

        await CreateSut().Handle(await Confirmed(), default);

        await _sender.Received(1).Send(
            Arg.Is<SendSubscriptionCancelledNotificationCommand>(c =>
                c.AccessEndDate == periodEnd && c.NewStatus == SubscriptionStatus.Active
                && c.MovesToFreeAfter && c.RefundAmount == 0m),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task Handle_PastDueCashPlanWhosePeriodHasPassed_EmailSaysAccessUntilNow_NotAPastDate()
    {
        await SeedSubscription(BillingInterval.Monthly, SubscriptionStatus.PastDue, stripeId: null);
        await SetBilled(59m);
        Subscription seeded = _db.Subscriptions.Single(s => s.StudioId == _studioId);
        seeded.CurrentPeriodEnd = DateTime.UtcNow.AddDays(-3);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await CreateSut().Handle(await Confirmed(), default);

        await _sender.Received(1).Send(
            Arg.Is<SendSubscriptionCancelledNotificationCommand>(c =>
                c.AccessEndDate > DateTime.UtcNow.AddMinutes(-1) && c.AccessEndDate <= DateTime.UtcNow.AddMinutes(1)),
            Arg.Any<CancellationToken>());
    }

    [Fact]
    public async Task KeepMySubscription_UndoesACashPeriodEndCancel()
    {
        await SeedSubscription(BillingInterval.Monthly, SubscriptionStatus.Active, stripeId: null);
        await SetBilled(59m);
        await CreateSut().Handle(await Confirmed(), default);
        _db.ChangeTracker.Clear();

        SubscriptionResponse kept = await new KeepMySubscriptionHandler(
                _db, NullLogger<KeepMySubscriptionHandler>.Instance)
            .Handle(new KeepMySubscriptionCommand(_studioId), default);

        kept.CancelAtPeriodEnd.Should().BeFalse();
        kept.Status.Should().Be(SubscriptionStatus.Active.ToString());
        _db.Subscriptions.Single(s => s.StudioId == _studioId).CancelAtPeriodEnd.Should().BeFalse();
    }

    [Fact]
    public async Task Handle_AlreadyCancelledStatus_Throws()
    {
        await SeedSubscription(BillingInterval.Monthly, SubscriptionStatus.Cancelled, stripeId: null);

        CancelMySubscriptionCommand command = await Confirmed();
        Func<Task> act = () => CreateSut().Handle(command, default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
    }

    [Fact]
    public async Task Handle_DoubleCancelOfANothingBilledPlan_SecondIsRefused()
    {
        await SeedSubscription(BillingInterval.Monthly, SubscriptionStatus.Active, stripeId: null);
        CancelMySubscriptionCommand command = await Confirmed();
        await CreateSut().Handle(command, default);
        _db.ChangeTracker.Clear();

        Func<Task> act = () => CreateSut().Handle(command, default);

        await act.Should().ThrowAsync<BusinessRuleViolationException>();
        _db.SubscriptionRefunds.Should().BeEmpty();
    }

    private async Task SeedSubscription(BillingInterval interval, SubscriptionStatus status, string? stripeId)
    {
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = _studioId,
            Status = status,
            BillingInterval = interval,
            StripeSubscriptionId = stripeId,
            TrialExpiresAt = null,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
            GracePeriodEnd = DateTime.UtcNow.AddDays(-13),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    // ── Revenue ledger ────────────────────────────────────────────────────

    private async Task SetBilled(decimal amount)
    {
        Subscription sub = _db.Subscriptions.Single(s => s.StudioId == _studioId);
        sub.BilledUnitAmount = amount;
        sub.BilledQuantity = 1;
        sub.BilledCurrency = "eur";
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Handle_BilledZero_EndsNow_NoChurnRow()
    {
        // Billed 0 (the Free plan's snapshot): ends now, as before W5. MRR 0 -> 0 is a no-op, so no row.
        await SeedSubscription(BillingInterval.Monthly, SubscriptionStatus.Active, stripeId: null);
        await SetBilled(0m);

        SubscriptionResponse result = await CreateSut().Handle(await Confirmed(), default);

        result.Status.Should().Be(SubscriptionStatus.Cancelled.ToString());
        _db.Subscriptions.Single(s => s.StudioId == _studioId).CancelAtPeriodEnd.Should().BeFalse();
        _db.SubscriptionRevenueEvents.Should().BeEmpty();
    }

    // ── E05b-2 (O07): the cancellation is bound to the quote the owner confirmed ──────────

    /// <summary>What the dialog does: fetch the quote from the real quote handler, then confirm exactly it.</summary>
    private async Task<CancelMySubscriptionCommand> Confirmed()
    {
        ICurrentTenant tenant = Substitute.For<ICurrentTenant>();
        tenant.StudioId.Returns(_studioId);
        CancellationQuoteResponse quote = await new GetCancellationQuoteHandler(
                _db, tenant, _pok, TimeProvider.System, FirstMonthRefundTestData.Off, TestPokCancellation.PokMode())
            .Handle(new GetCancellationQuoteQuery(), default);
        _db.ChangeTracker.Clear();
        return new CancelMySubscriptionCommand(_studioId, AsConfirmation(quote));
    }

    private static CancelMySubscriptionRequest AsConfirmation(CancellationQuoteResponse q) =>
        new(q.BillingInterval, q.RefundAmount, q.MonthsUsed, q.AmountPaid, q.InvoiceId);

    private async Task AssertNothingCancelled()
    {
        _pok.ReceivedCalls().Should().BeEmpty("a quote that does not match must stop before any provider call");
        _db.SubscriptionRefunds.Should().BeEmpty();
        _db.SubscriptionRevenueEvents.Should().BeEmpty();
        await _sender.DidNotReceive().Send(Arg.Any<SendSubscriptionCancelledNotificationCommand>(), Arg.Any<CancellationToken>());
        Subscription sub = _db.Subscriptions.Single(s => s.StudioId == _studioId);
        sub.Status.Should().Be(SubscriptionStatus.Active);
        sub.CancelAtPeriodEnd.Should().BeFalse();
    }

    // A browser tab from before W9 can still hold a yearly Stripe quote with a refund in it (old databases only).
    // The server's quote for that row is now "Monthly, no refund", so the old quote is refused and nothing changes:
    // the owner is asked again and sees the new quote.
    [Theory]
    [InlineData("Yearly", 553, 3, 790)]
    [InlineData("Monthly", 10, null, null)]
    [InlineData("Yearly", 0, null, null)]
    public async Task Handle_QuoteThatIsNotTheCurrentOne_IsRefused_AndNothingIsCancelled(
        string interval, int refund, int? monthsUsed, int? amountPaid)
    {
        await SeedSubscription(BillingInterval.Yearly, SubscriptionStatus.Active, stripeId: "sub_w9_old_tab");
        await SetBilled(790m);
        CancelMySubscriptionCommand stale = new(_studioId,
            new CancelMySubscriptionRequest(interval, refund, monthsUsed, amountPaid, null));

        Func<Task> act = () => CreateSut().Handle(stale, default);

        await act.Should().ThrowAsync<CancellationQuoteChangedException>();
        await AssertNothingCancelled();
        stale.ComputedRefundAmount.Should().BeNull("nothing was refunded, so there is nothing to audit");
    }

    [Fact]
    public async Task Handle_QuoteForAnInvoice_IsRefused()
    {
        await SeedSubscription(BillingInterval.Monthly, SubscriptionStatus.Active, stripeId: null);
        await SetBilled(59m);
        CancelMySubscriptionCommand confirmed = await Confirmed();
        CancelMySubscriptionCommand otherInvoice = confirmed with
        {
            ConfirmedQuote = confirmed.ConfirmedQuote with { InvoiceId = Guid.NewGuid() },
        };

        Func<Task> act = () => CreateSut().Handle(otherInvoice, default);

        await act.Should().ThrowAsync<CancellationQuoteChangedException>();
        await AssertNothingCancelled();
    }

    [Fact]
    public async Task Handle_MatchingQuote_FillsTheAuditMetadata_WithNoRefund()
    {
        await SeedSubscription(BillingInterval.Monthly, SubscriptionStatus.Active, stripeId: null);
        await SetBilled(59m);
        CancelMySubscriptionCommand command = await Confirmed();

        await CreateSut().Handle(command, default);

        command.ComputedRefundAmount.Should().Be(0m);
        command.ComputedMonthsUsed.Should().BeNull();
        command.ScheduledOnPok.Should().BeFalse();
        command.AuditAction.Should().Be(Pena_e_Arte.Domain.Constants.AuditActions.SubscriptionCancelledByOwner);
    }

    [Fact]
    public void Validator_RefusesACancellationWithoutAQuote()
    {
        CancelMySubscriptionValidator validator = new();

        validator.Validate(new CancelMySubscriptionCommand(_studioId, null!)).IsValid.Should().BeFalse();
        validator.Validate(new CancelMySubscriptionCommand(_studioId, new CancelMySubscriptionRequest("Weekly", 0m, null, null, null)))
            .IsValid.Should().BeFalse();
        validator.Validate(new CancelMySubscriptionCommand(_studioId, new CancelMySubscriptionRequest("Monthly", 0m, null, null, null)))
            .IsValid.Should().BeTrue();
    }
}
