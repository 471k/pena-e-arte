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
    /// <summary>The one notice there is now: support requests and Meta's ad cookies, told together (SUPPORT-REQUEST-POLICY).
    /// Two notices within weeks would teach people to stop reading them.</summary>
    public const string Key = "privacy-2027-01"; // gitleaks:allow (the name of a notice)

    private const string DateMark = "{date}";

    private const string SubjectText = "Our Privacy Policy changes on {date}";

    /// <param name="Topic">Bold at the start of the paragraph; null for none.</param>
    private sealed record Paragraph(string Text, string? Topic = null);

    private static readonly Paragraph[] EmailParagraphs =
    [
        new("On {date} we’re updating the TattooOS Privacy Policy. Two things are new."),
        new("The policy now says what happens to the messages and pictures you send from Help. If you write to your studio, " +
            "the studio’s owner reads it. If you write to us, our team does. We keep a request for 24 months after it’s closed, " +
            "and its pictures for 12.", "Support requests."),
        new("We’ll ask visitors whether we may use Meta’s cookies to see if our ads bring studios to TattooOS. They stay off " +
            "unless you allow them, and you can change your choice at any time under Cookie settings.", "Meta’s cookies."),
        new("If you allow them, Meta receives details of visits to our pages for studios, such as the page address, IP address " +
            "and browser details. We do not send Meta your name, email or phone number."),
        new("You don’t need to do anything. Questions? Write to support@tattooos.co."),
    ];

    private const string InAppText =
        "Our Privacy Policy changes on {date}. It now covers support requests and their pictures. We’ll also ask before using " +
        "Meta’s ad cookies, and they stay off unless you allow them.";

    public static string Subject(DateOnly effectiveDate) => WithDate(SubjectText, effectiveDate);

    /// <summary>The bar at the top of the app.</summary>
    public static string InApp(DateOnly effectiveDate) => WithDate(InAppText, effectiveDate);

    /// <summary>The email. Its plain-text part is made from this, as for every email.</summary>
    public static string EmailHtml(DateOnly effectiveDate)
    {
        IEnumerable<string> paragraphs = EmailParagraphs.Select(p =>
            $"  <p>{(p.Topic is null ? "" : $"<strong>{WebUtility.HtmlEncode(p.Topic)}</strong> ")}{WebUtility.HtmlEncode(WithDate(p.Text, effectiveDate))}</p>");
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
