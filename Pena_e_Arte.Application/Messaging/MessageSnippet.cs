using System.Globalization;
using System.Text;

namespace Pena_e_Arte.Application.Messaging;

/// <summary>The part of a message a search result shows: the match with some text before and after it.</summary>
public static class MessageSnippet
{
    public const int MaxLength = 160;
    private const int BeforeMatch = 50;

    public static string Around(string body, string term)
    {
        if (body.Length <= MaxLength) return body;

        // -1 when the database matched by a rule this doesn't share: then the start of the message is as good as any part.
        int match = Math.Max(0, IndexOf(body, term));
        int length = MaxLength - 2; // room for "…" at both ends
        int start = Math.Clamp(match - BeforeMatch, 0, body.Length - length);
        if (start > 0)
        {
            int space = body.IndexOf(' ', start, match - start);
            if (space >= 0) start = space + 1;
            if (char.IsLowSurrogate(body[start])) start++;
        }
        int end = Math.Min(body.Length, start + length);
        if (end < body.Length && char.IsLowSurrogate(body[end])) end--;

        return (start > 0 ? "…" : "") + body[start..end] + (end < body.Length ? "…" : "");
    }

    /// <summary>Where the term starts in the text, ignoring case and accents ("koci" is in "Koçi"), or -1.</summary>
    public static int IndexOf(string text, string term)
    {
        (string folded, List<int> positions) = Fold(text);
        int index = folded.IndexOf(Fold(term).Folded, StringComparison.Ordinal);
        return index < 0 ? -1 : positions[index];
    }

    /// <summary>Lower case without accents, and for each letter its place in the original.</summary>
    private static (string Folded, List<int> Positions) Fold(string text)
    {
        StringBuilder folded = new(text.Length);
        List<int> positions = new(text.Length);
        for (int i = 0; i < text.Length; i++)
        {
            // Half of an emoji can't be normalised on its own.
            string letter = char.IsSurrogate(text[i])
                ? text[i].ToString()
                : text[i].ToString().ToLowerInvariant().Normalize(NormalizationForm.FormD);
            foreach (char c in letter)
            {
                if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
                folded.Append(c);
                positions.Add(i);
            }
        }
        return (folded.ToString(), positions);
    }
}
