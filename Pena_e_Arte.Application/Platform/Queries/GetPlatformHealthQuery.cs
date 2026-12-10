using System.Text.Json;
using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Health;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Platform.Queries;

/// <summary>
/// PB5 (10 Dec 2026): the admin Health page, <c>GET /api/v1/platform/health</c> (AdminOnly). Six sections, each a state,
/// a one-line reason and counts (<see cref="PlatformHealthRules"/>); the latest job failures (type, time, exception
/// type) and every recurring job. Counts only: no name, email, studio name, job argument or exception message is read
/// into the result. The whole result is cached 30 s in Redis, so a page polling every 60 s (or several admins) costs
/// one read of each source per 30 s.
/// </summary>
public record GetPlatformHealthQuery : IRequest<PlatformHealthResponse>
{
    public const string CacheKey = "platform:health:v1";
    public static readonly TimeSpan CacheFor = TimeSpan.FromSeconds(30);
    public static readonly TimeSpan Window = TimeSpan.FromHours(24);
    public const int RecentFailures = 10;
    public const string ReconciliationJobId = "pok-subscription-reconciliation";
}

public class GetPlatformHealthValidator : AbstractValidator<GetPlatformHealthQuery>
{
    // No input: everything comes from the server's own state and clock.
}

public class GetPlatformHealthHandler(
    IAppDbContext db,
    ICoreHealthChecks coreChecks,
    IBackgroundJobMonitor jobMonitor,
    IDistributedCache cache,
    TimeProvider clock,
    ILogger<GetPlatformHealthHandler> logger) : IRequestHandler<GetPlatformHealthQuery, PlatformHealthResponse>
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public async Task<PlatformHealthResponse> Handle(GetPlatformHealthQuery query, CancellationToken ct)
    {
        PlatformHealthResponse? cached = await ReadCacheAsync(ct);
        if (cached is not null) return cached;

        PlatformHealthResponse result = await BuildAsync(ct);
        await WriteCacheAsync(result, ct);
        return result;
    }

    private async Task<PlatformHealthResponse> BuildAsync(CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime since = now - GetPlatformHealthQuery.Window;

        // Each section is read on its own: one source that fails shows as one failed tile, not a failed page.
        HealthSectionResponse core = await SectionAsync("core", "Core", "the core health checks",
            async () => PlatformHealthRules.Core(await coreChecks.RunAsync(ct)), ct);

        BackgroundJobSnapshot? jobs = null;
        HealthSectionResponse jobsSection;
        List<HealthRecurringJobResponse> recurring = [];
        try
        {
            jobs = jobMonitor.GetSnapshot(since, GetPlatformHealthQuery.RecentFailures);
            recurring = jobs.RecurringJobs.Select(j => PlatformHealthRules.RecurringJob(j, now)).ToList();
            jobsSection = PlatformHealthRules.Jobs(jobs, recurring);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("Platform health: the job storage couldn't be read ({ExceptionType})", ex.GetType().Name);
            jobsSection = PlatformHealthRules.Unavailable("jobs", "Background jobs", "the job storage");
        }

        RecurringJobInfo? reconciliation = jobs?.RecurringJobs.FirstOrDefault(j => j.Id == GetPlatformHealthQuery.ReconciliationJobId);
        HealthSectionResponse subscriptions = await SectionAsync("subscriptions", "Studio subscriptions", "the subscription records",
            async () => PlatformHealthRules.Subscriptions(await ReadSubscriptionsAsync(since, reconciliation, ct), now), ct);
        HealthSectionResponse deposits = await SectionAsync("deposits", "Client deposits", "the payment records",
            async () => PlatformHealthRules.Deposits(await ReadDepositsAsync(since, ct)), ct);
        HealthSectionResponse webhooks = await SectionAsync("webhooks", "Studio webhooks", "the webhook deliveries",
            async () => PlatformHealthRules.Webhooks(await ReadWebhooksAsync(since, ct)), ct);
        HealthSectionResponse messages = await SectionAsync("messages", "Email and SMS", "the notification log",
            async () => PlatformHealthRules.Messages(await ReadMessagesAsync(since, ct)), ct);

        List<HealthJobFailureResponse> failures = jobs?.RecentFailures
            .Select(f => new HealthJobFailureResponse(f.JobType, f.FailedAtUtc, f.ExceptionType))
            .ToList() ?? [];

        return new PlatformHealthResponse(now, [core, jobsSection, subscriptions, deposits, webhooks, messages], failures, recurring);
    }

    private async Task<HealthSectionResponse> SectionAsync(
        string key, string title, string what, Func<Task<HealthSectionResponse>> build, CancellationToken ct)
    {
        try
        {
            return await build();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("Platform health: {Section} couldn't be read ({ExceptionType})", key, ex.GetType().Name);
            return PlatformHealthRules.Unavailable(key, title, what);
        }
    }

    // PokSubscriptionEvent, PokPeriodEndCharge, SubscriptionRefund and Studio carry no tenant query filter.
    private async Task<SubscriptionHealthInput> ReadSubscriptionsAsync(DateTime since, RecurringJobInfo? reconciliation, CancellationToken ct)
    {
        int received = await db.PokSubscriptionEvents.CountAsync(e => e.ReceivedAt >= since, ct);
        // Stored, tried, not applied: ProcessPokSubscriptionEventCommand records LastError and leaves ProcessedAt empty.
        int failed = await db.PokSubscriptionEvents.CountAsync(e => e.ReceivedAt >= since && e.ProcessedAt == null && e.LastError != null, ct);

        Dictionary<string, int> charges = (await db.PokPeriodEndCharges
                .GroupBy(c => c.Status)
                .Select(g => new { Status = g.Key, Count = g.Count() })
                .ToListAsync(ct))
            .ToDictionary(g => g.Status.ToString(), g => g.Count);

        // The admin Refunds list's "To pay" (GetSubscriptionRefundsQuery): owed by bank transfer, pending, above zero.
        IQueryable<SubscriptionRefund> toPay = db.SubscriptionRefunds
            .Where(r => r.Method == RefundMethod.BankTransfer && r.Status == RefundStatus.Pending && r.Amount > 0m);
        int refunds = await toPay.CountAsync(ct);
        DateTime? oldestCreated = refunds == 0 ? null : await toPay.MinAsync(r => (DateTime?)r.CreatedAt, ct);
        DateTime? oldestDue = oldestCreated?.AddDays(GetSubscriptionRefundsQuery.DueWithinDays);

        return new SubscriptionHealthInput(received, failed, charges, refunds,
            oldestDue is null ? null : DateTime.SpecifyKind(oldestDue.Value, DateTimeKind.Utc), reconciliation);
    }

    private async Task<DepositHealthInput> ReadDepositsAsync(DateTime since, CancellationToken ct)
    {
        int connected = await db.Studios.CountAsync(s => s.PokMerchantId != null, ct);
        // IgnoreQueryFilters approved: usage #61, platform health counts (AdminOnly). Soft-deleted rows stay out.
        IQueryable<Payment> card = db.Payments.IgnoreQueryFilters()
            .Where(p => p.DeletedAt == null && p.Method == ClientPaymentMethod.Card);
        int taken = await card.CountAsync(p => p.PaidAt != null && p.PaidAt >= since, ct);
        int refunded = await card.CountAsync(p => p.Status == PaymentStatus.Refunded && p.UpdatedAt >= since, ct);
        int failed = await card.CountAsync(p => p.Status == PaymentStatus.Failed && p.UpdatedAt >= since, ct);
        return new DepositHealthInput(connected, taken, refunded, failed);
    }

    private async Task<WebhookHealthInput> ReadWebhooksAsync(DateTime since, CancellationToken ct)
    {
        // IgnoreQueryFilters approved: usage #61, platform health counts (AdminOnly). Soft-deleted rows stay out.
        IQueryable<WebhookDelivery> recent = db.WebhookDeliveries.IgnoreQueryFilters()
            .Where(d => d.DeletedAt == null && d.AttemptedAt >= since);
        int attempts = await recent.CountAsync(ct);
        int failed = await recent.CountAsync(d => !d.Succeeded, ct);
        return new WebhookHealthInput(attempts, failed);
    }

    private async Task<MessageHealthInput> ReadMessagesAsync(DateTime since, CancellationToken ct)
    {
        // IgnoreQueryFilters approved: usage #61, platform health counts (AdminOnly). Soft-deleted rows stay out.
        List<ChannelCount> rows = await db.NotificationLogs.IgnoreQueryFilters()
            .Where(n => n.DeletedAt == null && n.CreatedAt >= since
                        && (n.Channel == NotificationChannel.Email || n.Channel == NotificationChannel.Sms))
            .GroupBy(n => new { n.Channel, n.IsSuccess })
            .Select(g => new ChannelCount(g.Key.Channel, g.Key.IsSuccess, g.Count()))
            .ToListAsync(ct);
        int Count(NotificationChannel channel, bool success) =>
            rows.Where(r => r.Channel == channel && r.IsSuccess == success).Sum(r => r.Count);
        return new MessageHealthInput(
            Count(NotificationChannel.Email, true), Count(NotificationChannel.Email, false),
            Count(NotificationChannel.Sms, true), Count(NotificationChannel.Sms, false));
    }

    private sealed record ChannelCount(NotificationChannel Channel, bool IsSuccess, int Count);

    private async Task<PlatformHealthResponse?> ReadCacheAsync(CancellationToken ct)
    {
        try
        {
            string? json = await cache.GetStringAsync(GetPlatformHealthQuery.CacheKey, ct);
            return json is null ? null : JsonSerializer.Deserialize<PlatformHealthResponse>(json, Json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("Platform health: cache read skipped ({ExceptionType})", ex.GetType().Name);
            return null;
        }
    }

    private async Task WriteCacheAsync(PlatformHealthResponse result, CancellationToken ct)
    {
        try
        {
            await cache.SetStringAsync(
                GetPlatformHealthQuery.CacheKey,
                JsonSerializer.Serialize(result, Json),
                new DistributedCacheEntryOptions { AbsoluteExpirationRelativeToNow = GetPlatformHealthQuery.CacheFor },
                ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("Platform health: cache write skipped ({ExceptionType})", ex.GetType().Name);
        }
    }
}
