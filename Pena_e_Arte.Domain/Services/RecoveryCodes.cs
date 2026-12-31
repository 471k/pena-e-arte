using System.Security.Cryptography;
using System.Text;

namespace Pena_e_Arte.Domain.Services;

/// <summary>
/// The codes that replace the authenticator app when a phone is gone. Shown once; the server keeps a hash of each.
/// <para>Sixteen characters out of 32 are 80 random bits. That is why a plain SHA-256 is enough: nobody can try them all,
/// so there is nothing for a slow hash to slow down.</para>
/// </summary>
public static class RecoveryCodes
{
    public const int Length = 16;
    private const int GroupLength = 4;

    // Without I, L, O and U: they are read as 1, 1, 0 and V.
    private const string Alphabet = "0123456789ABCDEFGHJKMNPQRSTVWXYZ";

    /// <summary>A set of new codes, as people read them: "4F7K-9QXM-2B6T-HW3Z".</summary>
    public static IReadOnlyList<string> New(int count)
    {
        HashSet<string> codes = [];
        while (codes.Count < count)
            codes.Add(string.Join('-', RandomNumberGenerator.GetString(Alphabet, Length).Chunk(GroupLength).Select(g => new string(g))));
        return [.. codes];
    }

    /// <summary>What was typed, without spaces and dashes, in capitals, and with the letters that were read for digits.</summary>
    public static string Tidy(string code) =>
        string.Concat(code.Where(char.IsAsciiLetterOrDigit)).ToUpperInvariant()
            .Replace('O', '0').Replace('I', '1').Replace('L', '1');

    /// <summary>What is stored. The account is part of it, so one code never means anything for another account. In hex,
    /// because the database compares text without telling capitals from small letters.</summary>
    public static string Hash(Guid userId, string code) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{userId:N}\n{Tidy(code)}")));
}
