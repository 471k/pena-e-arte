using System.Data;
using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Infrastructure.Persistence;
using StackExchange.Redis;

namespace Pena_e_Arte.Infrastructure.Services.SupportAssistant;

/// <summary>
/// <see cref="ISupportQuota"/>. People who are signed in are counted by UTC month in MySQL, where a restart or a full Redis
/// loses nothing: one conditional UPDATE for each pool, all or none. Visitors are counted by UTC day in Redis. Both refuse
/// when they can't count, because each answer costs money.
/// </summary>
public sealed class SupportQuota(
    AppDbContext db, IConnectionMultiplexer redis, ISupportSettings settings, TimeProvider clock, ILogger<SupportQuota> logger)
    : ISupportQuota
{
    internal const string AllClientsPool = "clients";
    private const string RedisPrefix = "support:guest:";

    /// <summary>Counts all three or none: the first full one is the answer (1 to 3), 0 when each got its place.</summary>
    private const string TakeScript = """
        for i = 1, #KEYS do
            if tonumber(redis.call('GET', KEYS[i]) or '0') >= tonumber(ARGV[i]) then return i end
        end
        for i = 1, #KEYS do
            if redis.call('INCR', KEYS[i]) == 1 then redis.call('EXPIRE', KEYS[i], 90000) end
        end
        return 0
        """;

    private const string GiveBackScript = """
        for i = 1, #KEYS do
            if tonumber(redis.call('GET', KEYS[i]) or '0') > 0 then redis.call('DECR', KEYS[i]) end
        end
        return 0
        """;

    public async Task<SupportQuotaPlace> TakeAsync(SupportCaller caller)
    {
        if (caller.IsAdmin) return SupportQuotaPlace.Unlimited;
        if (caller.IsGuest) return await TakeGuestAsync(caller);

        string month = clock.GetUtcNow().UtcDateTime.ToString("yyyy-MM", CultureInfo.InvariantCulture);
        return caller.IsStudioTeam
            ? await TakeAsync(month, [new Pool($"studio:{caller.StudioId:N}", settings.StudioMonthlyLimit, SupportQuotaPlace.FullForStudio)])
            // Their own first, then everyone's. The order is the same for all, so two requests can't wait for each other.
            : await TakeAsync(month,
            [
                new Pool($"user:{caller.UserId:N}", settings.ClientMonthlyLimit, SupportQuotaPlace.FullForPerson),
                new Pool(AllClientsPool, settings.AllClientsMonthlyLimit, SupportQuotaPlace.FullForEveryone),
            ]);
    }

    public async Task GiveBackAsync(SupportQuotaPlace place)
    {
        if (place.Pools.Count == 0) return;
        if (place.Pools[0].StartsWith(RedisPrefix, StringComparison.Ordinal))
        {
            try
            {
                await redis.GetDatabase().ScriptEvaluateAsync(GiveBackScript, [.. place.Pools.Select(p => (RedisKey)p)]);
            }
            catch (Exception ex) when (IsRedisDown(ex))
            {
                logger.LogWarning("A visitor's place could not be given back after a failed call: {ErrorType}", ex.GetType().Name);
            }

            return;
        }

        foreach (string pool in place.Pools)
            await db.Database.ExecuteSqlAsync(
                $"UPDATE `support_quota_usages` SET `Count` = `Count` - 1 WHERE `PoolKey` = {pool} AND `Period` = {place.Period} AND `Count` > 0");
    }

    private async Task<SupportQuotaPlace> TakeAsync(string month, List<Pool> pools)
    {
        // The month's rows, outside the transaction: INSERT IGNORE takes a shared lock when the row is there already, and
        // two requests holding one would wait for each other at the UPDATE.
        foreach (Pool pool in pools)
            if (!await db.SupportQuotaUsages.AnyAsync(q => q.PoolKey == pool.Key && q.Period == month))
                await db.Database.ExecuteSqlAsync(
                    $"INSERT IGNORE INTO `support_quota_usages` (`PoolKey`, `Period`, `Count`) VALUES ({pool.Key}, {month}, 0)");

        await using IDbContextTransaction transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted);
        foreach (Pool pool in pools)
        {
            int taken = await db.Database.ExecuteSqlAsync(
                $"UPDATE `support_quota_usages` SET `Count` = `Count` + 1 WHERE `PoolKey` = {pool.Key} AND `Period` = {month} AND `Count` < {pool.Limit}");
            // Leaving without a commit takes back what an earlier pool counted.
            if (taken == 0) return SupportQuotaPlace.None(pool.WhenFull);
        }

        await transaction.CommitAsync();
        return new SupportQuotaPlace(null, pools.Select(p => p.Key).ToList(), month);
    }

    private async Task<SupportQuotaPlace> TakeGuestAsync(SupportCaller caller)
    {
        string day = clock.GetUtcNow().UtcDateTime.ToString("yyyyMMdd", CultureInfo.InvariantCulture);
        List<string> keys =
        [
            $"{RedisPrefix}{day}:session:{caller.GuestSessionHash}",
            $"{RedisPrefix}{day}:ip:{RedisKeyHash.Of("support-guest", caller.IpAddress ?? "unknown")}",
            $"{RedisPrefix}{day}:all",
        ];
        try
        {
            long full = (long)await redis.GetDatabase().ScriptEvaluateAsync(
                TakeScript, [.. keys.Select(k => (RedisKey)k)],
                [settings.GuestSessionDailyLimit, settings.GuestIpDailyLimit, settings.AllGuestsDailyLimit]);
            return full == 0 ? new SupportQuotaPlace(null, keys, day) : SupportQuotaPlace.None(SupportQuotaPlace.FullForEveryone);
        }
        catch (Exception ex) when (IsRedisDown(ex))
        {
            // The kind of error only: its text can hold the keys.
            logger.LogWarning("A visitor's question can't be counted, so it isn't answered: {ErrorType}", ex.GetType().Name);
            return SupportQuotaPlace.None(SupportQuotaPlace.FullForEveryone);
        }
    }

    /// <summary>A slow Redis is a <see cref="TimeoutException"/>, not a <see cref="RedisException"/>.</summary>
    private static bool IsRedisDown(Exception ex) => ex is RedisException or RedisTimeoutException;

    private sealed record Pool(string Key, int Limit, string WhenFull);
}
