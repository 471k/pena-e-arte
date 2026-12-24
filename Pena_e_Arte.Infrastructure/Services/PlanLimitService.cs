using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// Resolves the current tenant's active Plan and compares live usage against its
/// Max* fields. Usage counts are cached briefly (mirrors SubscriptionAccessService's
/// pattern) since this runs on every quota-checked command, not just reads. Depends on
/// IAppDbContext (not the concrete AppDbContext) so it can be unit tested with
/// FakeDbContext rather than requiring an integration test.
/// </summary>
public class PlanLimitService(
    IAppDbContext db,
    ICurrentTenant tenant,
    IDistributedCache cache,
    ISmsAllowance smsAllowance,
    ILogger<PlanLimitService> logger) : IPlanLimitService
{
    private const string CacheKeyPrefix = "plan:usage:";

    private static readonly DistributedCacheEntryOptions CacheOptions = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30)
    };

    public Task EnsureWithinLimitAsync(QuotaType quotaType, CancellationToken ct = default) =>
        EnsureWithinLimitAsync(tenant.StudioId, quotaType, ct);

    public async Task EnsureWithinLimitAsync(Guid studioId, QuotaType quotaType, CancellationToken ct = default)
    {
        Plan? plan = await ResolveCurrentPlanAsync(studioId, ct);

        // No resolvable plan (e.g. mid-trial before a plan is chosen) — nothing to enforce.
        if (plan is null) return;

        int? max = quotaType switch
        {
            QuotaType.Artists => plan.MaxArtists,
            QuotaType.AppointmentsPerMonth => plan.MaxAppointmentsPerMonth,
            QuotaType.StorageBytes => plan.MaxStorageGb,
            QuotaType.Locations => plan.MaxLocations,
            _ => null
        };

        if (max is null) return; // unlimited on this plan

        long current = await GetCurrentUsageAsync(studioId, quotaType, ct);
        long limit = quotaType == QuotaType.StorageBytes
            ? StorageLimitBytes(max.Value)
            : max.Value;

        if (current >= limit)
            throw new PlanLimitExceededException(
                $"This studio's plan allows up to {max.Value} {Describe(quotaType)}. Upgrade the plan to continue.");
    }

    /// <summary>PlanName of the trial snapshot (FU10). The card's heading comes from IsTrial, not this text.</summary>
    public const string TrialPlanName = "Trial";

    public Task<PlanUsageSnapshot?> GetUsageSnapshotAsync(CancellationToken ct = default) =>
        GetStudioUsageSnapshotAsync(tenant.StudioId, ct);

    public async Task<PlanUsageSnapshot?> GetStudioUsageSnapshotAsync(Guid studioId, CancellationToken ct = default)
    {
        Subscription? subscription = await db.Subscriptions
            .AsNoTracking()
            .Include(s => s.Plan)
            .FirstOrDefaultAsync(s => s.StudioId == studioId, ct);
        if (subscription is null) return null;

        // FU10: no plan yet (a trial). SMS uses the trial allowance, the same one ISmsAllowance applies; nothing else
        // is capped without a plan (EnsureWithinLimitAsync returns early), so those maxes are null (unlimited).
        Plan? plan = subscription.Plan;

        double artists = await GetCurrentUsageAsync(studioId, QuotaType.Artists, ct);
        double appointments = await GetCurrentUsageAsync(studioId, QuotaType.AppointmentsPerMonth, ct);
        // W3: the same count ISmsAllowance decides on (successful SMS since the UTC month start; during a trial, since
        // the trial started: RUN8 Phase 9).
        double sms = await smsAllowance.CountSentInPeriodAsync(studioId, ct);
        long storageBytes = await GetCurrentUsageAsync(studioId, QuotaType.StorageBytes, ct);
        double locations = await GetCurrentUsageAsync(studioId, QuotaType.Locations, ct);

        // PB7: a display figure. Nothing compares it with the plan's limit: EnsureWithinLimitAsync above checks
        // whole bytes against whole bytes. So a figure rounded up to the cap ("2.0 / 2 GB") never blocks an
        // upload; the upload is blocked only when the bytes reach the limit.
        double storageGb = (double)DisplayNumbers.StorageGb(storageBytes);

        if (plan is null)
            return new PlanUsageSnapshot(
                TrialPlanName,
                new PlanUsageDimension(artists, null),
                new PlanUsageDimension(appointments, null),
                new PlanUsageDimension(sms, TrialPolicy.SmsDuringTrial),
                new PlanUsageDimension(storageGb, null),
                new PlanUsageDimension(locations, null),
                IsTrial: true);

        return new PlanUsageSnapshot(
            plan.Name,
            new PlanUsageDimension(artists, plan.MaxArtists),
            new PlanUsageDimension(appointments, plan.MaxAppointmentsPerMonth),
            new PlanUsageDimension(sms, plan.MaxSmsPerMonth),
            new PlanUsageDimension(storageGb, plan.MaxStorageGb),
            new PlanUsageDimension(locations, plan.MaxLocations),
            // E9 gap 1: the same whole-byte comparison as EnsureWithinLimitAsync, so the owner's banner shows exactly
            // when staff uploads are refused.
            StorageOverCap: plan.MaxStorageGb is int maxGb && storageBytes >= StorageLimitBytes(maxGb));
    }

    // Write-through invalidation: called by quota-checked command handlers immediately after
    // their write succeeds, so the very next EnsureWithinLimitAsync call for this dimension
    // reflects reality instead of waiting up to the 30s cache TTL. This narrows the staleness
    // window from "up to 30s" to "the time between two back-to-back sequential requests," but
    // does NOT eliminate the race for two truly concurrent requests that both read the cache
    // before either write completes — that needs a DB-level atomic counter or advisory lock,
    // which is out of scope here (see docs/claude/architecture.md Decisions Log).
    public Task InvalidateUsageCacheAsync(QuotaType quotaType, CancellationToken ct = default) =>
        InvalidateUsageCacheAsync(tenant.StudioId, quotaType, ct);

    public async Task InvalidateUsageCacheAsync(Guid studioId, QuotaType quotaType, CancellationToken ct = default)
    {
        string key = CacheKey(studioId, quotaType);

        try
        {
            await cache.RemoveAsync(key, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Redis unavailable — plan usage cache invalidation skipped for studio {StudioId}", studioId);
        }
    }

    private async Task<Plan?> ResolveCurrentPlanAsync(Guid studioId, CancellationToken ct)
    {
        Subscription? subscription = await db.Subscriptions
            .AsNoTracking()
            .Include(s => s.Plan)
            .FirstOrDefaultAsync(s => s.StudioId == studioId, ct);

        return subscription?.Plan;
    }

    private static long StorageLimitBytes(int maxGb) => (long)maxGb * 1024L * 1024L * 1024L;

    private static string CacheKey(Guid studioId, QuotaType quotaType) => $"{CacheKeyPrefix}{studioId}:{quotaType}";

    // Explicitly scoped to studioId (IgnoreQueryFilters + explicit StudioId comparisons) rather
    // than relying on the ambient ICurrentTenant-driven global query filter — this method is also
    // called with a studio that may differ from the current tenant (see the explicit-studioId
    // overload of EnsureWithinLimitAsync above); using the global filter here would silently
    // count the wrong studio's usage in that case.
    private async Task<long> GetCurrentUsageAsync(Guid studioId, QuotaType quotaType, CancellationToken ct)
    {
        string key = CacheKey(studioId, quotaType);

        try
        {
            byte[]? cached = await cache.GetAsync(key, ct);
            if (cached is not null && cached.Length == 8) return BitConverter.ToInt64(cached);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Redis unavailable — plan usage cache read skipped for studio {StudioId}", studioId);
        }

        DateTime monthStart = new(DateTime.UtcNow.Year, DateTime.UtcNow.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        long usage = quotaType switch
        {
            QuotaType.Artists => await db.Artists.IgnoreQueryFilters()
                .Where(a => a.StudioId == studioId && a.DeletedAt == null)
                .CountAsync(ct),

            QuotaType.AppointmentsPerMonth => await db.Appointments.IgnoreQueryFilters()
                .Where(a => a.StudioId == studioId && a.DeletedAt == null && a.CreatedAt >= monthStart)
                .CountAsync(ct),

            QuotaType.StorageBytes => await db.Studios
                .Where(s => s.Id == studioId)
                .Select(s => s.StorageUsageBytes)
                .FirstOrDefaultAsync(ct),

            // Multi-location isn't modeled yet (Studio is still a single-location entity)
            // — always report 1 so this dimension never blocks until that feature ships.
            QuotaType.Locations => 1,

            _ => 0
        };

        try
        {
            await cache.SetAsync(key, BitConverter.GetBytes(usage), CacheOptions, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex,
                "Redis unavailable — plan usage cache write skipped for studio {StudioId}", studioId);
        }

        return usage;
    }

    private static string Describe(QuotaType quotaType) => quotaType switch
    {
        QuotaType.Artists => "artists",
        QuotaType.AppointmentsPerMonth => "appointments per month",
        QuotaType.StorageBytes => "GB of storage",
        QuotaType.Locations => "locations",
        _ => "items"
    };
}
