using System.Text.RegularExpressions;

namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>
/// A question as the figures page may show it: email addresses, links, account names (@someone) and numbers of five digits or
/// more, phone numbers with their spaces included, are taken out, and a long text is cut. A name written in words stays in:
/// nothing here can tell one from other words.
/// </summary>
public static partial class SupportQuestionMask
{
    public const int MaxLength = 200;

    /// <summary>How much of a text is looked at: far more than is shown, and short enough that no pattern is ever slow.</summary>
    private const int MaxRead = 600;

    public static string Apply(string text)
    {
        // Up to a space, so half an address at the end can't pass as an ordinary word.
        if (text.Length > MaxRead) text = text[..Math.Max(0, text.LastIndexOf(' ', MaxRead))];
        string masked = Emails().Replace(text, "[email]");
        masked = Links().Replace(masked, "[link]");
        masked = Accounts().Replace(masked, "[account]");
        masked = Numbers().Replace(masked, "[number]");
        masked = Spaces().Replace(masked, " ").Trim();
        if (masked.Length <= MaxLength) return masked;
        // Never half of a character that takes two places, such as an emoji.
        int end = char.IsHighSurrogate(masked[MaxLength - 2]) ? MaxLength - 2 : MaxLength - 1;
        return masked[..end].TrimEnd() + "…";
    }

    [GeneratedRegex(@"[^\s@<>()\[\]]+@[^\s@<>()\[\]]+\.\p{L}{2,}", RegexOptions.None, matchTimeoutMilliseconds: 200)]
    private static partial Regex Emails();

    // With or without https in front: "studio.example/reset?token=…" is one too.
    [GeneratedRegex(@"(?:https?://|www\.)\S+|\b[\p{L}\d-]+(?:\.[\p{L}\d-]+)*\.\p{L}{2,}/\S*", RegexOptions.IgnoreCase, matchTimeoutMilliseconds: 200)]
    private static partial Regex Links();

    [GeneratedRegex(@"(?<!\S)@[\p{L}\d_.]+", RegexOptions.None, matchTimeoutMilliseconds: 200)]
    private static partial Regex Accounts();

    // Five digits or more, with the signs people write between them. "2 sessions of 3 hours" has words between and stays.
    [GeneratedRegex(@"\+?\d(?:[\s().\-/]{0,3}\d){4,}", RegexOptions.None, matchTimeoutMilliseconds: 200)]
    private static partial Regex Numbers();

    [GeneratedRegex(@"\s+", RegexOptions.None, matchTimeoutMilliseconds: 200)]
    private static partial Regex Spaces();
}
