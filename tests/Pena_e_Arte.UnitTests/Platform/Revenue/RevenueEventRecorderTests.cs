using FluentAssertions;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Platform.Revenue;

public class RevenueEventRecorderTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();

    private static Subscription NewSubscription(SubscriptionStatus status = SubscriptionStatus.Active) => new()
    {
        StudioId = Guid.NewGuid(),
        PlanId = Guid.NewGuid(),
        Status = status,
        BillingInterval = BillingInterval.Monthly,
        BilledUnitAmount = 59m,
        BilledQuantity = 1,
        BilledCurrency = "eur",
    };

    private static readonly DateTime ActivatedAt = new(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task RecordActivationAsync_StampsTheCallersTime_NotTheWallClock()
    {
        Subscription sub = NewSubscription(SubscriptionStatus.Trialing);

        await RevenueEventRecorder.RecordActivationAsync(_db, sub, MrrAmount.Eur(0m), MrrAmount.Eur(59m), "test", ActivatedAt, default);
        await _db.SaveChangesAsync();

        _db.SubscriptionRevenueEvents.Single().OccurredAt.Should().Be(ActivatedAt);
    }

    [Fact]
    public async Task Record_UnchangedAmount_AmountType_AddsNoRow()
    {
        Subscription sub = NewSubscription();

        RevenueEventRecorder.Record(_db, sub, MrrAmount.Eur(59m), MrrAmount.Eur(59m), RevenueEventType.Expansion, "test", null);
        await _db.SaveChangesAsync();

        _db.SubscriptionRevenueEvents.Should().BeEmpty();
    }

    [Theory]
    [InlineData(RevenueEventType.PastDue)]
    [InlineData(RevenueEventType.Recovered)]
    [InlineData(RevenueEventType.Paused)]
    [InlineData(RevenueEventType.Resumed)]
    public async Task Record_UnchangedAmount_StateOnlyType_StillAddsRow(RevenueEventType type)
    {
        Subscription sub = NewSubscription();

        RevenueEventRecorder.Record(_db, sub, MrrAmount.Eur(59m), MrrAmount.Eur(59m), type, "test", null);
        await _db.SaveChangesAsync();

        SubscriptionRevenueEvent row = _db.SubscriptionRevenueEvents.Single();
        row.Type.Should().Be(type);
        row.MrrBefore.Should().Be(59m);
        row.MrrAfter.Should().Be(59m);
    }

    [Fact]
    public async Task Record_CopiesSubscriptionFacts_AndUsesRealStripeEventIdWhenGiven()
    {
        Subscription sub = NewSubscription();

        RevenueEventRecorder.Record(_db, sub, MrrAmount.Eur(0m), MrrAmount.Eur(59m), RevenueEventType.New, "SomeHandler", "evt_123");
        await _db.SaveChangesAsync();

        SubscriptionRevenueEvent row = _db.SubscriptionRevenueEvents.Single();
        row.SubscriptionId.Should().Be(sub.Id);
        row.StudioId.Should().Be(sub.StudioId);
        row.PlanId.Should().Be(sub.PlanId);
        row.Interval.Should().Be(BillingInterval.Monthly);
        row.Source.Should().Be("SomeHandler");
        row.StripeEventId.Should().Be("evt_123");
    }

    [Fact]
    public async Task Record_NoStripeEventId_BuildsDeterministicSyntheticKeyFromOccurredAt()
    {
        Subscription sub = NewSubscription();
        DateTime at = new(2026, 3, 1, 10, 0, 0, DateTimeKind.Utc);

        RevenueEventRecorder.Record(_db, sub, MrrAmount.Eur(0m), MrrAmount.Eur(59m), RevenueEventType.New, "SomeHandler", null, at);
        await _db.SaveChangesAsync();

        _db.SubscriptionRevenueEvents.Single().StripeEventId
            .Should().Be($"SomeHandler:{sub.Id}:New:{at:O}");
    }

    [Fact]
    public void MrrBeforeActivation_OnlyCountsAnAlreadyBillingSubscription()
    {
        RevenueEventRecorder.MrrBeforeActivation(NewSubscription(SubscriptionStatus.Active)).Should().Be(MrrAmount.Eur(59m));
        RevenueEventRecorder.MrrBeforeActivation(NewSubscription(SubscriptionStatus.Cancelled)).Should().Be(MrrAmount.None);
        RevenueEventRecorder.MrrBeforeActivation(NewSubscription(SubscriptionStatus.Trialing)).Should().Be(MrrAmount.None);
        RevenueEventRecorder.MrrBeforeActivation(NewSubscription(SubscriptionStatus.GracePeriod)).Should().Be(MrrAmount.None);
    }

    [Fact]
    public async Task RecordActivationAsync_FirstTime_IsNew_ThenReactivationAfterwards()
    {
        Subscription sub = NewSubscription(SubscriptionStatus.Cancelled);
        _db.Subscriptions.Add(sub);
        await _db.SaveChangesAsync();

        await RevenueEventRecorder.RecordActivationAsync(_db, sub, MrrAmount.Eur(0m), MrrAmount.Eur(59m), "test", ActivatedAt, default);
        await _db.SaveChangesAsync();
        await RevenueEventRecorder.RecordActivationAsync(_db, sub, MrrAmount.Eur(0m), MrrAmount.Eur(59m), "test", ActivatedAt, default);
        await _db.SaveChangesAsync();

        _db.SubscriptionRevenueEvents.OrderBy(e => e.CreatedAt).Select(e => e.Type)
            .Should().Equal(RevenueEventType.New, RevenueEventType.Reactivation);
    }

    [Fact]
    public async Task RecordActivationAsync_AlreadyBilling_IsExpansionOrContractionNotNew()
    {
        Subscription up = NewSubscription();
        Subscription down = NewSubscription();
        _db.Subscriptions.AddRange(up, down);
        await _db.SaveChangesAsync();

        await RevenueEventRecorder.RecordActivationAsync(_db, up, MrrAmount.Eur(59m), MrrAmount.Eur(79m), "test", ActivatedAt, default);
        await RevenueEventRecorder.RecordActivationAsync(_db, down, MrrAmount.Eur(79m), MrrAmount.Eur(59m), "test", ActivatedAt, default);
        await _db.SaveChangesAsync();

        _db.SubscriptionRevenueEvents.Single(e => e.SubscriptionId == up.Id).Type.Should().Be(RevenueEventType.Expansion);
        _db.SubscriptionRevenueEvents.Single(e => e.SubscriptionId == down.Id).Type.Should().Be(RevenueEventType.Contraction);
    }

    [Fact]
    public async Task RecordActivationAsync_FreePlan_ZeroToZero_AddsNoRow()
    {
        Subscription sub = NewSubscription(SubscriptionStatus.Trialing);
        sub.BilledUnitAmount = 0m;

        await RevenueEventRecorder.RecordActivationAsync(_db, sub, MrrAmount.Eur(0m), MrrAmount.Eur(0m), "test", ActivatedAt, default);
        await _db.SaveChangesAsync();

        _db.SubscriptionRevenueEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task LatestTypeAsync_ReturnsMostRecentByOccurredAtThenInsertion_OrNullWhenEmpty()
    {
        Subscription sub = NewSubscription();
        (await RevenueEventRecorder.LatestTypeAsync(_db, sub.Id, default)).Should().BeNull();

        RevenueEventRecorder.Record(_db, sub, MrrAmount.Eur(0m), MrrAmount.Eur(59m), RevenueEventType.New, "t", null, new DateTime(2026, 2, 1, 0, 0, 0, DateTimeKind.Utc));
        RevenueEventRecorder.Record(_db, sub, MrrAmount.Eur(59m), MrrAmount.Eur(59m), RevenueEventType.Paused, "t", null, new DateTime(2026, 5, 12, 0, 0, 0, DateTimeKind.Utc));
        await _db.SaveChangesAsync();

        (await RevenueEventRecorder.LatestTypeAsync(_db, sub.Id, default)).Should().Be(RevenueEventType.Paused);
    }

    // ── PB8: the idempotency key ──────────────────────────────────────────────────────────────────────────────

    private static SubscriptionRevenueEvent Row(Guid subscriptionId, RevenueEventType type, decimal before, decimal after, string source) => new()
    {
        SubscriptionId = subscriptionId,
        StudioId = Guid.NewGuid(),
        Type = type,
        MrrBefore = before,
        MrrAfter = after,
        Source = source,
        OccurredAt = DateTime.UtcNow,
    };

    [Fact]
    public void IdempotencyKey_IsTheSame_WhoeverWritesTheMovement()
    {
        Guid subscriptionId = Guid.NewGuid();
        Guid follows = Guid.NewGuid();

        string fromTheJob = RevenueEventRecorder.IdempotencyKeyFor(
            Row(subscriptionId, RevenueEventType.Churn, 29m, 0m, "grace-period-end"), follows);
        string fromTheSweep = RevenueEventRecorder.IdempotencyKeyFor(
            Row(subscriptionId, RevenueEventType.Churn, 29m, 0m, "lifecycle-sweep"), follows);

        fromTheSweep.Should().Be(fromTheJob, "the source was what let two churn rows through");
        fromTheJob.Should().Be($"{subscriptionId:N}:Churn:29.00:0.00:{follows:N}");
    }

    [Fact]
    public void IdempotencyKey_Differs_ForAnotherType_Amount_OrRowItFollows()
    {
        Guid subscriptionId = Guid.NewGuid();
        Guid follows = Guid.NewGuid();
        string key = RevenueEventRecorder.IdempotencyKeyFor(Row(subscriptionId, RevenueEventType.Expansion, 10m, 20m, "s"), follows);

        string[] others =
        [
            RevenueEventRecorder.IdempotencyKeyFor(Row(subscriptionId, RevenueEventType.Reactivation, 10m, 20m, "s"), follows),
            RevenueEventRecorder.IdempotencyKeyFor(Row(subscriptionId, RevenueEventType.Expansion, 10m, 40m, "s"), follows),
            RevenueEventRecorder.IdempotencyKeyFor(Row(subscriptionId, RevenueEventType.Expansion, 10m, 20m, "s"), Guid.NewGuid()),
            RevenueEventRecorder.IdempotencyKeyFor(Row(subscriptionId, RevenueEventType.Expansion, 10m, 20m, "s"), null),
            RevenueEventRecorder.IdempotencyKeyFor(Row(Guid.NewGuid(), RevenueEventType.Expansion, 10m, 20m, "s"), follows),
        ];

        others.Should().NotContain(key).And.OnlyHaveUniqueItems();
    }

    [Fact]
    public void IdempotencyKey_FitsItsColumn_AndDoesNotDependOnTheMachinesCulture()
    {
        System.Globalization.CultureInfo before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            // A culture that writes 1234,5 would otherwise give a different key on another machine.
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("sq-AL");
            string key = RevenueEventRecorder.IdempotencyKeyFor(
                Row(Guid.NewGuid(), RevenueEventType.Reactivation, 99999999.99m, 99999999.99m, "s"), Guid.NewGuid());

            key.Should().Contain(":99999999.99:99999999.99:");
            key.Length.Should().BeLessThanOrEqualTo(128);
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = before;
        }
    }

    // ── MRR2 (11 Dec 2026): amounts carry their currency ─────────────────

    [Fact]
    public async Task Record_EuroAmounts_AreMarkedEuro()
    {
        RevenueEventRecorder.Record(_db, NewSubscription(), MrrAmount.None, MrrAmount.Eur(59m), RevenueEventType.New, "test", null);
        await _db.SaveChangesAsync();

        SubscriptionRevenueEvent row = _db.SubscriptionRevenueEvents.Single();
        row.Currency.Should().Be("eur");
        row.PreviousCurrency.Should().BeNull();
    }

    [Theory]
    [InlineData(0, 400, RevenueEventType.New)]
    [InlineData(400, 4_000, RevenueEventType.Expansion)]
    [InlineData(4_000, 0, RevenueEventType.Churn)]      // the 0 is "no revenue", not "euros"
    public async Task Record_LekAmounts_AreMarkedLek_AtBothEndsOfTheSubscription(int before, int after, RevenueEventType type)
    {
        static MrrAmount Of(int lek) => lek == 0 ? MrrAmount.None : MrrAmount.Lek(lek);

        RevenueEventRecorder.Record(_db, NewSubscription(), Of(before), Of(after), type, "test", null);
        await _db.SaveChangesAsync();

        SubscriptionRevenueEvent row = _db.SubscriptionRevenueEvents.Single();
        row.Type.Should().Be(type);
        row.MrrBefore.Should().Be(before);
        row.MrrAfter.Should().Be(after);
        row.Currency.Should().Be("all");
        row.PreviousCurrency.Should().BeNull();
    }

    [Theory]
    [InlineData(49, 4_000)]
    [InlineData(400, 400)]     // the same number is not the same amount
    public async Task Record_FromEurosToLek_IsOneCurrencyChange_WhateverTheCallerCalledIt(int euros, int lek)
    {
        RevenueEventRecorder.Record(
            _db, NewSubscription(), MrrAmount.Eur(euros), MrrAmount.Lek(lek), RevenueEventType.Expansion, "test", null);
        await _db.SaveChangesAsync();

        SubscriptionRevenueEvent row = _db.SubscriptionRevenueEvents.Single();
        row.Type.Should().Be(RevenueEventType.CurrencyChange);
        (row.MrrBefore, row.PreviousCurrency).Should().Be((euros, "eur"));
        (row.MrrAfter, row.Currency).Should().Be((lek, "all"));
    }

    [Fact]
    public async Task RecordActivationAsync_FromAFreePlanInEurosToLek_IsNew_NotACurrencyChange()
    {
        // FreePlanState leaves "0 euros" on the row; a studio that pays nothing has no currency to change from.
        Subscription sub = NewSubscription();
        sub.BilledUnitAmount = 0m;
        MrrAmount before = RevenueEventRecorder.MrrBeforeActivation(sub);

        await RevenueEventRecorder.RecordActivationAsync(_db, sub, before, MrrAmount.Lek(400m), "test", ActivatedAt, default);
        await _db.SaveChangesAsync();

        _db.SubscriptionRevenueEvents.Single().Type.Should().Be(RevenueEventType.New);
    }

    [Fact]
    public void MrrBeforeActivation_OfALekPlan_IsInLek()
    {
        Subscription sub = NewSubscription();
        sub.BilledUnitAmount = 24_000m;
        sub.BilledCurrency = "ALL";
        sub.BillingInterval = BillingInterval.Yearly;

        RevenueEventRecorder.MrrBeforeActivation(sub).Should().Be(MrrAmount.Lek(2_000m));
    }

    [Fact]
    public void IdempotencyKey_TellsCurrenciesApart_AndStillFitsItsColumn()
    {
        Guid subscriptionId = Guid.NewGuid();
        Guid follows = Guid.NewGuid();
        string KeyOf(string currency, string? previous)
        {
            SubscriptionRevenueEvent row = Row(subscriptionId, RevenueEventType.CurrencyChange, 99999999.99m, 99999999.99m, "s");
            row.Currency = currency;
            row.PreviousCurrency = previous;
            return RevenueEventRecorder.IdempotencyKeyFor(row, follows);
        }

        string[] keys = [KeyOf("eur", null), KeyOf("all", null), KeyOf("all", "eur"), KeyOf("eur", "all")];

        keys.Should().OnlyHaveUniqueItems().And.OnlyContain(k => k.Length <= 128);
    }
}
