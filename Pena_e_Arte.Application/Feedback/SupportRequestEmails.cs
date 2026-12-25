using System.Net;
using Pena_e_Arte.Domain.Constants;

namespace Pena_e_Arte.Application.Feedback;

public sealed record SupportRequestEmail(string Subject, string Body);

/// <summary>
/// The emails about a support request. They carry the reference, the sender's role and the studio, and a link: never the
/// title, a message's text or a person's name, because a support request can hold anything and email is not private.
/// One exception: a visitor has no account to read the answer in, so <see cref="ReplyToVisitor"/> carries the answer itself.
/// Values put into the HTML are encoded.
/// </summary>
// TODO(marketing): the final words of all six.
public static class SupportRequestEmails
{
    /// <summary>Where a studio's owner reads the requests sent to the studio (17.2).</summary>
    public const string StudioRequestsPath = "/support-requests";

    /// <summary>To the TattooOS team: someone wrote.</summary>
    public static SupportRequestEmail NewRequest(Guid requestId, string submitterRole, string studioName, string baseUrl)
    {
        string reference = SupportReference.For(requestId);
        return new SupportRequestEmail(
            $"New support request {reference}",
            Wrap($"New support request {reference}", $"From: {Encode(submitterRole)}, {Encode(studioName)}.",
                $"{baseUrl}/platform/feedback", "Open the feedback inbox"));
    }

    /// <summary>To the TattooOS team: the requester wrote back.</summary>
    public static SupportRequestEmail ReplyToTeam(Guid requestId, string submitterRole, string studioName, string baseUrl)
    {
        string reference = SupportReference.For(requestId);
        return new SupportRequestEmail(
            $"New reply on support request {reference}",
            Wrap($"New reply on support request {reference}", $"From: {Encode(submitterRole)}, {Encode(studioName)}.",
                $"{baseUrl}/platform/feedback", "Open the feedback inbox"));
    }

    /// <summary>To a studio's owner: someone of their studio, or a client, wrote to the studio.</summary>
    public static SupportRequestEmail NewRequestForOwner(Guid requestId, string submitterRole, string studioName, string baseUrl)
    {
        string subject = $"New support request {SupportReference.For(requestId)} for {studioName}";
        return new SupportRequestEmail(
            subject, Wrap(subject, $"From: {Encode(submitterRole)}.", baseUrl + StudioRequestsPath, "Open your support requests"));
    }

    /// <summary>To a studio's owner: the requester wrote back.</summary>
    public static SupportRequestEmail ReplyToOwner(Guid requestId, string submitterRole, string baseUrl)
    {
        string subject = $"New reply on support request {SupportReference.For(requestId)}";
        return new SupportRequestEmail(
            subject, Wrap(subject, $"From: {Encode(submitterRole)}.", baseUrl + StudioRequestsPath, "Open your support requests"));
    }

    /// <summary>To a visitor: the answer itself. They can't answer this email (no-reply), so it says how.</summary>
    public static SupportRequestEmail ReplyToVisitor(Guid requestId, string answer, string baseUrl)
    {
        string reference = SupportReference.For(requestId);
        string text = Encode(answer).ReplaceLineEndings("<br>");
        return new SupportRequestEmail(
            $"An answer to your request {reference}",
            Wrap($"An answer to your request {reference}",
                $"{text}</p><p>To answer, write to us again and mention this number: {reference}.",
                $"{baseUrl}/contact", "Write to us"));
    }

    /// <summary>To the requester: someone answered.</summary>
    public static SupportRequestEmail ReplyToRequester(Guid requestId, string baseUrl)
    {
        string subject = $"You have a reply to your support request {SupportReference.For(requestId)}";
        return new SupportRequestEmail(
            subject,
            Wrap(subject, "To read it and write back, sign in and open your request.", $"{baseUrl}/?chat=request", "Open your request"));
    }

    private static string Wrap(string heading, string text, string url, string linkText) =>
        $"""
        <!DOCTYPE html>
        <html>
        <body style="font-family:sans-serif;color:#222;max-width:600px;margin:auto">
          <h2 style="color:#1a1a1a">{Encode(heading)}</h2>
          <p>{text}</p>
          <p><a href="{Encode(url)}">{linkText}</a></p>
        </body>
        </html>
        """;

    private static string Encode(string value) => WebUtility.HtmlEncode(value);
}
