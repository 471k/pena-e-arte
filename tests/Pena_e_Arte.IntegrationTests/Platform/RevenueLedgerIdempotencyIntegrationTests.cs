using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Platform;

/// <summary>
/// PB8 (6 Dec 2026): a revenue-ledger movement is written once, whoever writes it. Real MySQL, because the second
/// half of the rule is a unique index refusing an insert. See <c>RevenueLedgerIdempotency</c>.
/// </summary>
[Collection("Database")]
public class RevenueLedgerIdempotencyIntegrationTests(DatabaseFixture fixture)
{
    // The two sources of the known case: the per-studio grace job and the hourly sweep ending the same grace period.
    private const string GraceJob = "grace-period-end";
    private const string Sweep = "lifecycle-sweep";

    [Fact]
    public async Task TwoWritersEndingTheSameGracePeriod_OneAfterTheOther_WriteOneChurn()
    {
        Guid subscriptionId = await SeedBillingSubscriptionAsync(mrr: 29m);

        await using AppDbContext first = fixture.CreateDbContext(Guid.Empty);
        await using AppDbContext second = fixture.CreateDbContext(Guid.Empty);
        // Both read the subscription while it is still billing.
        Subscription seenByFirst = await first.Subscriptions.SingleAsync(s => s.Id == subscriptionId);
        Subscription seenBySecond = await second.Subscriptions.SingleAsync(s => s.Id == subscriptionId);

        RevenueEventRecorder.Record(first, seenByFirst, MrrAmount.Eur(29m), MrrAmount.Eur(0m), RevenueEventType.Churn, GraceJob, stripeEventId: null);
        await first.SaveChangesAsync();
        RevenueEventRecorder.Record(second, seenBySecond, MrrAmount.Eur(29m), MrrAmount.Eur(0m), RevenueEventType.Churn, Sweep, stripeEventId: null);
        await second.SaveChangesAsync();

        List<SubscriptionRevenueEvent> churns = await ChurnsAsync(subscriptionId);
        churns.Should().ContainSingle().Which.Source.Should().Be(GraceJob);
    }

    [Fact]
    public async Task TwoOverlappingWriters_TheSecondIsRefusedByTheIndex_AndTheRestOfItsWorkIsSaved()
    {
        Guid subscriptionId = await SeedBillingSubscriptionAsync(mrr: 29m);
        DateTime newPeriodEnd = new(2031, 1, 15, 0, 0, 0, DateTimeKind.Utc);

        await using AppDbContext first = fixture.CreateDbContext(Guid.Empty);
        await using AppDbContext second = fixture.CreateDbContext(Guid.Empty);

        // The second writer works inside a transaction that started before the first one saved. MySQL's default
        // isolation gives it one view of the data from its first read on, so it cannot see the first writer's row.
        await using IDbContextTransaction transaction = await second.Database.BeginTransactionAsync();
        Subscription seenBySecond = await second.Subscriptions.SingleAsync(s => s.Id == subscriptionId);
        (await second.SubscriptionRevenueEvents.CountAsync(e => e.SubscriptionId == subscriptionId)).Should().Be(1);

        Subscription seenByFirst = await first.Subscriptions.SingleAsync(s => s.Id == subscriptionId);
        RevenueEventRecorder.Record(first, seenByFirst, MrrAmount.Eur(29m), MrrAmount.Eur(0m), RevenueEventType.Churn, GraceJob, stripeEventId: null);
        await first.SaveChangesAsync();

        // Proof that only the index can stop the second row: the second writer still sees one ledger row.
        (await second.SubscriptionRevenueEvents.AsNoTracking().CountAsync(e => e.SubscriptionId == subscriptionId))
            .Should().Be(1, "the second writer's view predates the first writer's save");

        RevenueEventRecorder.Record(second, seenBySecond, MrrAmount.Eur(29m), MrrAmount.Eur(0m), RevenueEventType.Churn, Sweep, stripeEventId: null);
        seenBySecond.CurrentPeriodEnd = newPeriodEnd;
        Func<Task> save = async () =>
        {
            await second.SaveChangesAsync();
            await transaction.CommitAsync();
        };

        await save.Should().NotThrowAsync("a refused ledger row is the expected result of a race, not a failure");

        (await ChurnsAsync(subscriptionId)).Should().ContainSingle().Which.Source.Should().Be(GraceJob);
        await using AppDbContext check = fixture.CreateDbContext(Guid.Empty);
        (await check.Subscriptions.AsNoTracking().SingleAsync(s => s.Id == subscriptionId))
            .CurrentPeriodEnd.Should().Be(newPeriodEnd, "the rest of the second writer's unit of work is saved");
    }

