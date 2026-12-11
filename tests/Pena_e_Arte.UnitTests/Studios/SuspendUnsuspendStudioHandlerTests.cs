using FluentAssertions;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Pena_e_Arte.Application.Studios.Commands;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.UnitTests.Helpers;

namespace Pena_e_Arte.UnitTests.Studios;

public class SuspendUnsuspendStudioHandlerTests
{
    private readonly FakeDbContext _db = FakeDbContext.Create();
    private readonly ISubscriptionAccessService _access = Substitute.For<ISubscriptionAccessService>();
    private readonly IPokSubscriptionClient _pok = Substitute.For<IPokSubscriptionClient>();

    // W9: suspending and unsuspending call no billing provider for a studio that is not billed on POK (before, a
    // Stripe-billed studio's collection was paused and resumed). The POK-billed case is in PokCancelTests.
    private SuspendStudioHandler CreateSuspendSut() =>
        new(_db, _access, TestPokCancellation.Create(_db, _pok), Substitute.For<IJobScheduler>(), NullLogger<SuspendStudioHandler>.Instance);

    private UnsuspendStudioHandler CreateUnsuspendSut() =>
        new(_db, _access);

    private async Task<Studio> SeedStudioAsync(
        bool isActive, SubscriptionStatus status = SubscriptionStatus.Active)
    {
        Studio studio = new()
        {
            Name = $"Studio-{Guid.NewGuid():N}"[..20],
            Slug = Guid.NewGuid().ToString("N")[..20],
            City = "Porto",
            OwnerEmail = $"{Guid.NewGuid():N}@test.com",
            IsActive = isActive,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-30),
        };
        _db.Studios.Add(studio);
        await _db.SaveChangesAsync();

