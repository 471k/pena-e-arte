using Microsoft.Extensions.Diagnostics.HealthChecks;
using Pena_e_Arte.Application.Platform.Health;

namespace Pena_e_Arte.API.Extensions;

/// <summary>
/// PB5: the admin Health page's Core tile runs the API's own registered health checks in process: the same ones
/// <c>/health</c> runs (database, Redis and, since TD11, Vault). Only each check's status and its fixed description
/// leave here; an exception a check caught is never passed on.
/// </summary>
public class CoreHealthChecks(HealthCheckService health) : ICoreHealthChecks
{
    public async Task<IReadOnlyList<CoreCheckResult>> RunAsync(CancellationToken ct = default)
    {
        HealthReport report = await health.CheckHealthAsync(ct);
        return report.Entries
            .Select(e => new CoreCheckResult(e.Key, e.Value.Status.ToString(), e.Value.Description))
            .ToList();
    }
}
