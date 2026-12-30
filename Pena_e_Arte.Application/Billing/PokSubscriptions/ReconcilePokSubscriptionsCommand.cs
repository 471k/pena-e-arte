using System.Text.Json;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>What one reconciliation run did (the summary log line, and the tests). <c>EventsUnowned</c>: listed events of
/// plans that aren't ours (another product on the same POK merchant), skipped and never stored.</summary>
public sealed record PokReconciliationSummary(
    int Merchants, int EventsFetched, int EventsUnowned, int EventsNew, int EventsEnqueued, int PageCapsHit,
    int StaleChecked, int StaleChanged, int StaleUnknownToPok, int StaleFailed)
{
    public static readonly PokReconciliationSummary NothingToDo = new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0);
}

/// <summary>
/// The hourly POK reconciliation (W1 S3 Phase 5), from <c>PokSubscriptionReconciliationJob</c>. Two nets behind the
/// webhook, which POK retries only twice within minutes:
/// <list type="number">
/// <item><b>Catch-up:</b> for every merchant that still has a subscription row, plus the active one (R16), reads POK's
/// event list for the last 72 hours (at most <see cref="MaxPages"/> pages of <see cref="PageSize"/>), stores each event
/// for a plan owned by TattooOS under that merchant (including inactive plans) not yet stored and enqueues it. The unique EventId index makes the overlap with webhooks harmless. Listed events
/// come from POK's API with our key (no signature applies); they are stored in the webhook's envelope shape, marked
/// <c>"source":"event-list"</c>. Stored events still unprocessed after 10 minutes are enqueued again (fewer than
/// <see cref="MaxReenqueueAttempts"/> attempts, so a broken event doesn't loop forever).</item>
/// <item><b>Stale check:</b> rows paying through POK (Active or PastDue) whose period ended more than
/// <see cref="StaleAfterHours"/> hours ago (POK's billing run can be hours late) are read from POK and applied
/// (<see cref="PokSubscriptionSync"/>). POK not knowing one is logged as an error for the admin; nothing changes.</item>
/// </list>
/// Runs whenever any merchant is known. W9: the job that sends this skips it when <c>Billing:Provider</c> is None.
/// Platform scope: <see cref="Subscription"/> and <see cref="PokSubscriptionEvent"/> carry no tenant query filter.
/// </summary>
public record ReconcilePokSubscriptionsCommand : IRequest<PokReconciliationSummary>;

public class ReconcilePokSubscriptionsValidator : AbstractValidator<ReconcilePokSubscriptionsCommand>
{
    // No input.
}

