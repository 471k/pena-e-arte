namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>
/// The studio's cached POK bearer token (Redis, up to 8 hours). Forgotten whenever the studio's keys change or go, so
/// the next call signs in with the keys stored now: a token minted for the old merchant would otherwise keep being sent
/// after the owner connects a different POK business. Best effort: a Redis outage only means the old token expires on
/// its own.
/// </summary>
public interface IPokTokenCache
{
    Task ForgetAsync(Guid studioId, CancellationToken ct);
}
