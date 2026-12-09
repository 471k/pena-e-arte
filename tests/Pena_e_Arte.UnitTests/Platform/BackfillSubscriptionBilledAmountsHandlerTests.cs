using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform;

public class BackfillSubscriptionBilledAmountsHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();

    private BackfillSubscriptionBilledAmountsHandler CreateSut() =>
        new(_db, NullLogger<BackfillSubscriptionBilledAmountsHandler>.Instance);

    // W9: the Stripe half (the billed price read from Stripe for a row with a Stripe subscription id) is gone. Such a
    // row, which only an old development or staging database has, is snapshotted from its plan's monthly price like
    // any other row without a snapshot, and it is listed for review.
    [Fact]
    public async Task Handle_RowWithAStoredStripeIdAndNullSnapshot_IsSnapshottedFromThePlanPrice_AndListed()
    {
        Guid studioId = Guid.NewGuid();
        Plan plan = new() { Name = "Pro" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studioId,
            PlanId = plan.Id,
            Plan = plan,
            Status = SubscriptionStatus.Active,
            StripeSubscriptionId = "sub_card1",
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        BackfillSubscriptionBilledAmountsResponse result =
            await CreateSut().Handle(new BackfillSubscriptionBilledAmountsCommand(), default);

        result.CardBilledUpdated.Should().Be(0);
        result.CardBilledSkipped.Should().Be(0);
        result.CashBilledSnapshots.Should().ContainSingle(s => s.StudioId == studioId && s.Price == 49m);
        Subscription stored = _db.Subscriptions.Single(s => s.StudioId == studioId);
        stored.BilledUnitAmount.Should().Be(49m);
        stored.BilledCurrency.Should().Be("eur");
    }

    [Fact]
    public async Task Handle_IsIdempotentOnRerun()
    {
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = Guid.NewGuid(),
            Status = SubscriptionStatus.Active,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        BackfillSubscriptionBilledAmountsResponse first =
            await CreateSut().Handle(new BackfillSubscriptionBilledAmountsCommand(), default);
        _db.ChangeTracker.Clear();
        BackfillSubscriptionBilledAmountsResponse second =
            await CreateSut().Handle(new BackfillSubscriptionBilledAmountsCommand(), default);

        first.CashBilledSnapshots.Should().ContainSingle();
        second.CashBilledSnapshots.Should().BeEmpty("already snapshotted, so untouched on a rerun");
    }

    [Fact]
    public async Task Handle_CashBilledSubscriptionWithNullSnapshot_PopulatesFromMonthlyPriceAndListsIt()
    {
        Guid studioId = Guid.NewGuid();
        _db.Studios.Add(new Studio { Id = studioId, Name = "Ink & Iron Studio", Slug = "ink-and-iron-studio" });
        Plan plan = new() { Name = "Pro" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 49m });
        _db.Plans.Add(plan);
        await _db.SaveChangesAsync();

        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studioId,
            PlanId = plan.Id,
            Plan = plan,
            Status = SubscriptionStatus.Active,
            StripeSubscriptionId = null,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        BackfillSubscriptionBilledAmountsResponse result =
            await CreateSut().Handle(new BackfillSubscriptionBilledAmountsCommand(), default);

        result.CashBilledSnapshots.Should().ContainSingle(s => s.StudioId == studioId && s.Price == 49m
            && s.StudioName == "Ink & Iron Studio" && s.StudioSlug == "ink-and-iron-studio");
        _db.Subscriptions.Single(s => s.StudioId == studioId).BilledUnitAmount.Should().Be(49m);
    }

    [Fact]
    public async Task Handle_AlreadySnapshotted_UntouchedAndNotListed()
    {
        Guid studioId = Guid.NewGuid();
        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studioId,
            Status = SubscriptionStatus.Active,
            StripeSubscriptionId = null,
            BilledUnitAmount = 79m,
            BilledCurrency = "eur",
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        BackfillSubscriptionBilledAmountsResponse result =
            await CreateSut().Handle(new BackfillSubscriptionBilledAmountsCommand(), default);

        result.CashBilledSnapshots.Should().BeEmpty();
        result.CardBilledUpdated.Should().Be(0);
    }

    [Fact]
    public async Task Handle_PopulatesTheCommandCountsTheAuditRowIsBuiltFrom()
    {
        _db.Subscriptions.AddRange(
            new Subscription
            {
                StudioId = Guid.NewGuid(),
                Status = SubscriptionStatus.Active,
                StripeSubscriptionId = "sub_card_ok",
                CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
            },
            new Subscription
            {
                StudioId = Guid.NewGuid(),
                Status = SubscriptionStatus.Active,
                StripeSubscriptionId = null,
                CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
            },
            new Subscription
            {
                StudioId = Guid.NewGuid(),
                Status = SubscriptionStatus.Active,
                BilledUnitAmount = 22m,
                BilledCurrency = "eur",
                CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
            });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
        BackfillSubscriptionBilledAmountsCommand command = new();

        await CreateSut().Handle(command, default);

        command.CashBilledSnapshotted.Should().Be(2, "the two rows without a snapshot; the third already has one");
    }
}
