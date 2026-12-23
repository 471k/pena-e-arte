using MediatR;
using Pena_e_Arte.Application.Messaging.Commands;
using Pena_e_Arte.Application.Messaging.Queries;
using Pena_e_Arte.Contracts.Requests;

namespace Pena_e_Arte.API.Endpoints;

public static class MessagingEndpoints
{
    public static void MapMessagingEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/conversations")
            .RequireAuthorization("ClientAndAbove");

        group.MapGet("", GetConversations);
        group.MapGet("contacts", GetContacts);
        group.MapGet("unread-count", GetUnreadCount);
        group.MapGet("settings", GetSettings);
        group.MapPost("", CreateConversation);
        group.MapPost("search", SearchMessages);
        group.MapGet("{id:guid}/messages", GetMessages);
        group.MapPost("{id:guid}/messages", SendMessage);
        group.MapPost("{id:guid}/photos/upload-url", GetPhotoUploadUrl);
        group.MapPost("{id:guid}/read", MarkRead);
        group.MapPost("{id:guid}/unread", MarkUnread);
        group.MapPost("{id:guid}/close", Close).RequireAuthorization("ArtistAndAbove");
        group.MapPost("{id:guid}/reopen", Reopen).RequireAuthorization("ArtistAndAbove");
        group.MapGet("{id:guid}/client", GetClient).RequireAuthorization("ArtistAndAbove");
    }

    private static async Task<IResult> GetConversations(ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetConversationsQuery(), ct));

    private static async Task<IResult> GetContacts(ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetConversationContactsQuery(), ct));

    private static async Task<IResult> GetClient(Guid id, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetConversationClientQuery(id), ct));

    private static async Task<IResult> GetSettings(ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetConversationSettingsQuery(), ct));

    // Stores nothing, so 200: it answers with an address to upload to.
    private static async Task<IResult> GetPhotoUploadUrl(
        Guid id, PresignMessagePhotoRequest request, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetMessagePhotoUploadUrlQuery(id, request), ct));

    private static async Task<IResult> GetUnreadCount(ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetUnreadMessageCountQuery(), ct));

    // Deliberate deviation from the "201 for a creating POST" convention (conventions.md):
    // this is a get-or-create endpoint — the caller (a "message this person" button) never
    // knows in advance whether a thread already exists, so it always returns 200 whether it
    // found an existing conversation or created a new one. See messaging Decision 9.
    private static async Task<IResult> CreateConversation(
        CreateConversationRequest request, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new CreateConversationCommand(request), ct));

    private static async Task<IResult> GetMessages(
        Guid id, ISender mediator, CancellationToken ct, Guid? before = null, int take = 30) =>
        Results.Ok(await mediator.Send(new GetConversationMessagesQuery(id, before, take), ct));

    private static async Task<IResult> SendMessage(
        Guid id, SendChatMessageRequest request, ISender mediator, CancellationToken ct) =>
        Results.Created($"/api/v1/conversations/{id}/messages",
            await mediator.Send(new SendChatMessageCommand(id, request), ct));

    // A POST that changes nothing: web servers write addresses to their logs, and what someone looks for in their
    // messages must not end up there.
    private static async Task<IResult> SearchMessages(
        SearchMessagesRequest request, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new SearchMessagesQuery(request), ct));

    private static async Task<IResult> MarkRead(Guid id, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new MarkConversationReadCommand(id), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> MarkUnread(Guid id, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new MarkConversationUnreadCommand(id), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Close(Guid id, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new CloseConversationCommand(id), ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Reopen(Guid id, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new ReopenConversationCommand(id), ct);
        return Results.NoContent();
    }
}
