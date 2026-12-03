using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// Checks POK's webhook signature: header <c>X-RPay-Signature: t=&lt;unix seconds&gt;,v1=&lt;hex&gt;</c>, where v1 is
/// HMAC-SHA256 of <c>"&lt;t&gt;.&lt;raw body&gt;"</c> keyed with the secret (POK docs 25 Nov 2026, Subscriptions and
/// order events alike). Computed over the exact bytes received, never a re-serialised body. More than one v1
/// may be present (order events during a secret rotation); any match is accepted. A timestamp more than five
/// minutes from our clock is refused, as POK's own example does, so a captured request can't be replayed later.
/// </summary>
public static class PokWebhookSignature
{
    public static readonly TimeSpan Tolerance = TimeSpan.FromMinutes(5);

    public static bool IsValid(ReadOnlySpan<byte> rawBody, string? signatureHeader, string secret, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(signatureHeader) || string.IsNullOrEmpty(secret))
            return false;

        string? timestamp = null;
        List<string> provided = [];
        foreach (string part in signatureHeader.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            int eq = part.IndexOf('=');
            if (eq <= 0)
                continue;
            string key = part[..eq];
            string value = part[(eq + 1)..];
            if (key == "t")
                timestamp = value;
            else if (key == "v1")
                provided.Add(value);
        }

        if (timestamp is null || provided.Count == 0
            || !long.TryParse(timestamp, NumberStyles.None, CultureInfo.InvariantCulture, out long unixSeconds))
            return false;

        if ((now - DateTimeOffset.FromUnixTimeSeconds(unixSeconds)).Duration() > Tolerance)
            return false;

        byte[] prefix = Encoding.ASCII.GetBytes(timestamp + ".");
        byte[] message = new byte[prefix.Length + rawBody.Length];
        prefix.CopyTo(message, 0);
        rawBody.CopyTo(message.AsSpan(prefix.Length));

        byte[] expected = Encoding.ASCII.GetBytes(
            Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), message)));

        foreach (string candidate in provided)
        {
            byte[] candidateBytes = Encoding.ASCII.GetBytes(candidate.ToLowerInvariant());
            if (CryptographicOperations.FixedTimeEquals(candidateBytes, expected))
                return true;
        }
        return false;
    }
}