public class ReconcilePokSubscriptionsHandler(
    IAppDbContext db,
    IPokSubscriptionClient pok,
    IBillingProviderSettings settings,
    IJobScheduler jobs,
    PokSubscriptionSync sync,
    TimeProvider clock,
    ILogger<ReconcilePokSubscriptionsHandler> logger)
    : IRequestHandler<ReconcilePokSubscriptionsCommand, PokReconciliationSummary>
{
    public const int LookbackHours = 72;
    public const int PageSize = 100;
    public const int MaxPages = 20;
    public const int StaleAfterHours = 36;
    public const int UnprocessedAfterMinutes = 10;
    public const int MaxReenqueueAttempts = 20;
    public const string Source = "PokSubscriptionReconciliation";

    public async Task<PokReconciliationSummary> Handle(ReconcilePokSubscriptionsCommand command, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;

        List<string> merchants = await db.Subscriptions.AsNoTracking()
            .Where(s => s.PokMerchantId != null)
            .Select(s => s.PokMerchantId!)
            .Distinct()
            .ToListAsync(ct);
        if (!string.IsNullOrWhiteSpace(settings.ActiveMerchantId) && !merchants.Contains(settings.ActiveMerchantId))
            merchants.Add(settings.ActiveMerchantId);

        if (merchants.Count == 0)
        {
            logger.LogInformation("POK reconciliation: no POK merchant configured or used; nothing to do");
            return PokReconciliationSummary.NothingToDo;
        }

        int fetched = 0, unowned = 0, inserted = 0, capsHit = 0;
        List<Guid> toEnqueue = [];
        foreach (string merchant in merchants)
        {
            try
            {
                (int merchantFetched, int merchantUnowned, List<Guid> merchantNew, bool capped) =
                    await CatchUpAsync(merchant, now.AddHours(-LookbackHours), now, ct);
                fetched += merchantFetched;
                unowned += merchantUnowned;
                inserted += merchantNew.Count;
                toEnqueue.AddRange(merchantNew);
                if (capped) capsHit++;
            }
            catch (ServiceUnavailableException ex)
            {
                // One merchant's key or POK itself unavailable: the others still run; the next hour tries again.
                logger.LogWarning("POK reconciliation: event list of merchant {MerchantPrefix} unavailable ({Error})",
                    PokIds.Prefix(merchant), ex.GetType().Name);
            }
        }

        DateTime unprocessedBefore = now.AddMinutes(-UnprocessedAfterMinutes);
        List<Guid> stuck = await db.PokSubscriptionEvents.AsNoTracking()
            .Where(e => e.ProcessedAt == null && e.ReceivedAt <= unprocessedBefore && e.ProcessingAttempts < MaxReenqueueAttempts)
            .Select(e => e.Id)
            .ToListAsync(ct);
        toEnqueue.AddRange(stuck.Where(id => !toEnqueue.Contains(id)));

        // Past the cap an event is never enqueued again: an error, so alerting sees it (it repeats every run until
        // someone looks: ProcessingAttempts and LastError say why).
        int givenUp = await db.PokSubscriptionEvents.AsNoTracking()
            .CountAsync(e => e.ProcessedAt == null && e.ProcessingAttempts >= MaxReenqueueAttempts, ct);
        if (givenUp > 0)
            logger.LogError("POK reconciliation: {Count} stored event(s) failed {MaxAttempts} times and are no longer retried; check LastError on pok_subscription_events",
                givenUp, MaxReenqueueAttempts);
        foreach (Guid id in toEnqueue)
            jobs.EnqueuePokSubscriptionEvent(id);

        (int checkedCount, int changed, int unknown, int failed) = await StaleCheckAsync(now, ct);

        PokReconciliationSummary summary = new(merchants.Count, fetched, unowned, inserted, toEnqueue.Count, capsHit,
            checkedCount, changed, unknown, failed);
        logger.LogInformation(
            "POK reconciliation: {Merchants} merchant(s); events fetched {Fetched}, of plans that aren't ours {Unowned}, new {New}, enqueued {Enqueued}; " +
            "stale rows checked {StaleChecked}, changed {StaleChanged}, unknown to POK {StaleUnknown}, failed {StaleFailed}",
            summary.Merchants, summary.EventsFetched, summary.EventsUnowned, summary.EventsNew, summary.EventsEnqueued,
            summary.StaleChecked, summary.StaleChanged, summary.StaleUnknownToPok, summary.StaleFailed);
        return summary;
    }

    private async Task<(int Fetched, int Unowned, List<Guid> New, bool Capped)> CatchUpAsync(
        string merchant, DateTime since, DateTime now, CancellationToken ct)
    {
        int fetched = 0, unowned = 0;
        List<Guid> stored = [];
        int pageCount = 1;
        int page = 1;
        for (; page <= Math.Min(pageCount, MaxPages); page++)
        {
            PokSubscriptionEventPage result = await pok.ListEventsAsync(merchant, since, page, PageSize, ct);
            pageCount = Math.Max(result.PageCount, 1);
            fetched += result.Events.Count;
            (List<Guid> pageStored, int pageUnowned) = await StoreNewAsync(merchant, result.Events, now, ct);
            stored.AddRange(pageStored);
            unowned += pageUnowned;
        }

        bool capped = pageCount > MaxPages;
        if (capped)
            logger.LogWarning("POK reconciliation: merchant {MerchantPrefix} has {PageCount} pages of events in {Hours} h; read only the first {MaxPages}",
                PokIds.Prefix(merchant), pageCount, LookbackHours, MaxPages);
        return (fetched, unowned, stored, capped);
    }

    private async Task<(List<Guid> Stored, int Unowned)> StoreNewAsync(
        string merchant, IReadOnlyList<PokSubscriptionEventRecord> events, DateTime now, CancellationToken ct)
    {
        List<PokSubscriptionEventRecord> usable = events.Where(IsStorable).ToList();
        if (usable.Count == 0)
            return ([], 0);

        // A merchant-wide feed can also contain another product's events. Use the local plan catalogue,
        // including archived rows: existing subscriptions on archived plans still renew.
        List<PokSubscriptionPlan> candidates = await db.PokSubscriptionPlans.AsNoTracking()
            .Where(p => p.PokMerchantId == merchant).ToListAsync(ct);
        HashSet<string> ownedPlanIds = candidates
            .Where(p => string.Equals(p.PokMerchantId, merchant, StringComparison.Ordinal))
            .Select(p => p.PokPlanId).ToHashSet(StringComparer.Ordinal);
        // Counted, and named once per run in the summary line (a line per page or event would drown the real warnings).
        int unowned = usable.RemoveAll(e => string.IsNullOrEmpty(e.PokPlanId) || !ownedPlanIds.Contains(e.PokPlanId));
        if (usable.Count == 0)
            return ([], unowned);

        List<string> ids = usable.Select(e => e.EventId).ToList();
        HashSet<string> known = (await db.PokSubscriptionEvents.AsNoTracking()
            .Where(e => ids.Contains(e.EventId)).Select(e => e.EventId).ToListAsync(ct)).ToHashSet();

        List<Guid> stored = [];
        foreach (PokSubscriptionEventRecord record in usable.Where(e => !known.Contains(e.EventId)).DistinctBy(e => e.EventId))
        {
            PokSubscriptionEvent row = new()
            {
                EventId = record.EventId,
                EventType = record.EventType,
                PokSubscriptionId = record.PokSubscriptionId,
                PokPlanId = record.PokPlanId ?? string.Empty,
                SubscriptionStatus = record.SubscriptionStatus,
                EventCreatedAt = record.CreatedAt,
                ReceivedAt = now,
                RawBody = Envelope(record),
            };
            db.PokSubscriptionEvents.Add(row);
            try
            {
                await db.SaveChangesAsync(ct);
                stored.Add(row.Id);
                logger.LogInformation("POK event {EventType} {PokEventPrefix} for {PokSubscriptionPrefix} stored from the event list (missed webhook)",
                    record.EventType, PokIds.Prefix(record.EventId), PokIds.Prefix(record.PokSubscriptionId));
            }
            catch (DbUpdateException)
            {
                // The webhook stored it in the meantime (unique EventId): nothing to do.
                db.PokSubscriptionEvents.Remove(row);
            }
        }

        return (stored, unowned);
    }

    /// <summary>The webhook receiver's own limits (column sizes): anything else is not a usable event.</summary>
    private static bool IsStorable(PokSubscriptionEventRecord e) =>
        e.EventId.Length is > 0 and <= 64
        && e.EventType.Length is > 0 and <= 64 && e.EventType.StartsWith("subscription.", StringComparison.Ordinal)
        && e.PokSubscriptionId.Length is > 0 and <= 64
        && (e.PokPlanId?.Length ?? 0) <= 64
        && (e.SubscriptionStatus?.Length ?? 0) <= 32;

    /// <summary>The webhook body's shape around the listed payload, so one reader (<see cref="PokEventBody"/>) serves both.</summary>
    internal static string Envelope(PokSubscriptionEventRecord record)
    {
        using MemoryStream stream = new();
        using (Utf8JsonWriter writer = new(stream))
        {
            writer.WriteStartObject();
            writer.WriteString("id", record.EventId);
            writer.WriteString("type", record.EventType);
            writer.WriteString("createdAt", DateTime.SpecifyKind(record.CreatedAt, DateTimeKind.Utc));
            writer.WriteString("source", "event-list");
            writer.WritePropertyName("data");
            try
            {
                using JsonDocument payload = JsonDocument.Parse(string.IsNullOrWhiteSpace(record.PayloadJson) ? "{}" : record.PayloadJson);
                payload.RootElement.WriteTo(writer);
            }
            catch (JsonException)
            {
                writer.WriteStartObject();
                writer.WriteEndObject();
            }

            writer.WriteEndObject();
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray());
    }

    private async Task<(int Checked, int Changed, int Unknown, int Failed)> StaleCheckAsync(DateTime now, CancellationToken ct)
    {
        DateTime staleBefore = now.AddHours(-StaleAfterHours);
        var stale = await db.Subscriptions.AsNoTracking()
            .Where(s => s.PokSubscriptionId != null && s.PokMerchantId != null
                && (s.Status == SubscriptionStatus.Active || s.Status == SubscriptionStatus.PastDue)
                && s.CurrentPeriodEnd < staleBefore)
            .Select(s => new { s.StudioId, PokSubscriptionId = s.PokSubscriptionId!, PokMerchantId = s.PokMerchantId! })
            .ToListAsync(ct);

        int changed = 0, unknown = 0, failed = 0;
        foreach (var row in stale)
        {
            try
            {
                PokSubscriptionInfo? info = await pok.GetSubscriptionAsync(row.PokMerchantId, row.PokSubscriptionId, ct);
                if (info is null)
                {
                    unknown++;
                    logger.LogError("POK reconciliation: POK doesn't know subscription {PokSubscriptionPrefix} of studio {StudioId}, whose paid period ended over {Hours} h ago; nothing changed, check it in the admin panel",
                        PokIds.Prefix(row.PokSubscriptionId), row.StudioId, StaleAfterHours);
                    continue;
                }

                PokSyncResult result = await sync.ApplyAsync(row.StudioId, info, new PokSyncSource(Source), ct);
                if (result.Outcome is not (PokSyncOutcome.NoChange or PokSyncOutcome.AlreadyActive or PokSyncOutcome.NotCurrent
                    or PokSyncOutcome.Unhandled or PokSyncOutcome.PlanRowMissing))
                    changed++;
            }
            catch (ServiceUnavailableException ex)
            {
                // POK or the secrets store is down (or POK refused): the next hourly run tries again.
                failed++;
                logger.LogWarning("POK reconciliation: stale check of studio {StudioId} failed ({Error})", row.StudioId, ex.GetType().Name);
            }
        }

        return (stale.Count, changed, unknown, failed);
    }
}