        _db.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            Status = status,
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        return studio;
    }

    [Theory]
    [InlineData(SubscriptionStatus.Active)]
    [InlineData(SubscriptionStatus.Cancelled)]
    public async Task Suspend_StudioNotBilledOnPok_Deactivates_InvalidatesTheCache_AndCallsNoProvider(
        SubscriptionStatus status)
    {
        Studio studio = await SeedStudioAsync(isActive: true, status);

        SuspendStudioResponse response = await CreateSuspendSut().Handle(new SuspendStudioCommand(studio.Id), default);

        response.PokCancelPending.Should().BeFalse();
        _db.Studios.Single(s => s.Id == studio.Id).IsActive.Should().BeFalse();
        await _access.Received(1).InvalidateCacheAsync(studio.Id, Arg.Any<CancellationToken>());
        _pok.ReceivedCalls().Should().BeEmpty();
    }

    [Fact]
    public async Task Unsuspend_ReactivatesTheStudio()
    {
        Studio studio = await SeedStudioAsync(isActive: false);

        await CreateUnsuspendSut().Handle(new UnsuspendStudioCommand(studio.Id), default);

        _db.Studios.Single(s => s.Id == studio.Id).IsActive.Should().BeTrue();
    }

    // ── Revenue ledger ────────────────────────────────────────────────────

    private async Task SetBilled(Guid studioId, decimal amount, string currency = "eur")
    {
        Subscription sub = _db.Subscriptions.Single(s => s.StudioId == studioId);
        sub.BilledUnitAmount = amount;
        sub.BilledQuantity = 1;
        sub.BilledCurrency = currency;
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();
    }

    private List<RevenueEventType> LedgerTypesInOrder() =>
        _db.SubscriptionRevenueEvents.OrderBy(e => e.OccurredAt).ThenBy(e => e.CreatedAt)
            .Select(e => e.Type).ToList();

    [Fact]
    public async Task Suspend_ActiveBillingStudio_WritesPausedWithUnchangedMrr()
    {
        Studio studio = await SeedStudioAsync(isActive: true);
        await SetBilled(studio.Id, 59m);

        await CreateSuspendSut().Handle(new SuspendStudioCommand(studio.Id), default);

        SubscriptionRevenueEvent ledgerEvent = _db.SubscriptionRevenueEvents.Single();
        ledgerEvent.Type.Should().Be(RevenueEventType.Paused);
        ledgerEvent.MrrBefore.Should().Be(59m);
        ledgerEvent.MrrAfter.Should().Be(59m);
    }

    [Fact]
    public async Task SuspendThenUnsuspend_WritesPausedThenResumed()
    {
        Studio studio = await SeedStudioAsync(isActive: true);
        await SetBilled(studio.Id, 59m);

        await CreateSuspendSut().Handle(new SuspendStudioCommand(studio.Id), default);
        _db.ChangeTracker.Clear();
        await CreateUnsuspendSut().Handle(new UnsuspendStudioCommand(studio.Id), default);

        LedgerTypesInOrder().Should().Equal(RevenueEventType.Paused, RevenueEventType.Resumed);
    }

    [Fact]
    public async Task SuspendThenUnsuspend_AStudioPayingInLek_WritesBothInLek()
    {
        Studio studio = await SeedStudioAsync(isActive: true);
        await SetBilled(studio.Id, 4_000m, "all");

        await CreateSuspendSut().Handle(new SuspendStudioCommand(studio.Id), default);
        _db.ChangeTracker.Clear();
        await CreateUnsuspendSut().Handle(new UnsuspendStudioCommand(studio.Id), default);

        LedgerTypesInOrder().Should().Equal(RevenueEventType.Paused, RevenueEventType.Resumed);
        _db.SubscriptionRevenueEvents.Should().OnlyContain(e => e.Currency == "all" && e.MrrBefore == 4_000m && e.MrrAfter == 4_000m);
    }

    [Fact]
    public async Task Suspend_AlreadyPaused_WritesNoSecondPausedEvent()
    {
        Studio studio = await SeedStudioAsync(isActive: true);
        await SetBilled(studio.Id, 59m);

        await CreateSuspendSut().Handle(new SuspendStudioCommand(studio.Id), default);
        _db.ChangeTracker.Clear();
        await CreateSuspendSut().Handle(new SuspendStudioCommand(studio.Id), default);

        _db.SubscriptionRevenueEvents.Count().Should().Be(1);
    }

    [Theory]
    [InlineData(SubscriptionStatus.Trialing)]
    [InlineData(SubscriptionStatus.PastDue)]
    [InlineData(SubscriptionStatus.Cancelled)]
    public async Task Suspend_SubscriptionNotActivelyBilling_WritesNoEvent(SubscriptionStatus status)
    {
        Studio studio = await SeedStudioAsync(isActive: true, status);
        await SetBilled(studio.Id, 59m);

        await CreateSuspendSut().Handle(new SuspendStudioCommand(studio.Id), default);

        _db.SubscriptionRevenueEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task Suspend_FreePlanZeroMrr_WritesNoEvent()
    {
        Studio studio = await SeedStudioAsync(isActive: true);
        await SetBilled(studio.Id, 0m);

        await CreateSuspendSut().Handle(new SuspendStudioCommand(studio.Id), default);

        _db.SubscriptionRevenueEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task Unsuspend_NeverPaused_WritesNoResumedEvent()
    {
        Studio studio = await SeedStudioAsync(isActive: false);
        await SetBilled(studio.Id, 59m);

        await CreateUnsuspendSut().Handle(new UnsuspendStudioCommand(studio.Id), default);

        _db.SubscriptionRevenueEvents.Should().BeEmpty();
    }

    [Fact]
    public async Task Unsuspend_SubscriptionCancelledWhileSuspended_DoesNotResurrectIt()
    {
        Studio studio = await SeedStudioAsync(isActive: true);
        await SetBilled(studio.Id, 59m);
        await CreateSuspendSut().Handle(new SuspendStudioCommand(studio.Id), default);
        _db.ChangeTracker.Clear();

        Subscription sub = _db.Subscriptions.Single(s => s.StudioId == studio.Id);
        sub.Status = SubscriptionStatus.Cancelled;
        _db.SubscriptionRevenueEvents.Add(new SubscriptionRevenueEvent
        {
            SubscriptionId = sub.Id,
            StudioId = studio.Id,
            OccurredAt = DateTime.UtcNow.AddSeconds(1),
            Type = RevenueEventType.Churn,
            MrrBefore = 59m,
            MrrAfter = 0m,
            Source = "seed",
            StripeEventId = "seed-churn",
        });
        await _db.SaveChangesAsync();
        _db.ChangeTracker.Clear();

        await CreateUnsuspendSut().Handle(new UnsuspendStudioCommand(studio.Id), default);

        LedgerTypesInOrder().Should().Equal(RevenueEventType.Paused, RevenueEventType.Churn);
    }
}
