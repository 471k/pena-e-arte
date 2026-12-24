using System.Threading.RateLimiting;
using Microsoft.AspNetCore.RateLimiting;

namespace Pena_e_Arte.IntegrationTests.Infrastructure;

/// <summary>
/// Request limits that never refuse, for tests of what an endpoint does. An endpoint whose policy isn't registered answers
/// 500, so every name an auth route carries is here. The real limits need Redis: <c>AuthRateLimitingTests</c> covers them.
/// </summary>
internal static class NoRequestLimits
{
    public static RateLimiterOptions AddAuthPoliciesWithoutLimit(this RateLimiterOptions options)
    {
        foreach (string policy in new[] { "auth", "auth-provider", "auth-session", "auth-account" })
            options.AddPolicy(policy, _ => RateLimitPartition.GetNoLimiter("test"));
        return options;
    }
}
