using System.Globalization;
using System.Text;

namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>
/// How the assistant compares words (Appendices C and D of the support prompt): lower case, no apostrophes, everything
/// else that isn't a letter or a digit becomes a space, one space between words, and letters without their marks (ë is e,
/// ç is c), on both sides. A phrase matches on whole words only: "page" is not "age".
/// </summary>
public static class SupportText
{
    private const string Apostrophes = "'\u2018\u2019\u201B\u02BC\u0060\u00B4\u2032";

    public static string Normalize(string text)
    {
        StringBuilder result = new(text.Length);
        foreach (char c in WholeCharacters(text).Normalize(NormalizationForm.FormKD))
        {
            UnicodeCategory category = CharUnicodeInfo.GetUnicodeCategory(c);
            // Marks (the dots of ë) and invisible format characters vanish, so they can't split a word either.
            if (category is UnicodeCategory.NonSpacingMark or UnicodeCategory.Format || Apostrophes.Contains(c)) continue;
            if (char.IsLetterOrDigit(c)) result.Append(char.ToLowerInvariant(c));
            else if (result.Length > 0 && result[^1] != ' ') result.Append(' ');
        }

        return result.ToString().TrimEnd();
    }

    /// <summary>Half an emoji (a lone surrogate) makes <see cref="string.Normalize(NormalizationForm)"/> throw.</summary>
    private static string WholeCharacters(string text) =>
        text.Any(char.IsSurrogate) ? string.Concat(text.EnumerateRunes().Select(r => r.ToString())) : text;

    public static string[] Words(string normalized) => normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);

    /// <summary>Whether <paramref name="phrase"/> stands in <paramref name="text"/> on word boundaries. Both normalized.</summary>
    public static bool Contains(string text, string phrase) =>
        phrase.Length > 0 && $" {text} ".Contains($" {phrase} ", StringComparison.Ordinal);

    /// <summary>The text without a phrase. Both normalized.</summary>
    public static string Without(string text, string phrase) =>
        phrase.Length == 0 ? text : $" {text} ".Replace($" {phrase} ", " ", StringComparison.Ordinal).Trim();
}
