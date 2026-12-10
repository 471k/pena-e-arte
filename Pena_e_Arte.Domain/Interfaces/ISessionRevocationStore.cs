namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>
/// SESS2: the sessions ended (signed out, ended from the devices page, every other device after a password change or
/// reset, a lockout, a reused refresh token) while access tokens naming them may still be unexpired. The JWT bearer
/// handler asks <see cref="IsRevokedAsync"/> on every request whose token carries a session id, so a signed-out
/// device's access token stops working at once instead of at its expiry.
/// <para>Kept in Redis, never in process memory (two API replicas; CLAUDE.md), one key per session with a lifetime of
/// the access token's longest remaining life, so the store never grows past the sessions ended in the last few
/// minutes. <b>Fails open:</b> when Redis can't be read the request is allowed and a warning is logged (ids only); the
/// tokens are short-lived (Decisions Log, SESS2).</para>
/// </summary>
public interface ISessionRevocationStore
{
    /// <summary>
    /// Records <paramref name="sessionIds"/> as ended until every access token they may hold has expired. Never throws:
    /// a failure is logged (warning, ids only) and those tokens keep working until they expire, as before SESS2. The
    /// session rows are already ended in the database, so no token is renewed either way.
    /// </summary>
    Task RevokeAsync(IReadOnlyCollection<Guid> sessionIds, CancellationToken ct);

    /// <summary>True when the session was ended while its tokens may still be unexpired. False when it wasn't, or when
    /// the store can't be read (fail open, warning logged). One Redis round trip.</summary>
    Task<bool> IsRevokedAsync(Guid sessionId, CancellationToken ct);
}
