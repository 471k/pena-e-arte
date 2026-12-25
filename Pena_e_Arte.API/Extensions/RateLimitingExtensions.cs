using System.Security.Claims;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;
using StackExchange.Redis;

namespace Pena_e_Arte.API.Extensions;

public static class RateLimitingExtensions
{
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services)
    {
        // Configure the global rejection code and OnRejected handler. Policies are added
        // via PostConfigure below so IConnectionMultiplexer is available from DI.
        services.AddRateLimiter(opt =>
        {
            opt.RejectionStatusCode = StatusCodes.Status429TooManyRequests;

            opt.OnRejected = async (ctx, ct) =>
            {
                if (ctx.Lease.TryGetMetadata(MetadataName.RetryAfter, out TimeSpan retryAfter))
                    ctx.HttpContext.Response.Headers.RetryAfter =
                        ((int)retryAfter.TotalSeconds).ToString();

                ctx.HttpContext.Response.StatusCode = StatusCodes.Status429TooManyRequests;
                ctx.HttpContext.Response.ContentType = "application/json";
                await ctx.HttpContext.Response.WriteAsync(
                    """{"status":429,"message":"Too many requests. Please slow down."}""", ct);
            };
        });

        // PostConfigure<TDep1, TDep2> resolves both dependencies from DI at startup —
        // the correct pattern for options that depend on other services.
        services.AddOptions<RateLimiterOptions>()
            .PostConfigure<IConnectionMultiplexer, ILoggerFactory>(
                (opt, redis, loggerFactory) =>
                {
                    IDatabase db = redis.GetDatabase();
                    ILogger logger = loggerFactory.CreateLogger("Pena_e_Arte.RateLimiter");

                    //   Policy name    | Requests | Window
                    // ─────────────────────────────────────
                    //   auth           |    10    | 1 min   ← login, register (all three), forgot-password,
                    //                                          reset-password, verify-email, confirm-change-email
                    //   auth-provider  |    30    | 1 min   ← oauth/login, oauth/register: every token is signed
                    //                                          by Google or Apple
                    //   auth-session   |   120    | 1 min   ← refresh: a renewal token has 256 random bits. Per
                    //                                          address with room for a whole studio, since the
                    //                                          session's id is in the body, which isn't read here
                    //   auth-account   |    20    | 1 min   ← a signed-in person's own account (switch-studio,
                    //                                          devices, password, email), per user
                    //   public-write   |    30    | 1 min   ← review submit, artist view tracking
                    //   public-booking |    20    | 5 min   ← guest booking submit + presign — up to
                    //                                          6 images × 2 categories = 12 presign
                    //                                          calls + 1 submit is legitimate traffic;
                    //                                          8 (this policy's original limit) 429'd
                    //                                          a guest attaching more than ~7 photos —
                    //                                          found via /code-review, 2026-09-01
                    //   public-read    |   120    | 1 min   ← portfolio feed, studio/artist pages
                    //   billing        |    20    | 1 min   ← POK-calling billing mutations, per user
                    //   external-api   |    60    | 1 min   ← third-party integrations, per API key
                    //   support-write  |    10    | 1 hour  ← a new feedback report or support request, per user: each
                    //                                          support request sends one email. Replies aren't counted
                    //   support-message|    10    | 1 min   ← the assistant: a chat, a message, a vote, per user
                    //   support-guest  |    20    | 1 min   ← the same for visitors, per address: a studio's guests can
                    //                                          share one. What an answer costs is limited by the day
                    //                                          (SupportQuota), not here
                    //   support-guest-write | 10 | 1 hour  ← a visitor's support request, per address: each sends one email
                    //   support-picture     | 20 | 1 hour  ← a picture for the Help window, per user: each is a file in storage
                    //   support-guest-picture | 20 | 1 hour ← the same for visitors, per address

                    AddRedisPolicy(opt, db, logger, "auth", permitLimit: 10, window: TimeSpan.FromMinutes(1));
                    AddRedisPolicy(opt, db, logger, "auth-provider", permitLimit: 30, window: TimeSpan.FromMinutes(1));
                    AddRedisPolicy(opt, db, logger, "auth-session", permitLimit: 120, window: TimeSpan.FromMinutes(1));
                    AddRedisPolicy(
                        opt, db, logger, "auth-account", permitLimit: 20, window: TimeSpan.FromMinutes(1),
                        partitionKeySelector: AuthenticatedPartitionKey);
                    AddRedisPolicy(opt, db, logger, "public-write", permitLimit: 30, window: TimeSpan.FromMinutes(1));
                    AddRedisPolicy(opt, db, logger, "public-booking", permitLimit: 20, window: TimeSpan.FromMinutes(5));
                    AddRedisPolicy(opt, db, logger, "public-read", permitLimit: 120, window: TimeSpan.FromMinutes(1));
                    AddRedisPolicy(
                        opt, db, logger, "billing", permitLimit: 20, window: TimeSpan.FromMinutes(1),
                        partitionKeySelector: AuthenticatedPartitionKey);
                    AddRedisPolicy(
                        opt, db, logger, "external-api", permitLimit: 60, window: TimeSpan.FromMinutes(1),
                        partitionKeySelector: AuthenticatedPartitionKey);
                    AddRedisPolicy(
                        opt, db, logger, "support-write", permitLimit: 10, window: TimeSpan.FromHours(1),
                        partitionKeySelector: AuthenticatedPartitionKey);
                    AddRedisPolicy(
                        opt, db, logger, "support-message", permitLimit: 10, window: TimeSpan.FromMinutes(1),
                        partitionKeySelector: AuthenticatedPartitionKey);
                    AddRedisPolicy(opt, db, logger, "support-guest", permitLimit: 20, window: TimeSpan.FromMinutes(1));
                    AddRedisPolicy(opt, db, logger, "support-guest-write", permitLimit: 10, window: TimeSpan.FromHours(1));
                    AddRedisPolicy(
                        opt, db, logger, "support-picture", permitLimit: 20, window: TimeSpan.FromHours(1),
                        partitionKeySelector: AuthenticatedPartitionKey);
                    AddRedisPolicy(opt, db, logger, "support-guest-picture", permitLimit: 20, window: TimeSpan.FromHours(1));
                });

        return services;
    }

    // Every "billing"/"auth-account"/"external-api"/"support-write"/"support-message"/"support-picture" endpoint requires authentication, so partitioning by the
    // NameIdentifier claim (rather than IP) is both more precise and immune to many users/keys
    // sharing one office/NAT IP — for "external-api" this is the StudioApiKey's own id, so each
    // key gets its own bucket regardless of which IP the integration calls from. Reads the
    // claim directly instead of resolving ICurrentUser, matching CurrentUserService's own
    // extraction logic — this callback runs inside UseRateLimiter, which Program.cs now places
    // after UseAuthentication specifically so HttpContext.User is already populated here
    // (verified empirically: with the old ordering, IsAuthenticated was still false at this
    // point for every policy, so a user-id claim would never have been present).
    private static string AuthenticatedPartitionKey(HttpContext httpContext) =>
        httpContext.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? "unknown";

    private static void AddRedisPolicy(
        RateLimiterOptions opt,
        IDatabase redis,
        ILogger logger,
        string policyName,
        int permitLimit,
        TimeSpan window,
        Func<HttpContext, string>? partitionKeySelector = null)
    {
        opt.AddPolicy<string>(policyName, httpContext =>
        {
            // Partition key = client IP by default. X-Forwarded-For is NOT trusted here
            // directly — ForwardedHeadersMiddleware (Program.cs) rewrites RemoteIpAddress to
            // the real client IP before this policy runs.
            string partitionKey = partitionKeySelector is not null
                ? partitionKeySelector(httpContext)
                : httpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
            string redisKey = $"rl:{policyName}:{partitionKey}";

            return RateLimitPartition.Get(
                partitionKey: partitionKey,
                factory: _ => new RedisFixedWindowRateLimiter(
                    redis, redisKey, permitLimit, window, logger));
        });
    }
}
