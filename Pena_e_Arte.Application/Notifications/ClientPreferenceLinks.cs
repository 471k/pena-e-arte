namespace Pena_e_Arte.Application.Notifications;

/// <summary>
/// OPT2 (9 Dec 2026): the two URLs built from a client preference token (<c>IClientPreferenceLinkTokens</c>). Both
/// are on the app's public host (<c>App:BaseUrl</c>), whose nginx also serves <c>/api/</c>.
/// </summary>
public static class ClientPreferenceLinks
{
    /// <summary>
    /// The public email-preferences page. The token is in the URL fragment, which browsers never send to a server,
    /// and the page posts it in a request body (the waitlist claim page's pattern), so no access log holds it.
    /// </summary>
    public static string PageUrl(string baseUrl, string token) =>
        $"{baseUrl.TrimEnd('/')}/email-preferences#t={Uri.EscapeDataString(token)}";

    /// <summary>
    /// The RFC 8058 one-click target named in a campaign email's <c>List-Unsubscribe</c> header. Mailbox providers
    /// POST to it from their own servers, so the token has to be in the URL itself.
    /// </summary>
    public static string OneClickUnsubscribeUrl(string baseUrl, string token) =>
        $"{baseUrl.TrimEnd('/')}/api/v1/public/unsubscribe/{Uri.EscapeDataString(token)}";

    /// <summary>
    /// OPT3 (10 Dec 2026): the visible "Unsubscribe from marketing emails" link in a campaign email's footer. It is
    /// the <c>/unsubscribe</c> page (<c>UnsubscribePage</c>, which posts to <c>/api/v1/marketing/unsubscribe</c>) with
    /// the older <c>IMarketingOptOutSigner</c> token, which never expires; the page that serves it today. Built on
    /// <c>App:BaseUrl</c> so staging emails link to staging (it was hard-coded to https://tattooos.co). The token is
    /// standard Base64 and can hold <c>+</c>, <c>/</c> and <c>=</c>: escaped here, because an unescaped <c>+</c> in a
    /// query string reads back as a space and the link then failed as "invalid".
    /// </summary>
    public static string UnsubscribePageUrl(string baseUrl, string marketingOptOutToken) =>
        $"{baseUrl.TrimEnd('/')}/unsubscribe?token={Uri.EscapeDataString(marketingOptOutToken)}";
}
