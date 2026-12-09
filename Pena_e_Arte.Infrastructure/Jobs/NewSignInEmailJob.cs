using Hangfire;
using MediatR;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Auth.Sessions;
using StackExchange.Redis;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// SIG1: sends the "New sign-in to your TattooOS account" email for one session, queued by a sign-in so the sign-in
/// never waits for mail. At most one email per session: the first run claims the session in Redis, so a second run of
/// the same job (Hangfire runs a job at least once) sends nothing. A failed send gives the claim back and throws, so
/// Hangfire tries again; three tries, because a sign-in alert that arrives hours late is of little use. Redis is a
/// best-effort de-duplicator here, never a gate: without it the email still goes.
/// </summary>
[AutomaticRetry(Attempts = MaxRetries)]
public class NewSignInEmailJob(ISender sender, IConnectionMultiplexer redis, ILogger<NewSignInEmailJob> logger)
{
    public const int MaxRetries = 3;

    /// <summary>Long enough to outlive every retry; the session id is never reused.</summary>
    public static readonly TimeSpan ClaimLifetime = TimeSpan.FromDays(1);

    public static string ClaimKey(Guid sessionId) => $"signin-email:{sessionId:N}";

    public async Task ExecuteAsync(Guid sessionId, CancellationToken ct = default)
    {
        string key = ClaimKey(sessionId);
        bool claimed = true;
        try
        {
            // All five arguments, typed exactly, as JobScheduler does: binds to the (TimeSpan?, When, CommandFlags) overload.
            claimed = await redis.GetDatabase().StringSetAsync(
                key, "1", (TimeSpan?)ClaimLifetime, When.NotExists, CommandFlags.None);
        }
        catch (RedisException ex)
        {
            logger.LogWarning("New sign-in email for session {SessionId}: Redis unavailable ({ErrorType}), sending without the once-only check",
                sessionId, ex.GetType().Name);
        }

        if (!claimed)
        {
            logger.LogInformation("New sign-in email for session {SessionId} already handled; nothing sent", sessionId);
            return;
        }

        try
        {
            await sender.Send(new SendNewSignInEmailCommand(sessionId), ct);
        }
        catch
        {
            await ReleaseClaimAsync(key, sessionId);
            throw;
        }
    }

    private async Task ReleaseClaimAsync(string key, Guid sessionId)
    {
        try
        {
            await redis.GetDatabase().KeyDeleteAsync(key);
        }
        catch (RedisException ex)
        {
            // The retry then finds the claim and sends nothing: logged so the missing email can be explained.
            logger.LogWarning("New sign-in email for session {SessionId}: claim not released ({ErrorType}); a retry will skip it",
                sessionId, ex.GetType().Name);
        }
    }
}
