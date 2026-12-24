using Microsoft.Extensions.Logging;
using Pena_e_Arte.Domain.Interfaces;
using StackExchange.Redis;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// <see cref="IAuthMailPace"/> in Redis: a key that lives a minute after each email (<c>authmail:w:{kind}:{hash}</c>) and a
/// count for the hour that starts with the first one (<c>authmail:n:{kind}:{hash}</c>). When Redis is down or slow the
/// email goes out, with one warning a minute per pod. A singleton.
/// </summary>
public sealed class RedisAuthMailPace(IConnectionMultiplexer redis, TimeProvider time, ILogger<RedisAuthMailPace> logger)
    : IAuthMailPace
{
    public static readonly TimeSpan Between = TimeSpan.FromMinutes(1);
    public const int PerHour = 5;

    private const string TakeScript = """
        local left = redis.call('PTTL', KEYS[1])
        if left > 0 then return left end
        if tonumber(redis.call('GET', KEYS[2]) or '0') >= tonumber(ARGV[2]) then
            return math.max(redis.call('PTTL', KEYS[2]), 1)
        end
        redis.call('SET', KEYS[1], '1', 'EX', ARGV[1])
        if redis.call('INCR', KEYS[2]) == 1 then redis.call('EXPIRE', KEYS[2], 3600) end
        return 0
        """;

    private const string GiveBackScript = """
        redis.call('DEL', KEYS[1])
        if redis.call('EXISTS', KEYS[2]) == 1 then redis.call('DECR', KEYS[2]) end
        return 0
        """;

    private readonly OncePerMinute _warning = new(time);

    public async Task<TimeSpan> TryTakeAsync(string kind, string recipient, CancellationToken ct) =>
        TimeSpan.FromMilliseconds(await RunAsync(TakeScript, kind, recipient, ct));

    public Task GiveBackAsync(string kind, string recipient, CancellationToken ct) =>
        RunAsync(GiveBackScript, kind, recipient, ct);

    private async Task<long> RunAsync(string script, string kind, string recipient, CancellationToken ct)
    {
        try
        {
            if (!redis.IsConnected)
            {
                Skipped("not connected");
                return 0;
            }

            return (long)await redis.GetDatabase()
                .ScriptEvaluateAsync(script, Keys(kind, recipient), [(long)Between.TotalSeconds, PerHour])
                .WaitAsync(RedisSignInPace.Timeout, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Skipped(ex.GetType().Name);
            return 0;
        }
    }

    internal static RedisKey[] Keys(string kind, string recipient)
    {
        string hash = RedisKeyHash.Of("authmail", recipient);
        return [$"authmail:w:{kind}:{hash}", $"authmail:n:{kind}:{hash}"];
    }

    private void Skipped(string reason)
    {
        if (_warning.IsDue(out long count))
            logger.LogWarning("Account email pace skipped: Redis unavailable ({Reason}); {SkippedChecks} time(s) since the last warning",
                reason, count);
    }
}
