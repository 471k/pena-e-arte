using Microsoft.Extensions.Diagnostics.HealthChecks;
using Pena_e_Arte.Application.Platform.Health;

namespace Pena_e_Arte.API.Extensions;

/// <summary>
/// TD11 (10 Dec 2026): Vault's seal state on <c>/health</c> only, so the outside watcher (<c>.github/workflows/uptime.yml</c>)
/// can see a sealed Vault even when Hangfire, Loki or Grafana are down. Registered WITHOUT the "ready" tag: the pod
/// probes (<c>/health/live</c>, <c>/health/ready</c>) don't run it, so a sealed Vault never takes a pod out of service.
/// Sealed, not initialised, unhealthy or unreachable → <c>Degraded</c>, which keeps <c>/health</c> at 200 with the body
/// "Degraded" (the default writer prints the status word only, never this description). No Vault configured
/// (staging) → <c>Healthy</c>.
/// </summary>
public class VaultHealthCheck(IVaultHealthProbe probe) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        VaultHealthState state = await probe.GetStateAsync(cancellationToken);
        return ToResult(state);
    }

    internal static HealthCheckResult ToResult(VaultHealthState state) => state switch
    {
        VaultHealthState.Ok => HealthCheckResult.Healthy("Vault is unsealed"),
        VaultHealthState.NotConfigured => HealthCheckResult.Healthy("No Vault configured"),
        VaultHealthState.Sealed => HealthCheckResult.Degraded("Vault is sealed"),
        VaultHealthState.NotInitialised => HealthCheckResult.Degraded("Vault is not initialised"),
        VaultHealthState.Unreachable => HealthCheckResult.Degraded("Vault is unreachable"),
        _ => HealthCheckResult.Degraded("Vault is unhealthy"),
    };
}
