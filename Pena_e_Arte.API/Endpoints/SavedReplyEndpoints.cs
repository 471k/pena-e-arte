using MediatR;
using Pena_e_Arte.Application.SavedReplies.Commands;
using Pena_e_Arte.Application.SavedReplies.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.API.Endpoints;

public static class SavedReplyEndpoints
{
    public static void MapSavedReplyEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/saved-replies").RequireAuthorization("ArtistAndAbove");

        group.MapGet("", GetSavedReplies);
        group.MapPost("", CreateSavedReply);
        group.MapPut("{id:guid}", UpdateSavedReply);
        group.MapDelete("{id:guid}", DeleteSavedReply);
    }

    private static async Task<IResult> GetSavedReplies(ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetSavedRepliesQuery(), ct));

    private static async Task<IResult> CreateSavedReply(SaveReplyRequest request, ISender mediator, CancellationToken ct)
    {
        SavedReplyResponse reply = await mediator.Send(new CreateSavedReplyCommand(request), ct);
        return Results.Created($"/api/v1/saved-replies/{reply.Id}", reply);
    }

    private static async Task<IResult> UpdateSavedReply(Guid id, SaveReplyRequest request, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new UpdateSavedReplyCommand(id, request), ct));

    private static async Task<IResult> DeleteSavedReply(Guid id, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new DeleteSavedReplyCommand(id), ct);
        return Results.NoContent();
    }
}
