using System.Text.RegularExpressions;

namespace Pena_e_Arte.Application.SupportAssistant;

/// <summary>
/// The browser sends the pattern of its page ("/clients/:id"), never the real address (D14). This is the server's half of
/// that promise: a part of the path that looks like an id or a token is replaced before anything is stored or sent on, so
/// an old or a changed browser can't put one there either.
/// </summary>
public static partial class SupportPagePattern
{
    public const int MaxLength = 200;

    public static string? Clean(string? route)
    {
        if (string.IsNullOrWhiteSpace(route)) return null;
        string path = route.Split('?', '#')[0];
        return string.Join('/', path.Split('/').Select(part => LooksLikeAnId(part) ? ":id" : part));
    }

    /// <summary>Our own path names are short lower-case words: no digits, nothing over 30 characters.</summary>
    private static bool LooksLikeAnId(string part) =>
        part.Length > 0 && part[0] != ':' && (part.Length > 30 || part.Any(char.IsDigit) || !PathWord().IsMatch(part));

    [GeneratedRegex(@"^[a-z*][a-z-]*\*?$")]
    private static partial Regex PathWord();
}
