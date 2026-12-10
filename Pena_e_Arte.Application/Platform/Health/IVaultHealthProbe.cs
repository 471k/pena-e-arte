namespace Pena_e_Arte.Application.Platform.Health;

/// <summary>What Vault's unauthenticated <c>/v1/sys/health</c> said, as one state.</summary>
public enum VaultHealthState
{
    /// <summary>No Vault address configured (staging, local runs without Vault): nothing to check.</summary>
    NotConfigured,

    /// <summary>Initialised, unsealed and active (or a standby, which isn't an outage).</summary>
    Ok,

    /// <summary>503: sealed. Every POK card payment fails until someone unseals it.</summary>
    Sealed,

    /// <summary>501: not initialised.</summary>
    NotInitialised,

    /// <summary>Any other HTTP answer.</summary>
    Unhealthy,

    /// <summary>No answer within the timeout, or the connection failed.</summary>
    Unreachable,
}

/// <summary>
/// TD11 (10 Dec 2026): Vault's seal state for the <c>/health</c> check and the admin Health page. The same
/// unauthenticated <c>sys/health</c> call as <c>VaultHealthCheckJob</c> (no token, so no policy capability), with a
/// 2-second timeout, and the answer cached 30 seconds in Redis so a busy <c>/health</c> doesn't hit Vault on every
/// request. Never throws (cancellation by the caller aside): a failure is <see cref="VaultHealthState.Unreachable"/>.
/// It checks the seal only; the app's token and its permissions stay with <c>VaultHealthCheckJob</c>.
/// </summary>
public interface IVaultHealthProbe
{
    Task<VaultHealthState> GetStateAsync(CancellationToken ct = default);
}
