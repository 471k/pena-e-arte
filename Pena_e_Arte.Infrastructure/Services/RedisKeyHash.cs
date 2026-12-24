using System.Security.Cryptography;
using System.Text;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>An email as part of a Redis key: a hash, so that no key says whose it is. Case doesn't matter, as for sign-in.</summary>
internal static class RedisKeyHash
{
    public static string Of(string purpose, string email, string? also = null) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{purpose}\n{email.ToUpperInvariant()}\n{also}")));
}
