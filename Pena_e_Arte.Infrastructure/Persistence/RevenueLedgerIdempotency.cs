using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Logging;
using MySqlConnector;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Infrastructure.Persistence;

/// <summary>
/// PB8 (6 Dec 2026): a revenue-ledger movement is written once, whoever writes it. Two steps, both run by
/// <see cref="AppDbContext"/> when it saves, so none of the write sites changes and none can forget:
/// <list type="number">
/// <item><b>Before the save</b>, each new ledger row is compared with the row it follows (the subscription's latest).
/// If that row is the same movement by the ledger's own rule (same type and amounts, at most 60 seconds apart:
/// <see cref="RevenueLedgerRules.IsSameMovement"/>), the new row is dropped: its writer acted on state another writer
/// had already changed. Otherwise the row gets its key (<see cref="RevenueEventRecorder.IdempotencyKeyFor"/>).</item>
/// <item><b>If the save is refused</b> by the unique index on that key, another writer saved the same movement in
/// between. The row is dropped and the rest of the unit of work is saved again.</item>
/// </list>
/// Step 1 catches a writer that comes after; step 2 catches two that overlap. Neither can drop a real movement: a real
/// second movement follows a different row (so its key differs) and is not a repeat of the row it follows.
/// A dropped row is logged as Information: it is the expected outcome of a race, not a fault.
/// </summary>
internal static partial class RevenueLedgerIdempotency
{
    public const string IndexName = "ix_subscription_revenue_events_idempotency_key";

    private const int DuplicateKeyError = 1062;

    private sealed record Latest(Guid Id, RevenueEventType Type, decimal MrrBefore, decimal MrrAfter, DateTime OccurredAt);

    public static async Task PrepareAsync(AppDbContext db, CancellationToken ct)
    {
        List<EntityEntry<SubscriptionRevenueEvent>> rows = NewRowsWithoutKey(db);
        if (rows.Count == 0) return;

        Dictionary<Guid, Latest?> latest = [];
        foreach (Guid subscriptionId in rows.Select(r => r.Entity.SubscriptionId).Distinct())
            latest[subscriptionId] = await LatestQuery(db, subscriptionId).FirstOrDefaultAsync(ct);

        Apply(db, rows, latest);
    }

    public static void Prepare(AppDbContext db)
    {
        List<EntityEntry<SubscriptionRevenueEvent>> rows = NewRowsWithoutKey(db);
        if (rows.Count == 0) return;

        Dictionary<Guid, Latest?> latest = [];
        foreach (Guid subscriptionId in rows.Select(r => r.Entity.SubscriptionId).Distinct())
            latest[subscriptionId] = LatestQuery(db, subscriptionId).FirstOrDefault();

        Apply(db, rows, latest);
    }

    /// <summary>True when the failed save was refused for a ledger row that is already there and that row has now
    /// been dropped from this unit of work, so the caller can save again.</summary>
    public static bool DropRefusedRow(AppDbContext db, DbUpdateException failure)
    {
        if (failure.InnerException is not MySqlException { Number: DuplicateKeyError } refused) return false;

        Match match = DuplicateEntry().Match(refused.Message);
        if (!match.Success || !match.Groups["index"].Value.EndsWith(IndexName, StringComparison.Ordinal)) return false;

        // MySQL cuts the value in this message to 64 characters, so it is the START of the refused key, not the key.
        // Exactly one new row must begin with it: with none or several, nothing is dropped and the save fails as it
        // would have, because guessing here could drop a real movement.
        string keyStart = match.Groups["value"].Value;
        List<EntityEntry<SubscriptionRevenueEvent>> rows = db.ChangeTracker.Entries<SubscriptionRevenueEvent>()
            .Where(e => e.State == EntityState.Added
                && e.Entity.IdempotencyKey is string key && key.StartsWith(keyStart, StringComparison.Ordinal))
            .ToList();
        if (rows.Count != 1) return false;

        Drop(db, rows[0], "another writer saved it first");
        return true;
    }

    private static List<EntityEntry<SubscriptionRevenueEvent>> NewRowsWithoutKey(AppDbContext db) =>
        db.ChangeTracker.Entries<SubscriptionRevenueEvent>()
            .Where(e => e.State == EntityState.Added && e.Entity.IdempotencyKey is null)
            .ToList();

    // The same "latest" as RevenueLedgerRules and RevenueEventRecorder.LatestTypeAsync: OccurredAt, then CreatedAt.
    private static IQueryable<Latest> LatestQuery(AppDbContext db, Guid subscriptionId) =>
        db.SubscriptionRevenueEvents.AsNoTracking()
            .Where(e => e.SubscriptionId == subscriptionId)
            .OrderByDescending(e => e.OccurredAt).ThenByDescending(e => e.CreatedAt)
            .Select(e => new Latest(e.Id, e.Type, e.MrrBefore, e.MrrAfter, e.OccurredAt));

    private static void Apply(
        AppDbContext db, List<EntityEntry<SubscriptionRevenueEvent>> rows, Dictionary<Guid, Latest?> latest)
    {
        // Several rows for one subscription in one save (the backfill does that) follow each other in ledger order.
        foreach (EntityEntry<SubscriptionRevenueEvent> row in rows
            .OrderBy(r => r.Entity.OccurredAt).ThenBy(r => r.Entity.CreatedAt))
        {
            SubscriptionRevenueEvent e = row.Entity;
            Latest? follows = latest[e.SubscriptionId];

            if (follows is not null
                && RevenueLedgerRules.IsSameMovement(follows.Type, follows.MrrBefore, follows.MrrAfter, follows.OccurredAt, e))
            {
                Drop(db, row, "the ledger's latest row is the same movement");
                continue;
            }

            e.IdempotencyKey = RevenueEventRecorder.IdempotencyKeyFor(e, follows?.Id);
            latest[e.SubscriptionId] = new Latest(e.Id, e.Type, e.MrrBefore, e.MrrAfter, e.OccurredAt);
        }
    }

    private static void Drop(AppDbContext db, EntityEntry<SubscriptionRevenueEvent> row, string why)
    {
        SubscriptionRevenueEvent e = row.Entity;
        row.State = EntityState.Detached;

        // Ids only: no names, no amounts.
        db.GetService<ILoggerFactory>().CreateLogger(typeof(RevenueLedgerIdempotency).FullName!).LogInformation(
            "Revenue ledger: a {Type} for subscription {SubscriptionId} (studio {StudioId}, source {Source}) was already recorded and is not written twice ({Why})",
            e.Type, e.SubscriptionId, e.StudioId, e.Source, why);
    }

    // MySQL: Duplicate entry 'VALUE' for key 'table.index_name'
    [GeneratedRegex(@"^Duplicate entry '(?<value>.*)' for key '(?<index>[^']+)'")]
    private static partial Regex DuplicateEntry();
}
