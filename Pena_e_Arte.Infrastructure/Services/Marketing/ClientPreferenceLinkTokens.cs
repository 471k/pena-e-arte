using System.Buffers.Text;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services.Marketing;

/// <summary>
/// OPT2 (9 Dec 2026): signs and reads the client preference link token.
/// <para><b>Key.</b> Derived with HKDF-SHA256 from the JWT signing key (<c>Jwt:SecretKey</c>, read from
/// configuration exactly as the JWT setup reads it), info <see cref="Purpose"/>. No new secret: nothing in Vault or
/// GitHub changes, and no key is in source. A different purpose string gives an unrelated key, so this key signs
/// nothing else and a JWT signature can never pass as a link signature or the other way round. Rotating the JWT
/// key ends every link, which is acceptable: a newer email carries a new one.</para>
/// <para><b>Token.</b> <c>base64url(payload) "." base64url(HMAC-SHA256(key, payload))</c>, payload
/// <c>v1|{clientId:N}|{studioId:N}|{issuedAtUnix}|{expiresAtUnix}</c>. URL-safe, no padding. The signature is
/// compared with <see cref="CryptographicOperations.FixedTimeEquals"/> before anything in the payload is trusted.</para>
/// </summary>
public sealed class ClientPreferenceLinkTokens : IClientPreferenceLinkTokens
{
    /// <summary>The HKDF info string. Changing it ends every link already sent.</summary>
    public const string Purpose = "client-preferences-link-v1";

    /// <summary>How long a link works after the email that carries it was sent.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromDays(90);

    private const string Version = "v1";
    private const int MaxTokenLength = 512;

    private readonly byte[] _key;
    private readonly TimeProvider _time;

    public ClientPreferenceLinkTokens(IConfiguration configuration, TimeProvider time)
    {
        string? jwtKey = configuration["Jwt:SecretKey"];
        if (string.IsNullOrEmpty(jwtKey))
            throw new InvalidOperationException(
                "Jwt:SecretKey must be set: the client preference link key is derived from it.");

        _key = HKDF.DeriveKey(
            HashAlgorithmName.SHA256,
            ikm: Encoding.UTF8.GetBytes(jwtKey),
            outputLength: 32,
            salt: [],
            info: Encoding.UTF8.GetBytes(Purpose));
        _time = time;
    }

    public string Issue(Guid clientId, Guid studioId)
    {
        DateTimeOffset now = _time.GetUtcNow();
        long issuedAt = now.ToUnixTimeSeconds();
        long expiresAt = now.Add(Lifetime).ToUnixTimeSeconds();
        string payload = string.Join('|',
            Version, clientId.ToString("N"), studioId.ToString("N"),
            issuedAt.ToString(CultureInfo.InvariantCulture), expiresAt.ToString(CultureInfo.InvariantCulture));

        byte[] payloadBytes = Encoding.UTF8.GetBytes(payload);
        byte[] signature = HMACSHA256.HashData(_key, payloadBytes);
        return $"{Base64Url.EncodeToString(payloadBytes)}.{Base64Url.EncodeToString(signature)}";
    }

    public ClientPreferenceLinkCheck Read(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength) return ClientPreferenceLinkCheck.Invalid;

        int dot = token.IndexOf('.');
        if (dot <= 0 || dot != token.LastIndexOf('.')) return ClientPreferenceLinkCheck.Invalid;

        byte[] payloadBytes;
        byte[] provided;
        try
        {
            payloadBytes = Base64Url.DecodeFromChars(token.AsSpan(0, dot));
            provided = Base64Url.DecodeFromChars(token.AsSpan(dot + 1));
        }
        catch (FormatException)
        {
            return ClientPreferenceLinkCheck.Invalid;
        }

        // Signature first: nothing in the payload is read before it verifies. Re-encoding both halves and comparing
        // with the token also refuses a second spelling of the same bytes (base64url's unused trailing bits).
        byte[] expected = HMACSHA256.HashData(_key, payloadBytes);
        if (!CryptographicOperations.FixedTimeEquals(expected, provided)) return ClientPreferenceLinkCheck.Invalid;
        if (!string.Equals(
                $"{Base64Url.EncodeToString(payloadBytes)}.{Base64Url.EncodeToString(provided)}", token, StringComparison.Ordinal))
            return ClientPreferenceLinkCheck.Invalid;

        string[] parts = Encoding.UTF8.GetString(payloadBytes).Split('|');
        if (parts.Length != 5 || parts[0] != Version) return ClientPreferenceLinkCheck.Invalid;
        if (!Guid.TryParseExact(parts[1], "N", out Guid clientId)) return ClientPreferenceLinkCheck.Invalid;
        if (!Guid.TryParseExact(parts[2], "N", out Guid studioId)) return ClientPreferenceLinkCheck.Invalid;
        if (!long.TryParse(parts[4], NumberStyles.None, CultureInfo.InvariantCulture, out long expiresAtUnix))
            return ClientPreferenceLinkCheck.Invalid;

        DateTimeOffset expiresAt;
        try
        {
            expiresAt = DateTimeOffset.FromUnixTimeSeconds(expiresAtUnix);
        }
        catch (ArgumentOutOfRangeException)
        {
            return ClientPreferenceLinkCheck.Invalid;
        }

        ClientPreferenceLinkStatus status = _time.GetUtcNow() < expiresAt
            ? ClientPreferenceLinkStatus.Valid
            : ClientPreferenceLinkStatus.Expired;
        return new ClientPreferenceLinkCheck(status, clientId, studioId, expiresAt);
    }
}
