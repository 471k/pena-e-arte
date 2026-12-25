using MediatR;
using Pena_e_Arte.Application.Feedback.Commands;
using Pena_e_Arte.Application.Feedback.Queries;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Application.SupportAssistant.Commands;
using Pena_e_Arte.Application.SupportAssistant.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.API.Endpoints;

/// <summary>
/// The assistant, and the way to a person. The assistant's routes answer 404 while it is switched off, for signed-in people and
/// for visitors separately; <c>config</c> and the signed-in <c>requests</c> always answer, a visitor's <c>requests</c> while
/// visitors' support is on. The visitor's routes are anonymous on purpose (architecture.md, "AllowAnonymous Exceptions"):
/// they reach only the chat whose session token they carry.
/// </summary>
public static class SupportAssistantEndpoints
{
    /// <summary>A visitor's token travels in a header, never in the address, where a log would keep it.</summary>
    public const string SessionHeader = "X-Support-Session";

    public static void MapSupportAssistantEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder signedIn = app.MapGroup("/api/v1/support").RequireAuthorization("ClientAndAbove");
        signedIn.MapGet("/config", GetConfig);
        signedIn.MapPost("/conversations", StartConversation).RequireRateLimiting("support-message");
        signedIn.MapPost("/conversations/{id:guid}/messages", SendMessage).RequireRateLimiting("support-message");
        signedIn.MapPost("/messages/{id:guid}/feedback", RateMessage).RequireRateLimiting("support-message");

        // A picture for a chat or a request: there while pictures are on, whether the assistant is or not (17.3).
        signedIn.MapPost("/screenshots/presign", PresignScreenshot).RequireRateLimiting("support-picture");

        // A person answers these, so they are there whether the assistant is on or off (SUPPORT-ASSISTANT 17.1).
        signedIn.MapPost("/requests", SendRequest).RequireRateLimiting("support-write");
        signedIn.MapPost("/requests/{id:guid}/read", MarkRequestRead);
        signedIn.MapGet("/requests/new-answers", GetNewAnswers);

        // The owner's page: requests sent to their studio. Under /support, so a studio with a billing problem reaches it too.
        RouteGroupBuilder owner = app.MapGroup("/api/v1/support/studio-requests").RequireAuthorization("OwnerOnly");
        owner.MapGet("", GetStudioRequests);
        owner.MapPatch("/{id:guid}/status", UpdateStudioRequestStatus);

        app.MapGet("/api/v1/platform/support-figures", GetFigures).RequireAuthorization("AdminOnly");

        RouteGroupBuilder visitor = app.MapGroup("/api/v1/support/guest").AllowAnonymous();
        visitor.MapGet("/config", GetGuestConfig).RequireRateLimiting("public-read");
        visitor.MapPost("/conversations", StartGuestConversation).RequireRateLimiting("support-guest");
        visitor.MapPost("/conversations/{id:guid}/messages", SendGuestMessage).RequireRateLimiting("support-guest");
        visitor.MapPost("/messages/{id:guid}/feedback", RateGuestMessage).RequireRateLimiting("support-guest");
        visitor.MapPost("/screenshots/presign", PresignGuestScreenshot).RequireRateLimiting("support-guest-picture");
        visitor.MapPost("/requests", SendGuestRequest).RequireRateLimiting("support-guest-write");
    }

    private static async Task<IResult> GetStudioRequests(
        ISender mediator, CancellationToken ct, string? status = null, DateOnly? from = null, DateOnly? to = null,
        int page = 1, int pageSize = GetStudioSupportRequestsQuery.DefaultPageSize) =>
        Results.Ok(await mediator.Send(new GetStudioSupportRequestsQuery(status, from, to, page, pageSize), ct));

    private static async Task<IResult> UpdateStudioRequestStatus(
        Guid id, UpdateStudioSupportRequestStatusRequest request, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new UpdateStudioSupportRequestStatusCommand(id, request.Status), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetFigures(ISender mediator, CancellationToken ct, int days = 7) =>
        Results.Ok(await mediator.Send(new GetSupportFiguresQuery(days), ct));

    private static async Task<IResult> SendRequest(SendSupportRequestRequest request, ISender mediator, CancellationToken ct) =>
        Results.Created((string?)null, await mediator.Send(new SendSupportRequestCommand(
            request.Text, request.Category, request.Reader, request.AboutStudioOwner, request.StudioId, request.ConversationId,
            request.ScreenshotIds), ct));

    private static async Task<IResult> SendGuestRequest(
        SendGuestSupportRequestRequest request, HttpContext http, ISender mediator, CancellationToken ct) =>
        Results.Created((string?)null, await mediator.Send(new SendGuestSupportRequestCommand(
            request.Text, request.Email, request.Consent, request.ConversationId, Visitor(http), request.ScreenshotIds), ct));

    private static async Task<IResult> PresignScreenshot(PresignSupportScreenshotRequest request, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new PresignSupportScreenshotCommand(request, null), ct));

    private static async Task<IResult> PresignGuestScreenshot(
        PresignSupportScreenshotRequest request, HttpContext http, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new PresignSupportScreenshotCommand(request, Visitor(http)), ct));

    private static async Task<IResult> MarkRequestRead(Guid id, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new MarkSupportRequestReadCommand(id), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> GetNewAnswers(ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetNewSupportAnswersQuery(), ct));

    private static async Task<IResult> GetConfig(ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetSupportConfigQuery(IsGuest: false), ct));

    private static async Task<IResult> GetGuestConfig(ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetSupportConfigQuery(IsGuest: true), ct));

    private static Task<IResult> StartConversation(ISender mediator, CancellationToken ct) => StartAsync(null, mediator, ct);

    private static Task<IResult> StartGuestConversation(HttpContext http, ISender mediator, CancellationToken ct) =>
        StartAsync(Visitor(http), mediator, ct);

    private static async Task<IResult> StartAsync(SupportGuest? guest, ISender mediator, CancellationToken ct)
    {
        SupportConversationResponse chat = await mediator.Send(new StartSupportConversationCommand(guest), ct);
        return Results.Created((string?)null, chat);
    }

    private static async Task<IResult> SendMessage(Guid id, SendSupportMessageRequest request, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new SendSupportMessageCommand(id, request.Text, request.Route, null, request.ScreenshotId), ct));

    private static async Task<IResult> SendGuestMessage(
        Guid id, SendSupportMessageRequest request, HttpContext http, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new SendSupportMessageCommand(id, request.Text, request.Route, Visitor(http), request.ScreenshotId), ct));

    private static async Task<IResult> RateMessage(Guid id, RateSupportMessageRequest request, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new RateSupportMessageCommand(id, request.Helpful, null), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> RateGuestMessage(
        Guid id, RateSupportMessageRequest request, HttpContext http, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new RateSupportMessageCommand(id, request.Helpful, Visitor(http)), ct);
        return Results.NoContent();
    }

    private static SupportGuest Visitor(HttpContext http) =>
        new(http.Request.Headers[SessionHeader].ToString(), http.Connection.RemoteIpAddress?.ToString());
}
