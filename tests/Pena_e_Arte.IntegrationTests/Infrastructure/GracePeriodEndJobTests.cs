using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Jobs;
using Pena_e_Arte.Infrastructure.Persistence;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

[Collection("Database")]
public class GracePeriodEndJobTests(DatabaseFixture fixture)
{
    private GracePeriodEndJob CreateSut(AppDbContext db) => new(db, TimeProvider.System, NullLogger<GracePeriodEndJob>.Instance);

    // W9: Free is the only outcome (before, Stripe mode ended a grace period on Cancelled).
    [Fact]
    public async Task ExecuteAsync_GracePeriodSubscription_MovesToFree_NeverCancelled()
    {
        Guid freePlanId = await FreePlanSeed.EnsureAsync(fixture);
        Guid studioId = await SeedSubscription(SubscriptionStatus.GracePeriod);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        Subscription? sub = await verify.Subscriptions.FirstOrDefaultAsync(s => s.StudioId == studioId);
        sub!.Status.Should().Be(SubscriptionStatus.Active);
        sub.PlanId.Should().Be(freePlanId);
    }

    [Fact]
    public async Task ExecuteAsync_TrialingSubscription_DoesNotChangeStatus()
    {
        Guid studioId = await SeedSubscription(SubscriptionStatus.Trialing);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        Subscription? sub = await verify.Subscriptions.FirstOrDefaultAsync(s => s.StudioId == studioId);
        sub!.Status.Should().Be(SubscriptionStatus.Trialing);
    }

    [Fact]
    public async Task ExecuteAsync_ActiveSubscription_DoesNotChangeStatus()
    {
        Guid studioId = await SeedSubscription(SubscriptionStatus.Active);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        Subscription? sub = await verify.Subscriptions.FirstOrDefaultAsync(s => s.StudioId == studioId);
        sub!.Status.Should().Be(SubscriptionStatus.Active);
    }

    [Fact]
    public async Task ExecuteAsync_UnknownStudioId_DoesNotThrow()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        Func<Task> act = () => CreateSut(db).ExecuteAsync(Guid.NewGuid());

        await act.Should().NotThrowAsync();
    }

    [Fact]
    public async Task ExecuteAsync_OnlyTargetsSpecifiedStudio_OtherGracePeriodSubscriptionsUnchanged()
    {
        await FreePlanSeed.EnsureAsync(fixture);
        Guid targetStudio = await SeedSubscription(SubscriptionStatus.GracePeriod);
        Guid otherStudio = await SeedSubscription(SubscriptionStatus.GracePeriod);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(targetStudio);

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        Subscription? otherSub = await verify.Subscriptions.FirstOrDefaultAsync(s => s.StudioId == otherStudio);
        otherSub!.Status.Should().Be(SubscriptionStatus.GracePeriod);
    }

    [Fact]
    public async Task ExecuteAsync_GraceEndMovedIntoTheFuture_SkipsAndKeepsGracePeriod()
    {
        Guid studioId = await SeedSubscription(SubscriptionStatus.GracePeriod, gracePeriodEnd: DateTime.UtcNow.AddDays(3));

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        Subscription? sub = await verify.Subscriptions.FirstOrDefaultAsync(s => s.StudioId == studioId);
        sub!.Status.Should().Be(SubscriptionStatus.GracePeriod);
        (await verify.SubscriptionRevenueEvents.CountAsync(e => e.StudioId == studioId)).Should().Be(0);
    }

    // W1 S3 R14: grace ends on Free, not Cancelled; churn is recorded only when the studio had paid.
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 0)]
    public async Task ExecuteAsync_GraceEnds_MovesTheStudioToFree(bool hadPaid, int churnRows)
    {
        Guid freePlanId = await FreePlanSeed.EnsureAsync(fixture);
        Guid studioId = await SeedSubscription(SubscriptionStatus.GracePeriod, billedUnitAmount: 22m, withPaidInvoice: hadPaid);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        Subscription sub = await verify.Subscriptions.SingleAsync(s => s.StudioId == studioId);
        sub.Status.Should().Be(SubscriptionStatus.Active);
        sub.PlanId.Should().Be(freePlanId);
        (await verify.SubscriptionRevenueEvents.CountAsync(e => e.SubscriptionId == sub.Id && e.Type == RevenueEventType.Churn))
            .Should().Be(churnRows);
    }

    private async Task<Guid> SeedSubscription(
        SubscriptionStatus status, decimal? billedUnitAmount = null, bool withPaidInvoice = false,
        DateTime? gracePeriodEnd = null)
    {
        await using AppDbContext ctx = fixture.CreateDbContext(Guid.Empty);

        Studio studio = new()
        {
            Name = $"Studio {Guid.NewGuid():N}"[..20],
            Slug = $"gp-{Guid.NewGuid():N}"[..20],
            City = "Lisboa",
            IsActive = true,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-7)
        };
        ctx.Studios.Add(studio);
        await ctx.SaveChangesAsync();

        ctx.Subscriptions.Add(new Subscription
        {
            StudioId = studio.Id,
            Status = status,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-7),
            GracePeriodEnd = gracePeriodEnd ?? DateTime.UtcNow.AddDays(-1),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(-7),
            BilledUnitAmount = billedUnitAmount,
            BilledQuantity = billedUnitAmount is null ? null : 1,
            BilledCurrency = billedUnitAmount is null ? null : "eur",
        });
        await ctx.SaveChangesAsync();

        if (withPaidInvoice)
        {
            Subscription sub = await ctx.Subscriptions.SingleAsync(s => s.StudioId == studio.Id);
            ctx.SubscriptionInvoicePayments.Add(new SubscriptionInvoicePayment
            {
                SubscriptionId = sub.Id,
                StudioId = studio.Id,
                PokChargeId = $"charge-{Guid.NewGuid():N}",
                AmountPaid = billedUnitAmount ?? 0m,
                Currency = "eur",
                PaidAt = DateTime.UtcNow.AddMonths(-2),
            });
            await ctx.SaveChangesAsync();
        }

        return studio.Id;
    }

    // ── Revenue ledger ────────────────────────────────────────────────────

    [Fact]
    public async Task ExecuteAsync_GracePeriodWithNoPriorPayment_WritesNoChurnEvent()
    {
        await FreePlanSeed.EnsureAsync(fixture);
        Guid studioId = await SeedSubscription(SubscriptionStatus.GracePeriod, billedUnitAmount: 59m);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        (await verify.SubscriptionRevenueEvents.CountAsync(e => e.StudioId == studioId)).Should().Be(0);
    }

    [Fact]
    public async Task ExecuteAsync_GracePeriodAfterAtLeastOnePaidInvoice_WritesOneChurnEvent()
    {
        await FreePlanSeed.EnsureAsync(fixture);
        Guid studioId = await SeedSubscription(
            SubscriptionStatus.GracePeriod, billedUnitAmount: 59m, withPaidInvoice: true);

        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        await CreateSut(db).ExecuteAsync(studioId);

        await using AppDbContext verify = fixture.CreateDbContext(Guid.Empty);
        SubscriptionRevenueEvent ledgerEvent =
            await verify.SubscriptionRevenueEvents.SingleAsync(e => e.StudioId == studioId);
        ledgerEvent.Type.Should().Be(RevenueEventType.Churn);
        ledgerEvent.MrrBefore.Should().Be(59m);
        ledgerEvent.MrrAfter.Should().Be(0m);
        ledgerEvent.Source.Should().Be(nameof(GracePeriodEndJob));
    }
}
