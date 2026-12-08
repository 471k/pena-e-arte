using FluentAssertions;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Infrastructure.Migrations;
using Pena_e_Arte.Infrastructure.Persistence;
using Pena_e_Arte.IntegrationTests.Infrastructure;

namespace Pena_e_Arte.IntegrationTests.Platform;

/// <summary>
/// PB8 (6 Dec 2026): the migration that adds the ledger's idempotency key also moves the rows that repeat a movement
/// into an archive table. This runs the migration's own SQL (the public constants on
/// <see cref="AddRevenueLedgerIdempotencyKey"/>) on a ledger holding such rows and proves two things: only the
/// later row of each repeat is moved, and every figure the ledger feeds reads the same before and after.
/// Its own database: the statements act on the whole table.
/// </summary>
public sealed class RevenueLedgerDuplicateMoveMigrationTests : IAsyncLifetime
{
    private readonly DatabaseFixture _database = new();

    public Task InitializeAsync() => _database.InitializeAsync();

    public Task DisposeAsync() => _database.DisposeAsync();

    private static readonly DateTime Nov1 = new(2026, 11, 1, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public async Task Up_MovesOnlyTheLaterRowOfEachRepeat_AndEveryFigureReadsTheSame()
    {
        (Guid a, Guid studioA) = await SeedSubscriptionAsync();
        (Guid b, Guid studioB) = await SeedSubscriptionAsync();

        // The known case: the grace job and the sweep end one grace period within a second.
        Guid a1 = await InsertAsync(a, studioA, "New", 0m, 29m, Nov1, "checkout");
        Guid a2 = await InsertAsync(a, studioA, "Churn", 29m, 0m, Nov1.AddDays(30).AddMilliseconds(100), "grace-period-end");
        Guid a3 = await InsertAsync(a, studioA, "Churn", 29m, 0m, Nov1.AddDays(30).AddMilliseconds(900), "lifecycle-sweep");
        Guid a4 = await InsertAsync(a, studioA, "Reactivation", 0m, 29m, Nov1.AddDays(32), "checkout");

        // Three handlers on one recovered payment; a real second recovery five minutes later.
        Guid b1 = await InsertAsync(b, studioB, "New", 0m, 59m, Nov1.AddDays(-30), "checkout");
        Guid b2 = await InsertAsync(b, studioB, "PastDue", 59m, 59m, Nov1.AddDays(4), "webhook");
        Guid b3 = await InsertAsync(b, studioB, "Recovered", 59m, 59m, Nov1.AddDays(4).AddHours(1), "invoice.paid");
        Guid b4 = await InsertAsync(b, studioB, "Recovered", 59m, 59m, Nov1.AddDays(4).AddHours(1).AddSeconds(2), "subscription.updated");
        Guid b5 = await InsertAsync(b, studioB, "Recovered", 59m, 59m, Nov1.AddDays(4).AddHours(1).AddSeconds(4), "finalize");
        Guid b6 = await InsertAsync(b, studioB, "Recovered", 59m, 59m, Nov1.AddDays(4).AddHours(1).AddMinutes(5), "invoice.paid");

        // A chain: 0 s, 50 s, 100 s. The middle one repeats the first; the last repeats only a row that is itself moved,
        // so it stays (the ledger's read-time rule keeps it too).
        Guid c1 = await InsertAsync(b, studioB, "PastDue", 59m, 59m, Nov1.AddDays(19), "webhook");
        Guid c2 = await InsertAsync(b, studioB, "PastDue", 59m, 59m, Nov1.AddDays(19).AddSeconds(50), "webhook");
        Guid c3 = await InsertAsync(b, studioB, "PastDue", 59m, 59m, Nov1.AddDays(19).AddSeconds(100), "webhook");

        // The same instant: insertion order decides which is kept.
        Guid d1 = await InsertAsync(b, studioB, "Expansion", 59m, 79m, Nov1.AddDays(24), "change-plan");
        Guid d2 = await InsertAsync(b, studioB, "Expansion", 59m, 79m, Nov1.AddDays(24), "webhook", createdAfterMs: 1);

        // Same type, amounts and moment on ANOTHER subscription: not a repeat.
        Guid e1 = await InsertAsync(a, studioA, "PastDue", 59m, 59m, Nov1.AddDays(19), "webhook");

        Figures before = await ReadFiguresAsync();

        await using (AppDbContext db = _database.CreateDbContext(Guid.Empty))
        {
            await db.Database.ExecuteSqlRawAsync(AddRevenueLedgerIdempotencyKey.CreateArchiveSql);
            await db.Database.ExecuteSqlRawAsync(AddRevenueLedgerIdempotencyKey.ExtendArchiveSql);
            await db.Database.ExecuteSqlRawAsync(AddRevenueLedgerIdempotencyKey.CopyDuplicatesSql);
            await db.Database.ExecuteSqlRawAsync(AddRevenueLedgerIdempotencyKey.DeleteCopiedSql);
        }

        Figures after = await ReadFiguresAsync();

        after.Ids.Should().BeEquivalentTo([a1, a2, a4, b1, b2, b3, b6, c1, c3, d1, e1]);
        (await ArchivedAsync()).Should().BeEquivalentTo(new Dictionary<Guid, Guid>
        {
            [a3] = a2,
            [b4] = b3,
            [b5] = b3,
            [c2] = c1,
            [d2] = d1,
        });

        after.MrrAtInstants.Should().Equal(before.MrrAtInstants);
        after.Movements.Should().Equal(before.Movements);
        after.BillingCounts.Should().Equal(before.BillingCounts);
        before.MrrAtInstants.Should().Contain(m => m > 0m, "the comparison must not be 0 = 0");
        before.Movements.Should().Contain(m => m.Net != 0m);

        // Down puts every row back.
        await using (AppDbContext db = _database.CreateDbContext(Guid.Empty))
        {
            await db.Database.ExecuteSqlRawAsync(AddRevenueLedgerIdempotencyKey.TrimArchiveSql);
            await db.Database.ExecuteSqlRawAsync(AddRevenueLedgerIdempotencyKey.RestoreSql);
            await db.Database.ExecuteSqlRawAsync(AddRevenueLedgerIdempotencyKey.DropArchiveSql);
        }

        (await ReadFiguresAsync()).Ids.Should().BeEquivalentTo(before.Ids);
    }

    private sealed record Figures(
        List<Guid> Ids, List<decimal> MrrAtInstants, List<MrrMovementTotals> Movements, List<int> BillingCounts);

    // Everything the ledger feeds: MRR at instants around each seeded row, the monthly movement totals, and the
    // billing cohort retention is measured against.
    private async Task<Figures> ReadFiguresAsync()
    {
        await using AppDbContext db = _database.CreateDbContext(Guid.Empty);
        List<SubscriptionRevenueEvent> rows = await db.SubscriptionRevenueEvents.AsNoTracking().ToListAsync();

        List<DateTime> instants = Enumerable.Range(-31, 70).Select(day => Nov1.AddDays(day).AddHours(12))
            .Concat([Nov1.AddDays(30).AddMilliseconds(500), Nov1.AddDays(4).AddHours(1).AddSeconds(3), Nov1.AddDays(19).AddSeconds(75)])
            .ToList();
        List<(DateTime From, DateTime To)> months =
        [
            (new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc)),
            (new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)),
            (new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc)),
        ];

        return new Figures(
            rows.Select(r => r.Id).ToList(),
            instants.Select(t => RevenueLedgerRules.MrrAt(rows, t)).ToList(),
            months.Select(m => RevenueLedgerRules.MovementsFor(rows.Where(r => r.OccurredAt >= m.From && r.OccurredAt < m.To))).ToList(),
            instants.Select(t => RevenueLedgerRules.BillingSubscriptionsAt(rows, t).Count).ToList());
    }

    private async Task<Dictionary<Guid, Guid>> ArchivedAsync()
    {
        await using AppDbContext db = _database.CreateDbContext(Guid.Empty);
        List<ArchivedRow> rows = await db.Database
            .SqlQueryRaw<ArchivedRow>($"SELECT `Id`, `KeptEventId` FROM `{AddRevenueLedgerIdempotencyKey.ArchiveTable}`")
            .ToListAsync();
        return rows.ToDictionary(r => r.Id, r => r.KeptEventId);
    }

    private sealed record ArchivedRow(Guid Id, Guid KeptEventId);

    /// <summary>A row as it was written before the key existed: straight into the table, no key.</summary>
    private async Task<Guid> InsertAsync(
        Guid subscriptionId, Guid studioId, string type, decimal before, decimal after, DateTime occurredAt, string source,
        int createdAfterMs = 0)
    {
        Guid id = Guid.NewGuid();
        DateTime createdAt = occurredAt.AddMilliseconds(createdAfterMs);
        await using AppDbContext db = _database.CreateDbContext(Guid.Empty);
        await db.Database.ExecuteSqlInterpolatedAsync($@"
            INSERT INTO subscription_revenue_events
                (Id, SubscriptionId, StudioId, OccurredAt, Type, MrrBefore, MrrAfter, Source, StripeEventId, CreatedAt, IdempotencyKey)
            VALUES ({id}, {subscriptionId}, {studioId}, {occurredAt}, {type}, {before}, {after}, {source}, {id.ToString()}, {createdAt}, NULL)");
        return id;
    }

    private async Task<(Guid SubscriptionId, Guid StudioId)> SeedSubscriptionAsync()
    {
        await using AppDbContext db = _database.CreateDbContext(Guid.Empty);
        Studio studio = new()
        {
            Name = $"Ledger Studio {Guid.NewGuid():N}"[..30],
            Slug = Guid.NewGuid().ToString("N")[..20],
            City = "Tirana",
            OwnerEmail = $"{Guid.NewGuid():N}@test.com",
            IsActive = true,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-60),
        };
        db.Studios.Add(studio);
        await db.SaveChangesAsync();

        Subscription subscription = new()
        {
            StudioId = studio.Id,
            Status = SubscriptionStatus.Active,
            TrialExpiresAt = DateTime.UtcNow.AddDays(-60),
            CurrentPeriodEnd = DateTime.UtcNow.AddDays(10),
        };
        db.Subscriptions.Add(subscription);
        await db.SaveChangesAsync();
        return (subscription.Id, studio.Id);
    }
}
