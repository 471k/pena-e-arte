using System.Buffers.Binary;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Pena_e_Arte.Domain.Services;

/// <summary>
/// The six-digit codes of an authenticator app (RFC 6238: SHA-1, 30 seconds, the only variant every app knows).
/// <para>Identity's own provider answers yes or no only. To refuse a code that was used before we have to know which
/// 30 seconds it belongs to, so the check is here, with Identity's window: two steps to either side.</para>
/// </summary>
public static class Totp
{
    public const int StepSeconds = 30;
    public const int Digits = 6;

    /// <summary>The same as Identity's AuthenticatorTokenProvider. Never widen it.</summary>
    public const int StepsToEitherSide = 2;

    private const string Base32Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>160 random bits, as RFC 4226 recommends.</summary>
    public static byte[] NewKey() => RandomNumberGenerator.GetBytes(20);

    public static long StepAt(DateTimeOffset now) => now.ToUnixTimeSeconds() / StepSeconds;

    public static string CodeAt(ReadOnlySpan<byte> key, long step)
    {
        Span<byte> counter = stackalloc byte[sizeof(long)];
        BinaryPrimitives.WriteInt64BigEndian(counter, step);
        Span<byte> hash = stackalloc byte[HMACSHA1.HashSizeInBytes];
        HMACSHA1.HashData(key, counter, hash);

        int offset = hash[^1] & 0x0F;
        int number = BinaryPrimitives.ReadInt32BigEndian(hash.Slice(offset, sizeof(int))) & int.MaxValue;
        return (number % 1_000_000).ToString("D6", CultureInfo.InvariantCulture);
    }

    /// <summary>The newest step this code belongs to, or null when it is none of those near <paramref name="now"/>. Every
    /// step is compared, so the time it takes says nothing about how close a guess was.</summary>
    public static long? MatchingStep(ReadOnlySpan<byte> key, string code, DateTimeOffset now)
    {
        byte[] typed = Encoding.UTF8.GetBytes(code);
        long current = StepAt(now);
        long? match = null;
        for (long step = current - StepsToEitherSide; step <= current + StepsToEitherSide; step++)
        {
            if (CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(CodeAt(key, step)), typed))
                match = step;
        }
        return match;
    }

    /// <summary>The key as an app reads it: base32 without padding.</summary>
    public static string Base32(ReadOnlySpan<byte> key)
    {
        StringBuilder text = new((key.Length * 8 + 4) / 5);
        int buffer = 0;
        int bits = 0;
        foreach (byte next in key)
        {
            buffer = (buffer << 8) | next;
            bits += 8;
            while (bits >= 5)
            {
                bits -= 5;
                text.Append(Base32Alphabet[(buffer >> bits) & 31]);
            }
            buffer &= (1 << bits) - 1;
        }
        if (bits > 0) text.Append(Base32Alphabet[(buffer << (5 - bits)) & 31]);
        return text.ToString();
    }

    /// <summary>What the QR code holds. It carries the key: never log it, never put it in an address of ours.</summary>
    public static string AppAddress(string issuer, string account, ReadOnlySpan<byte> key) =>
        $"otpauth://totp/{Uri.EscapeDataString(issuer)}:{Uri.EscapeDataString(account)}"
        + $"?secret={Base32(key)}&issuer={Uri.EscapeDataString(issuer)}&digits={Digits}&period={StepSeconds}";

    /// <summary>People type a code as they read it: "123 456".</summary>
    public static string Tidy(string code) => string.Concat(code.Where(c => !char.IsWhiteSpace(c) && c != '-'));
}