    [Fact]
    public async Task ManyWritersAtTheSameMoment_WriteOneRow_AndNoneFails()
    {
        Guid subscriptionId = await SeedBillingSubscriptionAsync(mrr: 49m);
        const int writers = 8;
        using Barrier allReady = new(writers);

        Task[] work = Enumerable.Range(0, writers).Select(i => Task.Run(async () =>
        {
            await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
            Subscription subscription = await db.Subscriptions.SingleAsync(s => s.Id == subscriptionId);
            RevenueEventRecorder.Record(db, subscription, MrrAmount.Eur(49m), MrrAmount.Eur(0m), RevenueEventType.Churn, $"writer-{i}", stripeEventId: null);
            allReady.SignalAndWait(TimeSpan.FromSeconds(30));
            await db.SaveChangesAsync();
        })).ToArray();

        Func<Task> all = () => Task.WhenAll(work);

        await all.Should().NotThrowAsync();
        (await ChurnsAsync(subscriptionId)).Should().ContainSingle();
    }

    // The row a real movement follows is what tells it from a repeat. A key built from the type, the amounts and a
    // time bucket would have refused the third row here, and the ledger's latest row (which decides MRR) would be wrong.
    [Fact]
    public async Task UpgradeDowngradeUpgrade_InsideAMinute_AreThreeRows_AndMrrIsTheLastOne()
    {
        Guid subscriptionId = await SeedBillingSubscriptionAsync(mrr: 10m);
        DateTime t = DateTime.UtcNow;

        await RecordAndSaveAsync(subscriptionId, 10m, 20m, RevenueEventType.Expansion, "change-plan", t.AddSeconds(1));
        await RecordAndSaveAsync(subscriptionId, 20m, 10m, RevenueEventType.Contraction, "change-plan", t.AddSeconds(2));
        await RecordAndSaveAsync(subscriptionId, 10m, 20m, RevenueEventType.Expansion, "change-plan", t.AddSeconds(3));

        List<SubscriptionRevenueEvent> rows = await RowsAsync(subscriptionId);
        rows.Select(r => r.Type).Should().Equal(
            RevenueEventType.New, RevenueEventType.Expansion, RevenueEventType.Contraction, RevenueEventType.Expansion);
        rows.Select(r => r.IdempotencyKey).Should().OnlyHaveUniqueItems().And.NotContainNulls();
        RevenueLedgerRules.MrrAt(rows, t.AddMinutes(1)).Should().Be(20m);
    }

    [Fact]
    public async Task TheSameMovementAgain_AfterTheWindow_IsWritten()
    {
        Guid subscriptionId = await SeedBillingSubscriptionAsync(mrr: 10m);
        DateTime t = DateTime.UtcNow;

        await RecordAndSaveAsync(subscriptionId, 10m, 10m, RevenueEventType.PastDue, "invoice.payment_failed", t.AddSeconds(1));
        await RecordAndSaveAsync(subscriptionId, 10m, 10m, RevenueEventType.PastDue, "invoice.payment_failed", t.AddSeconds(30));
        await RecordAndSaveAsync(subscriptionId, 10m, 10m, RevenueEventType.PastDue, "invoice.payment_failed", t.AddSeconds(62));

        // The second is within 60 seconds of the first (the ledger's own rule for one movement); the third is not.
        (await RowsAsync(subscriptionId)).Count(r => r.Type == RevenueEventType.PastDue).Should().Be(2);
    }

    [Fact]
    public async Task DifferentAmountsFromTheSameState_AreBothWritten()
    {
        Guid subscriptionId = await SeedBillingSubscriptionAsync(mrr: 10m);
        DateTime t = DateTime.UtcNow;

        await using AppDbContext first = fixture.CreateDbContext(Guid.Empty);
        await using AppDbContext second = fixture.CreateDbContext(Guid.Empty);
        Subscription seenByFirst = await first.Subscriptions.SingleAsync(s => s.Id == subscriptionId);
        Subscription seenBySecond = await second.Subscriptions.SingleAsync(s => s.Id == subscriptionId);

        RevenueEventRecorder.Record(first, seenByFirst, MrrAmount.Eur(10m), MrrAmount.Eur(20m), RevenueEventType.Expansion, "a", null, t.AddSeconds(1));
        await first.SaveChangesAsync();
        RevenueEventRecorder.Record(second, seenBySecond, MrrAmount.Eur(10m), MrrAmount.Eur(40m), RevenueEventType.Expansion, "b", null, t.AddSeconds(2));
        await second.SaveChangesAsync();

        (await RowsAsync(subscriptionId)).Count(r => r.Type == RevenueEventType.Expansion).Should().Be(2);
    }

    [Fact]
    public async Task SeveralRowsInOneSave_FollowEachOther()
    {
        (Guid subscriptionId, _) = await SeedSubscriptionAsync();
        DateTime t = new(2026, 3, 1, 9, 0, 0, DateTimeKind.Utc);

        await using (AppDbContext db = fixture.CreateDbContext(Guid.Empty))
        {
            Subscription subscription = await db.Subscriptions.SingleAsync(s => s.Id == subscriptionId);
            // Added in the wrong order on purpose: the backfill's order must not matter, the ledger order does.
            RevenueEventRecorder.Record(db, subscription, MrrAmount.Eur(29m), MrrAmount.Eur(0m), RevenueEventType.Churn, "backfill", null, t.AddDays(40));
            RevenueEventRecorder.Record(db, subscription, MrrAmount.Eur(0m), MrrAmount.Eur(29m), RevenueEventType.New, "backfill", null, t);
            await db.SaveChangesAsync();
        }

        List<SubscriptionRevenueEvent> rows = await RowsAsync(subscriptionId);
        rows.Should().HaveCount(2);
        rows[0].IdempotencyKey.Should().EndWith(":first");
        rows[1].IdempotencyKey.Should().EndWith($":{rows[0].Id:N}");
    }

