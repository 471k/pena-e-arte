using Microsoft.Extensions.Logging;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using StackExchange.Redis;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// <see cref="ISignInPace"/> in Redis. Per scope a count (<c>signin:n:{scope}:{hash}</c>, 24 hours from the last try) and,
/// while one runs, a wait (<c>signin:w:{scope}:{hash}</c>). One script asks and counts, so two tries at the same moment
/// can't both slip past a wait: the wait is set by the counted try itself, before its password is looked at.
/// <para>Like <see cref="RedisSessionRevocationStore"/> it lets the request go ahead when Redis is down or slow, waits
/// 500 ms at most and warns once a minute per pod. A singleton.</para>
/// </summary>
public sealed class RedisSignInPace(IConnectionMultiplexer redis, TimeProvider time, ILogger<RedisSignInPace> logger)
    : ISignInPace
{
    public static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(500);

    // KEYS: for each scope the wait and the count. ARGV: how long a count is kept, where each scope starts, the waits.
    private const string Script = """
        local left = math.max(redis.call('PTTL', KEYS[1]), redis.call('PTTL', KEYS[3]))
        if left > 0 then return {1, left, 0, 0} end

        local wait, scope, tries = 0, 0, 0
        for s = 1, 2 do
            local count = redis.call('INCR', KEYS[2 * s])
            redis.call('EXPIRE', KEYS[2 * s], ARGV[1])
            local step = count - tonumber(ARGV[1 + s]) + 1
            if step >= 1 then
                local seconds = tonumber(ARGV[3 + math.min(step, #ARGV - 3)])
                redis.call('SET', KEYS[2 * s - 1], '1', 'EX', seconds)
                if seconds > wait then wait, scope, tries = seconds, s, count end
            end
        end
        return {0, wait * 1000, scope, tries}
        """;

    private static readonly RedisValue[] Arguments =
    [
        (long)SignInPaceRules.CountKeptFor.TotalSeconds,
        SignInPaceRules.PairStartsAt,
        SignInPaceRules.AccountStartsAt,
        .. SignInPaceRules.Waits.Select(wait => (RedisValue)(long)wait.TotalSeconds),
    ];

    private readonly OncePerMinute _warning = new(time);

    public async Task<SignInPaceAnswer> TryAsync(string email, string? addressPrefix, CancellationToken ct)
    {
        try
        {
            if (!redis.IsConnected)
            {
                Skipped("not connected");
                return default;
            }

            RedisResult[] answer = (RedisResult[])(await redis.GetDatabase()
                .ScriptEvaluateAsync(Script, Keys(email, addressPrefix), Arguments)
                .WaitAsync(Timeout, ct))!;
            return new SignInPaceAnswer(
                Refused: (long)answer[0] == 1,
                Wait: TimeSpan.FromMilliseconds((long)answer[1]),
                Scope: (SignInPaceScope)(int)answer[2],
                Tries: (int)answer[3]);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Skipped(ex.GetType().Name);
            return default;
        }
    }

    public async Task ClearAsync(string email, string? addressPrefix, CancellationToken ct)
    {
        try
        {
            if (redis.IsConnected)
                await redis.GetDatabase().KeyDeleteAsync(Keys(email, addressPrefix)).WaitAsync(Timeout, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Skipped(ex.GetType().Name);
        }
    }

    internal static RedisKey[] Keys(string email, string? addressPrefix)
    {
        string pair = RedisKeyHash.Of("signin", email, addressPrefix ?? "unknown");
        string account = RedisKeyHash.Of("signin", email);
        return [$"signin:w:pair:{pair}", $"signin:n:pair:{pair}", $"signin:w:account:{account}", $"signin:n:account:{account}"];
    }

    private void Skipped(string reason)
    {
        if (_warning.IsDue(out long count))
            logger.LogWarning("Sign-in pace skipped: Redis unavailable ({Reason}); {SkippedChecks} time(s) since the last warning",
                reason, count);
    }
}
