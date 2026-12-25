using System.Globalization;
using System.Net;

namespace Pena_e_Arte.Application.Legal;

/// <summary>
/// The notice that goes out before the Privacy Policy changes (PRIVACY-NOTICE, N8): one at a time, defined here by its key.
/// A later change gets a new key and new words, so everyone is told again. The words are Marketing's and Legal's: nothing is
/// added to them, no greeting, no button and no footer.
/// </summary>
public static class PolicyNotices
{
    /// <summary>The one notice there is now: Meta's ad cookies.</summary>
    public const string Key = "privacy-meta-2027-01";

    private const string DateMark = "{date}";

    private const string SubjectText = "Our Privacy Policy changes on {date}";

    private static readonly string[] EmailParagraphs =
    [
        "On {date} we’re updating the TattooOS Privacy Policy.",
        "What changes: we’ll ask visitors whether we may use Meta’s cookies to see if our ads bring studios to TattooOS. " +
        "They stay off unless you allow them, and you can change your choice at any time under Cookie settings.",
        "If you allow them, Meta receives details of visits to our pages for studios, such as the page address, IP address " +
        "and browser details. We do not send Meta your name, email or phone number.",
        "You don’t need to do anything. Questions? Write to support@tattooos.co.",
    ];

    private const string InAppText =
        "Our Privacy Policy changes on {date}. We’ll ask before using Meta’s ad cookies, and they stay off unless you allow them.";

    public static string Subject(DateOnly effectiveDate) => WithDate(SubjectText, effectiveDate);

    /// <summary>The bar at the top of the app.</summary>
    public static string InApp(DateOnly effectiveDate) => WithDate(InAppText, effectiveDate);

    /// <summary>The email. Its plain-text part is made from this, as for every email.</summary>
    public static string EmailHtml(DateOnly effectiveDate)
    {
        IEnumerable<string> paragraphs = EmailParagraphs
            .Select(text => $"  <p>{WebUtility.HtmlEncode(WithDate(text, effectiveDate))}</p>");
        return $"""
            <!DOCTYPE html>
            <html>
            <body style="font-family:sans-serif;color:#222;max-width:600px;margin:auto">
            {string.Join('\n', paragraphs)}
            </body>
            </html>
            """;
    }

    private static string WithDate(string text, DateOnly date) =>
        text.Replace(DateMark, date.ToString("d MMMM yyyy", CultureInfo.InvariantCulture), StringComparison.Ordinal);
}
