using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Billing;

public class ActivateSubscriptionManuallyHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly Guid _studioId = Guid.NewGuid();

    // Far from the test run's own time, so a wall-clock read anywhere in the handler shows.
    private static readonly DateTimeOffset Now = new(2031, 3, 5, 10, 0, 0, TimeSpan.Zero);

    private ActivateSubscriptionManuallyHandler CreateSut() =>
        new(_db, BillingDetailsTestData.Protector(), new FixedTimeProvider(Now), NullLogger<ActivateSubscriptionManuallyHandler>.Instance);

    /// <summary>Activates as the form does: with the period end it read a moment ago.</summary>
    private async Task<SubscriptionResponse> ActivateAsync(Guid planId, string method = "Cash") =>
        await CreateSut().Handle(new ActivateSubscriptionManuallyCommand(
            _studioId, planId, null, PaymentMethod: method, ExpectedPeriodEnd: await PeriodEndAsync()), default);

    private async Task<DateTime?> PeriodEndAsync()
    {
        DateTime? end = await _db.Subscriptions.AsNoTracking().Where(s => s.StudioId == _studioId)
            .Select(s => (DateTime?)s.CurrentPeriodEnd).SingleOrDefaultAsync();
        _db.ChangeTracker.Clear();
        return end;
    }

    private async Task<Guid> SeedPlan(decimal monthlyPrice = 49m)
    {
        Plan plan = new() { Name = "Pro" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = monthlyPrice });
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Yearly, Price = monthlyPrice * 10 });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        return plan.Id;
    }

    private async Task SeedStudio(Subscription? subscription = null, bool withBillingDetails = true)
    {
        _db.Studios.Add(new Studio
        {
            Id = _studioId,
            Name = "Studio",
            Slug = "studio",
            OwnerEmail = "owner@test.com",
        });
        if (withBillingDetails)
            _db.StudioBillingDetails.Add(BillingDetailsTestData.Complete(_studioId));
        if (subscription is not null)
        {
            subscription.StudioId = _studioId;
            _db.Subscriptions.Add(subscription);
        }
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    [Fact]
    public async Task Handle_NoExistingSubscription_CreatesActiveSubscriptionSnapshottedFromMonthlyPrice()
    {
        Guid planId = await SeedPlan(monthlyPrice: 59m);
        await SeedStudio();

        SubscriptionResponse result = await CreateSut()
            .Handle(new ActivateSubscriptionManuallyCommand(_studioId, planId, null, PaymentMethod: "Cash"), default);

        result.Status.Should().Be(SubscriptionStatus.Active.ToString());
        Subscription stored = _db.Subscriptions.Single(s => s.StudioId == _studioId);
        stored.BilledUnitAmount.Should().Be(59m);
        stored.BilledQuantity.Should().Be(1);
        stored.BilledCurrency.Should().Be("eur");
    }

    [Fact]
    public async Task Handle_CashRowCancelledAtPeriodEnd_ReactivationClearsTheCancel_AndAnyPendingChange()
    {
        // W5: the owner cancelled (kept to the period end), then paid again and the admin re-activated.
        Guid planId = await SeedPlan(monthlyPrice: 59m);
        await SeedStudio(new Subscription
        {
            PlanId = planId,
            Status = SubscriptionStatus.Active,
            BillingInterval = BillingInterval.Monthly,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
            GracePeriodEnd = DateTime.UtcNow.AddDays(-13),
            CancelAtPeriodEnd = true,
            PendingPlanId = Guid.NewGuid(),
            PendingBillingInterval = BillingInterval.Monthly,
            BilledUnitAmount = 59m,
            BilledQuantity = 1,
            BilledCurrency = "eur",
        });

        SubscriptionResponse result = await ActivateAsync(planId);

        result.CancelAtPeriodEnd.Should().BeFalse();
        Subscription stored = _db.Subscriptions.Single(s => s.StudioId == _studioId);
        stored.CancelAtPeriodEnd.Should().BeFalse();
        stored.PendingPlanId.Should().BeNull();
        stored.PendingBillingInterval.Should().BeNull();
        stored.CurrentPeriodEnd.Should().Be(Now.UtcDateTime.AddMonths(1));
    }

    [Fact]
    public async Task Handle_ExistingSubscription_RefreshesSnapshotFromMonthlyPrice()
    {
        Guid oldPlanId = await SeedPlan(monthlyPrice: 29m);
        await SeedStudio(new Subscription
        {
            PlanId = oldPlanId,
            Status = SubscriptionStatus.Trialing,
            BillingInterval = BillingInterval.Monthly,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(7),
            GracePeriodEnd = DateTime.UtcNow.AddDays(14),
        });
        Guid newPlanId = await SeedPlan(monthlyPrice: 79m);

        await ActivateAsync(newPlanId);

        Subscription stored = _db.Subscriptions.Single(s => s.StudioId == _studioId);
        stored.PlanId.Should().Be(newPlanId);
        stored.BilledUnitAmount.Should().Be(79m);
        stored.BilledCurrency.Should().Be("eur");
    }

    [Fact]
    public async Task Handle_PlanWithNoMonthlyPrice_SnapshotsZero()
    {
        Plan plan = new() { Name = "YearlyOnly" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Yearly, Price = 490m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        await SeedStudio();

        await CreateSut().Handle(new ActivateSubscriptionManuallyCommand(_studioId, plan.Id, null, PaymentMethod: "Cash"), default);

        _db.Subscriptions.Single(s => s.StudioId == _studioId).BilledUnitAmount.Should().Be(0m);
    }

    [Fact]
    public async Task Handle_StudioNotFound_ThrowsNotFoundException()
    {
        Guid planId = await SeedPlan();

        Func<Task> act = () => CreateSut()
            .Handle(new ActivateSubscriptionManuallyCommand(Guid.NewGuid(), planId, null), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    [Fact]
    public async Task Handle_PlanNotFound_ThrowsNotFoundException()
    {
        await SeedStudio();

        Func<Task> act = () => CreateSut()
            .Handle(new ActivateSubscriptionManuallyCommand(_studioId, Guid.NewGuid(), null), default);

        await act.Should().ThrowAsync<NotFoundException>();
    }

    // ── Revenue ledger ────────────────────────────────────────────────────

    [Fact]
    public async Task Handle_NoExistingSubscriptionRow_WritesNewLedgerEvent()
    {
        Guid planId = await SeedPlan(monthlyPrice: 59m);
        await SeedStudio();

        await CreateSut().Handle(new ActivateSubscriptionManuallyCommand(_studioId, planId, null, PaymentMethod: "Cash"), default);

        SubscriptionRevenueEvent ledgerEvent = _db.SubscriptionRevenueEvents.Single();
        ledgerEvent.Type.Should().Be(RevenueEventType.New);
        ledgerEvent.MrrBefore.Should().Be(0m);
        ledgerEvent.MrrAfter.Should().Be(59m);
        ledgerEvent.Source.Should().Be(nameof(ActivateSubscriptionManuallyHandler));
        ledgerEvent.OccurredAt.Should().Be(Now.UtcDateTime, "RUN11: the row carries the handler's clock");
        _db.Subscriptions.Single(s => s.StudioId == _studioId).CurrentPeriodEnd.Should().Be(Now.UtcDateTime.AddMonths(1));
    }

    [Fact]
    public async Task Handle_CancelledSubscriptionWithLedgerHistory_WritesReactivation()
    {
        Guid oldPlanId = await SeedPlan(monthlyPrice: 29m);
        await SeedStudio(new Subscription
        {
            PlanId = oldPlanId,
            Status = SubscriptionStatus.Cancelled,
            BillingInterval = BillingInterval.Monthly,
            BilledUnitAmount = 29m,
            BilledQuantity = 1,
            BilledCurrency = "eur",
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(-7),
        });
        _db.SubscriptionRevenueEvents.Add(new SubscriptionRevenueEvent
        {
            SubscriptionId = _db.Subscriptions.Single(s => s.StudioId == _studioId).Id,
            StudioId = _studioId,
            OccurredAt = DateTime.UtcNow.AddMonths(-1),
            Type = RevenueEventType.Churn,
            MrrBefore = 29m,
            MrrAfter = 0m,
            Source = "seed",
            StripeEventId = "seed-churn",
        });
        await _db.SaveChangesAsync();
        Guid newPlanId = await SeedPlan(monthlyPrice: 79m);

        await ActivateAsync(newPlanId);

        SubscriptionRevenueEvent added = _db.SubscriptionRevenueEvents.Single(e => e.Source != "seed");
        added.Type.Should().Be(RevenueEventType.Reactivation);
        added.MrrBefore.Should().Be(0m);   // the cancelled contract was not billing
        added.MrrAfter.Should().Be(79m);
    }

    [Fact]
    public async Task Handle_AlreadyActiveOnCheaperPlan_WritesExpansionNotNew()
    {
        Guid oldPlanId = await SeedPlan(monthlyPrice: 29m);
        await SeedStudio(new Subscription
        {
            PlanId = oldPlanId,
            Status = SubscriptionStatus.Active,
            BillingInterval = BillingInterval.Monthly,
            BilledUnitAmount = 29m,
            BilledQuantity = 1,
            BilledCurrency = "eur",
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
        });
        Guid newPlanId = await SeedPlan(monthlyPrice: 79m);

        await ActivateAsync(newPlanId);

        SubscriptionRevenueEvent ledgerEvent = _db.SubscriptionRevenueEvents.Single();
        ledgerEvent.Type.Should().Be(RevenueEventType.Expansion);
        ledgerEvent.MrrBefore.Should().Be(29m);
        ledgerEvent.MrrAfter.Should().Be(79m);
    }

    // ── CASH-PLANS: the next month, and where a payment can't be recorded ─────

    private static Subscription CashPlan(Guid planId, DateTime periodEnd, decimal amount = 49m) => new()
    {
        PlanId = planId,
        Status = SubscriptionStatus.Active,
        BillingInterval = BillingInterval.Monthly,
        CurrentPeriodEnd = periodEnd,
        BilledUnitAmount = amount,
        BilledQuantity = 1,
        BilledCurrency = "eur",
    };

    [Theory]
    [InlineData(7, "2031-04-12")]   // a week early: no day lost
    [InlineData(0, "2031-04-05")]
    [InlineData(-3, "2031-04-02")]  // 3 days late: no day given away
    [InlineData(-40, "2031-04-05")] // that month is over: it starts with the payment
    public async Task Handle_TheNextMonthOfACashPlan_StartsWhereTheLastOneEnded(int endsInDays, string paidThrough)
    {
        Guid planId = await SeedPlan();
        await SeedStudio(CashPlan(planId, Now.UtcDateTime.AddDays(endsInDays)));
        ActivateSubscriptionManuallyCommand command = new(
            _studioId, planId, null, PaymentMethod: "BankTransfer", ExpectedPeriodEnd: await PeriodEndAsync());

        SubscriptionResponse result = await CreateSut().Handle(command, default);

        result.Renewal.Should().BeTrue();
        result.CurrentPeriodEnd.ToString("yyyy-MM-dd").Should().Be(paidThrough);
        (await PeriodEndAsync()).Should().Be(result.CurrentPeriodEnd);
        AuditMetadataBuilder.Build(command).Should().Contain("\"renewal\":true").And.Contain(paidThrough);
    }

    [Fact]
    public async Task Handle_TheNextMonthAtTheSamePrice_HasItsLedgerRow_ThatMovesNoFigure()
    {
        Guid planId = await SeedPlan();
        await SeedStudio();
        await ActivateAsync(planId);
        _db.ChangeTracker.Clear();

        await ActivateAsync(planId, "BankTransfer");

        List<SubscriptionRevenueEvent> ledger = await _db.SubscriptionRevenueEvents.AsNoTracking().ToListAsync();
        ledger.Should().HaveCount(2, "each payment has its own tax invoice");
        SubscriptionRevenueEvent renewal = ledger.Single(e => e.MrrBefore > 0m);
        renewal.Should().BeEquivalentTo(new
        {
            Type = RevenueEventType.Expansion,
            MrrBefore = 49m,
            MrrAfter = 49m,
            PaymentMethod = ManualPaymentMethod.BankTransfer,
            Source = nameof(ActivateSubscriptionManuallyHandler),
        });
        MrrMovementTotals month = RevenueLedgerRules.MovementsFor(ledger);
        month.New.Should().Be(49m);
        month.Expansion.Should().Be(0m);
        month.Net.Should().Be(49m);
        RevenueLedgerRules.MrrAt(ledger, Now.UtcDateTime.AddDays(1)).Should().Be(49m);
    }

    [Theory]
    [InlineData(SubscriptionStatus.Active)]   // on Free
    [InlineData(SubscriptionStatus.Trialing)]
    public async Task Handle_FromFreeOrATrial_StartsNow(SubscriptionStatus status)
    {
        Guid planId = await SeedPlan();
        Subscription current = CashPlan(Guid.NewGuid(), Now.UtcDateTime.AddYears(50), amount: 0m);
        current.Status = status;
        current.TrialExpiresAt = status == SubscriptionStatus.Trialing ? Now.UtcDateTime.AddDays(5) : null;
        await SeedStudio(current);

        SubscriptionResponse result = await ActivateAsync(planId);

        result.Renewal.Should().BeFalse();
        result.TrialExpiresAt.Should().BeNull();
        result.CurrentPeriodEnd.Should().Be(Now.UtcDateTime.AddMonths(1));
        _db.SubscriptionRevenueEvents.Single().MrrAfter.Should().Be(49m);
    }

    [Fact]
    public async Task Handle_ToAnotherPlan_StartsNow_AndTheDaysLeftAreLost()
    {
        Guid oldPlanId = await SeedPlan(29m);
        await SeedStudio(CashPlan(oldPlanId, Now.UtcDateTime.AddDays(12), 29m));
        Guid newPlanId = await SeedPlan(79m);

        SubscriptionResponse result = await ActivateAsync(newPlanId);

        result.Renewal.Should().BeFalse();
        result.CurrentPeriodEnd.Should().Be(Now.UtcDateTime.AddMonths(1));
    }

    public enum Sent { AnotherEnd, Nothing, AnEndWhenThereIsNoRow }

    [Theory]
    [InlineData(Sent.AnotherEnd)]
    [InlineData(Sent.Nothing)] // also a page from before this change
    [InlineData(Sent.AnEndWhenThereIsNoRow)]
    public async Task Handle_ThePlanChangedMeanwhile_RecordsNothing(Sent sent)
    {
        Guid planId = await SeedPlan();
        DateTime end = Now.UtcDateTime.AddDays(7);
        await SeedStudio(sent == Sent.AnEndWhenThereIsNoRow ? null : CashPlan(planId, end));
        DateTime? expected = sent switch { Sent.Nothing => null, Sent.AnotherEnd => end.AddMonths(-1), _ => end };

        Func<Task> act = () => CreateSut().Handle(new ActivateSubscriptionManuallyCommand(
            _studioId, planId, null, PaymentMethod: "Cash", ExpectedPeriodEnd: expected), default);

        (await act.Should().ThrowAsync<ConflictException>())
            .WithMessage("This studio's plan changed while the form was open. Check it, then try again.");
        _db.ChangeTracker.Clear();
        _db.SubscriptionRevenueEvents.Should().BeEmpty();
        (await PeriodEndAsync()).Should().Be(sent == Sent.AnEndWhenThereIsNoRow ? null : end);
    }

    private async Task<Guid> SeedPokPlan(Guid planId, decimal amount, string currency)
    {
        PokSubscriptionPlan pokPlan = new()
        {
            PlanId = planId,
            BillingInterval = BillingInterval.Monthly,
            Amount = amount,
            Currency = currency,
            PokMerchantId = "merchant-test",
        };
        _db.PokSubscriptionPlans.Add(pokPlan);
        await _db.SaveChangesAsync();
        return pokPlan.Id;
    }

    [Theory]
    [InlineData(SubscriptionStatus.Active, false)]
    [InlineData(SubscriptionStatus.Active, true)] // cancelling
    [InlineData(SubscriptionStatus.PastDue, false)]
    public async Task Handle_AStudioThatPaysByCard_IsRefused(SubscriptionStatus status, bool cancelling)
    {
        Guid planId = await SeedPlan();
        Subscription card = CashPlan(planId, Now.UtcDateTime.AddDays(7), 4900m);
        card.Status = status;
        card.CancelAtPeriodEnd = cancelling;
        card.BilledCurrency = "all";
        card.PokSubscriptionId = "pok-sub-test";
        card.PokSubscriptionPlanId = await SeedPokPlan(planId, 4900m, "ALL");
        await SeedStudio(card);

        Func<Task> act = () => ActivateAsync(planId);

        (await act.Should().ThrowAsync<BusinessRuleViolationException>())
            .WithMessage("This studio pays by card through POK. Cancel that plan first, then record the payment.");
    }

    [Fact]
    public async Task Handle_AnOpenUnpaidCardCheckout_DoesNotStopIt()
    {
        Guid planId = await SeedPlan();
        Subscription cash = CashPlan(planId, Now.UtcDateTime.AddDays(7));
        cash.PokSubscriptionId = "pok-checkout-test";
        cash.PokSubscriptionPlanId = await SeedPokPlan(planId, 4900m, "ALL");
        await SeedStudio(cash);

        (await ActivateAsync(planId)).Renewal.Should().BeTrue();
    }

    [Theory]
    [InlineData(PokPeriodEndChargeStatus.Scheduled, true)]
    [InlineData(PokPeriodEndChargeStatus.Retrying, true)]
    [InlineData(PokPeriodEndChargeStatus.Failed, false)]
    [InlineData(PokPeriodEndChargeStatus.Superseded, false)]
    public async Task Handle_WhileTheSavedCardIsBeingCharged_IsRefused_AndAllowedAfterwards(PokPeriodEndChargeStatus status, bool refused)
    {
        // The plan is kept past its end for that charge; closing it moves the studio to Free, a month just paid included.
        Guid planId = await SeedPlan();
        await SeedStudio(CashPlan(planId, Now.UtcDateTime.AddHours(-2)));
        Guid subscriptionId = _db.Subscriptions.AsNoTracking().Single(s => s.StudioId == _studioId).Id;
        _db.PokPeriodEndCharges.Add(new PokPeriodEndCharge
        {
            SubscriptionId = subscriptionId,
            StudioId = _studioId,
            Status = status,
            DueAt = Now.UtcDateTime.AddHours(-2),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        Func<Task> act = () => ActivateAsync(planId);

        if (refused)
            (await act.Should().ThrowAsync<BusinessRuleViolationException>())
                .WithMessage("This studio's saved card is being charged for its next plan. Record the payment once that has ended.");
        else
            await act.Should().NotThrowAsync();
    }
}
