using System.Net;
using Microsoft.Extensions.Caching.Distributed;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Pena_e_Arte.Application.Platform.Health;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// TD11: see <see cref="IVaultHealthProbe"/>. Vault answers <c>sys/health</c> without a token: 200 unsealed and active,
/// 503 sealed, 501 not initialised (<c>standbyok=true</c> makes a standby 200 as well). Redis keeps the state 30 s; a
/// Redis that is down only means Vault is asked every time (2-second timeout), never a failed check.
/// </summary>
public class VaultHealthProbe(
    IHttpClientFactory httpClientFactory,
    IOptions<VaultOptions> options,
    IDistributedCache cache,
    ILogger<VaultHealthProbe> logger) : IVaultHealthProbe
{
    /// <summary>Its own client: a 2-second timeout (the job's client allows 5) and no request logging.</summary>
    public const string HttpClientName = "VaultHealthProbe";

    /// <summary>The call <c>VaultHealthCheckJob</c> makes first, unauthenticated.</summary>
    public const string SysHealthPath = "/v1/sys/health?standbyok=true";

    internal const string CacheKey = "health:vault";

    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    private static readonly DistributedCacheEntryOptions CacheOptions = new()
    {
        AbsoluteExpirationRelativeToNow = TimeSpan.FromSeconds(30),
    };

    public async Task<VaultHealthState> GetStateAsync(CancellationToken ct = default)
    {
        string address = options.Value.Address;
        if (string.IsNullOrWhiteSpace(address)) return VaultHealthState.NotConfigured;

        VaultHealthState? cached = await ReadCacheAsync(ct);
        if (cached is not null) return cached.Value;

        VaultHealthState state = await AskVaultAsync(address.TrimEnd('/'), ct);
        await WriteCacheAsync(state, ct);
        return state;
    }

    /// <summary>The same mapping as <c>VaultHealthCheckJob</c>'s first check.</summary>
    internal static VaultHealthState Map(HttpStatusCode status) => status switch
    {
        HttpStatusCode.OK => VaultHealthState.Ok,
        HttpStatusCode.ServiceUnavailable => VaultHealthState.Sealed,
        HttpStatusCode.NotImplemented => VaultHealthState.NotInitialised,
        _ => VaultHealthState.Unhealthy,
    };

    private async Task<VaultHealthState> AskVaultAsync(string baseUrl, CancellationToken ct)
    {
        try
        {
            HttpClient http = httpClientFactory.CreateClient(HttpClientName);
            using HttpResponseMessage response = await http.GetAsync(baseUrl + SysHealthPath, ct);
            return Map(response.StatusCode);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            // Includes the client's own 2-second timeout (a TaskCanceledException the caller didn't ask for).
            return VaultHealthState.Unreachable;
        }
    }

    private async Task<VaultHealthState?> ReadCacheAsync(CancellationToken ct)
    {
        try
        {
            string? value = await cache.GetStringAsync(CacheKey, ct);
            return Enum.TryParse(value, out VaultHealthState state) && Enum.IsDefined(state) ? state : null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("Redis unavailable: Vault health cache read skipped ({ExceptionType})", ex.GetType().Name);
            return null;
        }
    }

    private async Task WriteCacheAsync(VaultHealthState state, CancellationToken ct)
    {
        try
        {
            await cache.SetStringAsync(CacheKey, state.ToString(), CacheOptions, ct);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            logger.LogWarning("Redis unavailable: Vault health cache write skipped ({ExceptionType})", ex.GetType().Name);
        }
    }
}
