using Microsoft.AspNetCore.Diagnostics.HealthChecks;

namespace Pena_e_Arte.API.Extensions;

/// <summary>
/// The three health endpoints, in one place so the tests run exactly what Program.cs registers.
/// <list type="bullet">
/// <item><c>/health/live</c>: no checks (the process answers). The pods' liveness and startup probe.</item>
/// <item><c>/health/ready</c>: the "ready" checks, database and Redis. The pods' readiness probe: it gates whether a pod
/// gets traffic, so it checks only this app's own dependencies, never an outside service (2026-10-23).</item>
/// <item><c>/health</c>: every check, Vault included (TD11, 10 Dec 2026). The body is one word: <c>Healthy</c>,
/// <c>Degraded</c> (still 200) or <c>Unhealthy</c> (503). A sealed or unreachable Vault is <c>Degraded</c>, so CD and the
/// probes are unaffected, while <c>.github/workflows/uptime.yml</c>, outside the cluster, alerts on anything but
/// <c>Healthy</c>.</item>
/// </list>
/// W9 (9 Dec 2026): the "stripe" check, which was tagged "external" and shown on /health only, went with Stripe billing.
/// </summary>
public static class HealthCheckExtensions
{
    public const string ReadyTag = "ready";

    public static IHealthChecksBuilder AddApiHealthChecks(this IServiceCollection services) =>
        services.AddHealthChecks()
            .AddCheck<RedisHealthCheck>("redis", tags: [ReadyTag])
            .AddCheck<DatabaseHealthCheck>("database", tags: [ReadyTag])
            // Not tagged "ready": the probes never run it, so a sealed Vault never takes a pod out of service.
            .AddCheck<VaultHealthCheck>("vault");

    /// <summary>Maps the three endpoints; returns <c>/health</c>'s builder (the one reachable from outside).</summary>
    public static IEndpointConventionBuilder MapApiHealthChecks(this IEndpointRouteBuilder app)
    {
        app.MapHealthChecks("/health/live", new HealthCheckOptions { Predicate = _ => false });
        app.MapHealthChecks("/health/ready", new HealthCheckOptions { Predicate = check => check.Tags.Contains(ReadyTag) });
        return app.MapHealthChecks("/health");
    }
}
