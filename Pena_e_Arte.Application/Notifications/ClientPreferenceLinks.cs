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
}
