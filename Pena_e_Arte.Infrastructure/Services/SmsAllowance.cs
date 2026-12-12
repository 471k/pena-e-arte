using Pena_e_Arte.Domain.Constants;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Billing;
using Pena_e_Arte.Application.Notifications;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// <see cref="ISmsAllowance"/> (W3). Plan resolution is PlanLimitService's (the studio's Subscription and its Plan); the
/// count is cached for 30 s with write-through invalidation, as PlanLimitService's usage counts are.
/// <para>Reads by explicit studioId: NotificationLogs with IgnoreQueryFilters() + a StudioId comparison, because the
/// reminder jobs call it with no tenant context (architecture.md, IgnoreQueryFilters table, "SmsAllowance").
/// Subscriptions carry no tenant filter. Logs ids only, never a phone number, an email or a name.</para>
/// </summary>
public class SmsAllowance(
    IAppDbContext db,
    INotificationService notifications,
    IDistributedCache cache,
    TimeProvider clock,
    ILogger<SmsAllowance> logger) : ISmsAllowance
{
    private const string CacheKeyPrefix = "sms:usage:";

    private static readonly DistributedCacheEntryOptions CacheOptions = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30)
    };

    public async Task<bool> CanSendAsync(Guid studioId, CancellationToken ct = default)
    {
        try
        {
            return await CheckAsync(studioId, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // R3: never fail the caller. Fail open: the SMS goes, as before W3; one SMS over is cheaper than none.
            logger.LogError(ex, "SMS allowance check failed for studio {StudioId}; sending as before", studioId);
            return true;
        }
    }

    private async Task<bool> CheckAsync(Guid studioId, CancellationToken ct)
    {
        PlanAllowance? allowance = await LoadAllowanceAsync(studioId, ct);

        // No subscription at all (never created at registration): no allowance to apply, as PlanLimitService.
        if (allowance is null) return true;

        // No plan yet (a trial): Studio's allowance (F5, TrialPolicy.SmsDuringTrial), for the whole trial (RUN8 Phase 9).
        int? limit = allowance.HasPlan ? allowance.Max : TrialPolicy.SmsDuringTrial;
        if (limit is not int max) return true;          // unlimited on this plan
        if (max <= 0) return false;                    // Free: no SMS, no need to count

        return await CountSentAsync(studioId, allowance, ct) < max;
    }

    public async Task<int> CountSentInPeriodAsync(Guid studioId, CancellationToken ct = default) =>
        await CountSentAsync(studioId, await LoadAllowanceAsync(studioId, ct), ct);

    private Task<PlanAllowance?> LoadAllowanceAsync(Guid studioId, CancellationToken ct) =>
        db.Subscriptions
            .AsNoTracking()
            .Where(s => s.StudioId == studioId)
            .Select(s => new PlanAllowance(s.Plan != null, s.Plan != null ? s.Plan.MaxSmsPerMonth : null, s.CreatedAt))
            .FirstOrDefaultAsync(ct);

    /// <summary>
    /// RUN8 Phase 9 (Phi, 10 Dec 2026: "120 per trial"): with no plan (a trial) the count runs from the trial's start,
    /// the subscription row's <c>CreatedAt</c> (written at registration, when the trial starts), so a trial across a
    /// month start can't send 120 twice. With a plan, from the UTC month start, as before. The two counts are cached
    /// under different keys, so a trial's count is never read as a plan's monthly count or the other way round.
    /// </summary>
    private async Task<int> CountSentAsync(Guid studioId, PlanAllowance? allowance, CancellationToken ct)
    {
        bool trial = allowance is { HasPlan: false };
        string key = CacheKey(studioId, trial);
        try
        {
            byte[]? cached = await cache.GetAsync(key, ct);
            if (cached is not null && cached.Length == 4) return BitConverter.ToInt32(cached);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Redis unavailable: SMS usage cache read skipped for studio {StudioId}", studioId);
        }

        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime from = trial
            ? allowance!.SubscriptionCreatedAt
            : new DateTime(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);

        // IgnoreQueryFilters approved: SmsAllowance, explicit studioId (jobs have no tenant context).
        int sent = await db.NotificationLogs.IgnoreQueryFilters()
            .Where(n => n.StudioId == studioId && n.DeletedAt == null
                        && n.Channel == NotificationChannel.Sms && n.IsSuccess
                        // SentAt, not the wall-clock CreatedAt (Clock sweep, 6 Dec); rows without it fall back.
                        && (n.SentAt ?? n.CreatedAt) >= from)
            .CountAsync(ct);

        try
        {
            await cache.SetAsync(key, BitConverter.GetBytes(sent), CacheOptions, ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Redis unavailable: SMS usage cache write skipped for studio {StudioId}", studioId);
        }

        return sent;
    }

    public async Task InvalidateSmsUsageAsync(Guid studioId, CancellationToken ct = default)
    {
        try
        {
            await cache.RemoveAsync(CacheKey(studioId, trial: false), ct);
            await cache.RemoveAsync(CacheKey(studioId, trial: true), ct);
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Redis unavailable: SMS usage cache invalidation skipped for studio {StudioId}", studioId);
        }
    }

    public async Task<SmsFallbackResult> FallBackAsync(SmsFallback fallback, CancellationToken ct = default)
    {
        if (fallback.AlreadyEmailed)
        {
            logger.LogInformation("SMS allowance used for studio {StudioId}: {Path} skipped (the client was emailed)",
                fallback.StudioId, fallback.Path);
            return new SmsFallbackResult(SmsFallbackOutcome.SkippedAlreadyEmailed, null);
        }

        if (string.IsNullOrWhiteSpace(fallback.Email))
        {
            logger.LogWarning("SMS allowance used for studio {StudioId}: {Path} not sent (no email address to use instead)",
                fallback.StudioId, fallback.Path);
            return new SmsFallbackResult(SmsFallbackOutcome.NothingSent, null);
        }

        string subject = fallback.Subject + ISmsAllowance.FallbackSubjectSuffix;
        bool sent = true;
        try
        {
            await notifications.SendEmailAsync(fallback.Email, subject, fallback.Body, ct);
        }
        catch (Exception ex)
        {
            sent = false;
            logger.LogWarning(ex, "SMS allowance used for studio {StudioId}: {Path} email instead failed",
                fallback.StudioId, fallback.Path);
        }

        NotificationLog log = new()
        {
            StudioId = fallback.StudioId,
            RecipientId = fallback.RecipientId,
            RecipientType = fallback.RecipientType,
            Channel = NotificationChannel.Email,
            Subject = subject,
            Body = fallback.Body,
            SentAt = clock.GetUtcNow().UtcDateTime,
            IsSuccess = sent,
            AppointmentId = fallback.AppointmentId,
            Kind = NotificationKinds.ForPath(fallback.Path),
        };

        try
        {
            db.NotificationLogs.Add(log);
            await db.SaveChangesAsync(ct);
        }
        catch (Exception ex)
        {
            // R3: never fail the action. The email (if sent) went out; only its log row is missing.
            logger.LogError(ex, "SMS allowance used for studio {StudioId}: {Path} email-instead log row not saved",
                fallback.StudioId, fallback.Path);
        }

        if (sent)
            logger.LogInformation("SMS allowance used for studio {StudioId}: {Path} sent by email",
                fallback.StudioId, fallback.Path);
        return new SmsFallbackResult(sent ? SmsFallbackOutcome.SentByEmail : SmsFallbackOutcome.EmailFailed, log);
    }

    /// <summary>The monthly count keeps its key ("sms:usage:{id}"); a trial's whole-trial count has its own.</summary>
    private static string CacheKey(Guid studioId, bool trial) =>
        trial ? $"{CacheKeyPrefix}trial:{studioId}" : $"{CacheKeyPrefix}{studioId}";

    private sealed record PlanAllowance(bool HasPlan, int? Max, DateTime SubscriptionCreatedAt);
}