    [Fact]
    public async Task TheKey_IsUniqueInTheDatabase_AndNullOnOlderRowsIsAllowed()
    {
        (Guid subscriptionId, Guid studioId) = await SeedSubscriptionAsync();
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);

        // Rows from before the key: written straight to the table, as the migration leaves them.
        for (int i = 0; i < 2; i++)
        {
            await db.Database.ExecuteSqlInterpolatedAsync($@"
                INSERT INTO subscription_revenue_events
                    (Id, SubscriptionId, StudioId, OccurredAt, Type, MrrBefore, MrrAfter, Source, StripeEventId, CreatedAt, IdempotencyKey)
                VALUES ({Guid.NewGuid()}, {subscriptionId}, {studioId}, {DateTime.UtcNow}, 'PastDue', 0, 0, 'old', {Guid.NewGuid().ToString()}, {DateTime.UtcNow}, NULL)");
        }

        Func<Task> sameKeyTwice = async () =>
        {
            for (int i = 0; i < 2; i++)
            {
                await db.Database.ExecuteSqlInterpolatedAsync($@"
                    INSERT INTO subscription_revenue_events
                        (Id, SubscriptionId, StudioId, OccurredAt, Type, MrrBefore, MrrAfter, Source, StripeEventId, CreatedAt, IdempotencyKey)
                    VALUES ({Guid.NewGuid()}, {subscriptionId}, {studioId}, {DateTime.UtcNow}, 'PastDue', 0, 0, 'new', {Guid.NewGuid().ToString()}, {DateTime.UtcNow}, {"same-key-" + subscriptionId})");
            }
        };

        (await sameKeyTwice.Should().ThrowAsync<MySqlConnector.MySqlException>()).Which.Number.Should().Be(1062);
    }

    // ── helpers ──────────────────────────────────────────────────────────────────────────────────────────────────

    /// <summary>A subscription whose ledger already holds its New row, so it is billing <paramref name="mrr"/>.</summary>
    private async Task<Guid> SeedBillingSubscriptionAsync(decimal mrr)
    {
        (Guid subscriptionId, _) = await SeedSubscriptionAsync();
        await RecordAndSaveAsync(subscriptionId, 0m, mrr, RevenueEventType.New, "checkout", DateTime.UtcNow.AddDays(-40));
        return subscriptionId;
    }

    private async Task<(Guid SubscriptionId, Guid StudioId)> SeedSubscriptionAsync()
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Studio studio = new()
        {
            Name = $"Ledger Studio {Guid.NewGuid():N}"[..30],
            Slug = Guid.NewGuid().ToString("N")[..20],
            City = "Tirana",
            OwnerEmail = $"{Guid.NewGuid():N}@test.com",
            IsActive = true,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-60),
        };
        Plan plan = new() { Name = $"Ledger-{Guid.NewGuid():N}" };
        plan.Prices.Add(new PlanPrice { Interval = BillingInterval.Monthly, Price = 29m });
        db.Studios.Add(studio);
        db.Plans.Add(plan);
        await db.SaveChangesAsync();

        Subscription subscription = new()
        {
            StudioId = studio.Id,
            PlanId = plan.Id,
            BillingInterval = BillingInterval.Monthly,
            Status = SubscriptionStatus.Active,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-60),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
        };
        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync();
        return (subscription.Id, studio.Id);
    }

    private async Task RecordAndSaveAsync(
        Guid subscriptionId, decimal before, decimal after, RevenueEventType type, string source, DateTime occurredAt)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        Subscription subscription = await db.Subscriptions.SingleAsync(s => s.Id == subscriptionId);
        RevenueEventRecorder.Record(db, subscription, MrrAmount.Eur(before), MrrAmount.Eur(after), type, source, stripeEventId: null, occurredAt);
        await db.SaveChangesAsync();
    }

    private async Task<List<SubscriptionRevenueEvent>> RowsAsync(Guid subscriptionId)
    {
        await using AppDbContext db = fixture.CreateDbContext(Guid.Empty);
        return await db.SubscriptionRevenueEvents.AsNoTracking()
            .Where(e => e.SubscriptionId == subscriptionId)
            .OrderBy(e => e.OccurredAt).ThenBy(e => e.CreatedAt)
            .ToListAsync();
    }

    private async Task<List<SubscriptionRevenueEvent>> ChurnsAsync(Guid subscriptionId) =>
        (await RowsAsync(subscriptionId)).Where(e => e.Type == RevenueEventType.Churn).ToList();
}
