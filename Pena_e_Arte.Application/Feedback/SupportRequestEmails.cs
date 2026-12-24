using System.Net;
using Pena_e_Arte.Domain.Constants;

namespace Pena_e_Arte.Application.Feedback;

public sealed record SupportRequestEmail(string Subject, string Body);

/// <summary>
/// The emails about a support request. They carry the reference, the sender's role and the studio, and a link: never the
/// title, a message's text or a person's name, because a support request can hold anything and email is not private.
/// Values put into the HTML are encoded.
/// </summary>
// TODO(marketing): the final words of all three.
public static class SupportRequestEmails
{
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

    /// <summary>To the requester: the TattooOS team answered.</summary>
    public static SupportRequestEmail ReplyToRequester(Guid requestId, string baseUrl)
    {
        string subject = $"You have a reply to your support request {SupportReference.For(requestId)}";
        return new SupportRequestEmail(
            subject,
            Wrap(subject, "To read it and write back, sign in, open Help and choose \u201CContact Support\u201D.",
                baseUrl, "Open TattooOS"));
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
