namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>
/// OPT2 (9 Dec 2026): the signed link in a client's reminder and campaign emails that opens that client's email
/// preferences at one studio without signing in, and the RFC 8058 one-click unsubscribe URL of campaign emails.
/// A token names one Client row (which belongs to one studio) and that studio, and grants nothing else: no
/// sign-in, no other data. HMAC-SHA256 with a key derived from the JWT signing key (HKDF, purpose
/// <c>client-preferences-link-v1</c>), so there is no extra secret to manage. Valid for 90 days.
/// </summary>
public interface IClientPreferenceLinkTokens
{
    /// <summary>A new token for this client at this studio, issued now.</summary>
    string Issue(Guid clientId, Guid studioId);

    /// <summary>
    /// Checks the signature first (constant time), then the expiry. <see cref="ClientPreferenceLinkStatus.Invalid"/>
    /// carries no ids; <see cref="ClientPreferenceLinkStatus.Expired"/> carries the signed ids, which are authentic
    /// but must only be used for what an expired link may still do (show the studio's name, turn campaigns off).
    /// </summary>
    ClientPreferenceLinkCheck Read(string token);
}

public enum ClientPreferenceLinkStatus
{
    Invalid,
    Expired,
    Valid,
}

/// <summary>The outcome of <see cref="IClientPreferenceLinkTokens.Read"/>. Ids are Guid.Empty when Invalid.</summary>
public readonly record struct ClientPreferenceLinkCheck(
    ClientPreferenceLinkStatus Status,
    Guid ClientId,
    Guid StudioId,
    DateTimeOffset ExpiresAt)
{
    public static ClientPreferenceLinkCheck Invalid { get; } = new(ClientPreferenceLinkStatus.Invalid, Guid.Empty, Guid.Empty, default);
}
