using MediatR;
using Pena_e_Arte.Application.SupportAssistant;
using Pena_e_Arte.Application.SupportAssistant.Commands;
using Pena_e_Arte.Application.SupportAssistant.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.API.Endpoints;

/// <summary>
/// The assistant. Everything but the two <c>config</c> routes answers 404 while it is switched off, for signed-in people and
/// for visitors separately. The visitor's routes are anonymous on purpose (architecture.md, "AllowAnonymous Exceptions"):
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

        RouteGroupBuilder visitor = app.MapGroup("/api/v1/support/guest").AllowAnonymous();
        visitor.MapGet("/config", GetGuestConfig).RequireRateLimiting("public-read");
        visitor.MapPost("/conversations", StartGuestConversation).RequireRateLimiting("support-guest");
        visitor.MapPost("/conversations/{id:guid}/messages", SendGuestMessage).RequireRateLimiting("support-guest");
        visitor.MapPost("/messages/{id:guid}/feedback", RateGuestMessage).RequireRateLimiting("support-guest");
    }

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
        Results.Ok(await mediator.Send(new SendSupportMessageCommand(id, request.Text, request.Route, null), ct));

    private static async Task<IResult> SendGuestMessage(
        Guid id, SendSupportMessageRequest request, HttpContext http, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new SendSupportMessageCommand(id, request.Text, request.Route, Visitor(http)), ct));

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
