namespace Pena_e_Arte.Application.Platform.Health;

/// <param name="Name">The registered check's name: database, redis, vault.</param>
/// <param name="Status">Healthy, Degraded or Unhealthy.</param>
/// <param name="Description">The check's own fixed description (e.g. "Vault is sealed"); never an exception message.</param>
public record CoreCheckResult(string Name, string Status, string? Description);

/// <summary>
/// PB5: runs the API's registered health checks in process (the same ones <c>/health</c> runs: database, Redis and,
/// since TD11, Vault), for the Core tile of the admin Health page.
/// </summary>
public interface ICoreHealthChecks
{
    Task<IReadOnlyList<CoreCheckResult>> RunAsync(CancellationToken ct = default);
}
