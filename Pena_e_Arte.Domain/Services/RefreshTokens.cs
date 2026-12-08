using System.Diagnostics.CodeAnalysis;
using System.Security.Cryptography;
using System.Text;

namespace Pena_e_Arte.Domain.Services;

/// <summary>
/// PB3: the refresh token's shape and how it is checked. A token is <c>{sessionId}.{random}</c>; the server keeps
/// only the SHA-256 of the random part, and compares hashes in constant time.
/// <para>The token before sessions existed was <c>{userId}.{random}</c>: the same shape, so the first part is looked
/// up as a session first and as a user second (accepted once, see IdentityService).</para>
/// </summary>
public static class RefreshTokens
{
    /// <summary>The access token's claim that names its session.</summary>
    public const string SessionIdClaim = "sid";

    public static string NewRandomPart() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static string Format(Guid sessionId, string randomPart) => $"{sessionId}.{randomPart}";

    public static bool TryParse(string? token, out Guid id, [NotNullWhen(true)] out string? randomPart)
    {
        id = Guid.Empty;
        randomPart = null;
        if (string.IsNullOrEmpty(token)) return false;

        int dot = token.IndexOf('.');
        if (dot <= 0 || dot == token.Length - 1) return false;
        if (!Guid.TryParse(token.AsSpan(0, dot), out id)) return false;

        randomPart = token[(dot + 1)..];
        return true;
    }

    public static string Hash(string randomPart) =>
        Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(randomPart)));

    /// <summary>Whether <paramref name="randomPart"/> is the token whose hash is stored. Constant time in the
    /// stored hash's length, so the answer's timing says nothing about how much of it matched.</summary>
    public static bool Matches(string? storedHash, string randomPart)
    {
        if (string.IsNullOrEmpty(storedHash)) return false;
        return CryptographicOperations.FixedTimeEquals(
            Encoding.UTF8.GetBytes(storedHash), Encoding.UTF8.GetBytes(Hash(randomPart)));
    }

    /// <summary>Constant-time equality of two whole tokens, for the old single stored token.</summary>
    public static bool SameToken(string? stored, string presented)
    {
        if (string.IsNullOrEmpty(stored)) return false;
        return CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(stored), Encoding.UTF8.GetBytes(presented));
    }
}
