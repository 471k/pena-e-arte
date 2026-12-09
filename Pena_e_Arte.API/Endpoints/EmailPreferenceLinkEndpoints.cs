using MediatR;
using Pena_e_Arte.Application.Public.EmailPreferences;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.API.Endpoints;

/// <summary>
/// OPT2 (9 Dec 2026): the signed email-preferences link and the RFC 8058 one-click unsubscribe. All three are
/// AllowAnonymous: the person clicking has no session (and often no account), and a mailbox provider calls the
/// one-click URL from its own servers. Each has its row in architecture.md's "AllowAnonymous Exceptions" table.
/// Mitigations: a signed token (HMAC-SHA256, key derived from the JWT key, 90 days) that names one client at one
/// studio and grants only that client's three email switches; tenant from the verified token; rate limited; no
/// data returned beyond the switches and the studio's name.
/// </summary>
public static class EmailPreferenceLinkEndpoints
{
    public static void MapEmailPreferenceLinkEndpoints(this IEndpointRouteBuilder app)
    {
        // The page's read. POST so the token travels in the body: it reaches the page in the URL fragment.
        app.MapPost("/api/v1/public/email-preferences/read", Read)
            .AllowAnonymous()
            .RequireRateLimiting("public-read");

        app.MapPut("/api/v1/public/email-preferences", Update)
            .AllowAnonymous()
            .RequireRateLimiting("public-write");

        // RFC 8058: the provider POSTs "List-Unsubscribe=One-Click" as a form body, which is not read. public-read's
        // larger budget, not public-write's: providers send these from a few shared IPs, and a 429 would leave a
        // reader who pressed Unsubscribe still subscribed. The call can only ever turn campaign email off.
        app.MapPost("/api/v1/public/unsubscribe/{token}", OneClickUnsubscribe)
            .AllowAnonymous()
            .RequireRateLimiting("public-read");
    }

    private static async Task<IResult> Read(EmailPreferencesLinkRequest request, ISender mediator, CancellationToken ct)
    {
        EmailPreferencesByLinkResponse result = await mediator.Send(new GetEmailPreferencesByLinkQuery(request.Token), ct);
        return Results.Ok(result);
    }

    private static async Task<IResult> Update(
        UpdateEmailPreferencesByLinkRequest request, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new UpdateEmailPreferencesByLinkCommand(
            request.Token, request.AutomaticReminderEmails, request.StudioReminderEmails, request.CampaignEmails), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> OneClickUnsubscribe(string token, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new OneClickUnsubscribeCommand(token), ct);
        return Results.Ok();
    }
}
