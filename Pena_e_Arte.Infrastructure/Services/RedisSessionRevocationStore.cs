using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Domain.Interfaces;
using StackExchange.Redis;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// SESS2: <see cref="ISessionRevocationStore"/> in Redis. One key per ended session (<c>session-revoked:{id}</c>, value
/// "1"), written with a lifetime of the access token's lifetime plus a minute: no token of an ended session can be
/// newer than the moment it ended (refresh, the studio switch and the invite accept all refuse an ended session since
/// PB3/SESS1), so none outlives the key. A set of keys rather than one Redis set because set members can't expire one
/// by one.
/// <para><b>Fails open</b> (Decisions Log, SESS2): with Redis down or slow the request is allowed and a warning is
/// logged, at most once a minute per pod with the number of checks skipped since, ids only. A check never waits for a
/// reconnect: a disconnected multiplexer is answered at once, and a read is capped at <see cref="ReadTimeout"/>.
/// A singleton (all its dependencies are).</para>
/// </summary>
public sealed class RedisSessionRevocationStore(
    IConnectionMultiplexer redis,
    IConfiguration configuration,
    TimeProvider time,
    ILogger<RedisSessionRevocationStore> logger) : ISessionRevocationStore
{
    public const string KeyPrefix = "session-revoked:";

    /// <summary>The longest a check waits for Redis before it allows the request.</summary>
    public static readonly TimeSpan ReadTimeout = TimeSpan.FromMilliseconds(500);

    /// <summary>Added to the access token's lifetime: covers clock differences between the pods.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan WarningInterval = TimeSpan.FromMinutes(1);

    // Registered as a singleton, so per pod: when the last "check skipped" warning was written, and how many checks
    // were skipped since.
    private long _lastWarningTicks = long.MinValue / 2;
    private long _skippedSinceWarning;

    public static string Key(Guid sessionId) => KeyPrefix + sessionId.ToString("N");

    /// <summary>The access token's lifetime (<c>Jwt:AccessTokenExpiryMinutes</c>, 15 by default) plus <see cref="Margin"/>.</summary>
    public TimeSpan KeyLifetime =>
        TimeSpan.FromMinutes(configuration.GetValue<int?>("Jwt:AccessTokenExpiryMinutes") is int minutes and > 0 ? minutes : 15)
        + Margin;

    public async Task RevokeAsync(IReadOnlyCollection<Guid> sessionIds, CancellationToken ct)
    {
        if (sessionIds.Count == 0) return;
        try
        {
            IDatabase db = redis.GetDatabase();
            TimeSpan lifetime = KeyLifetime;
            Task[] writes = sessionIds.Select(id => (Task)db.StringSetAsync(Key(id), "1", lifetime, When.Always, CommandFlags.None)).ToArray();
            await Task.WhenAll(writes).WaitAsync(TimeSpan.FromSeconds(2), ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // The sessions are ended in the database (nothing renews them); only their current access tokens keep
            // working until they expire, as they did before SESS2.
            logger.LogWarning("Ended sessions {SessionIds} could not be recorded in Redis ({ErrorType}); their access tokens work until they expire",
                string.Join(",", sessionIds), ex.GetType().Name);
        }
    }

    public async Task<bool> IsRevokedAsync(Guid sessionId, CancellationToken ct)
    {
        try
        {
            if (!redis.IsConnected)
            {
                Skipped("not connected");
                return false;
            }

            return await redis.GetDatabase().KeyExistsAsync(Key(sessionId)).WaitAsync(ReadTimeout, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            Skipped(ex.GetType().Name);
            return false;
        }
    }

    /// <summary>Fail open: the request goes on; one warning a minute per pod says how many checks were skipped.</summary>
    private void Skipped(string reason)
    {
        long skipped = Interlocked.Increment(ref _skippedSinceWarning);
        long now = time.GetUtcNow().UtcTicks;
        long last = Interlocked.Read(ref _lastWarningTicks);
        if (now - last < WarningInterval.Ticks || Interlocked.CompareExchange(ref _lastWarningTicks, now, last) != last)
            return;

        Interlocked.Exchange(ref _skippedSinceWarning, 0);
        logger.LogWarning("Session check skipped: Redis unavailable ({Reason}); {SkippedChecks} request(s) allowed without it since the last warning",
            reason, skipped);
    }
}
