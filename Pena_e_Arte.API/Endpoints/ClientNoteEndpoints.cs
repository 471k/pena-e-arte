using MediatR;
using Pena_e_Arte.Application.ClientNotes.Commands;
using Pena_e_Arte.Application.ClientNotes.Queries;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;

namespace Pena_e_Arte.API.Endpoints;

/// <summary>Team notes about a client. The handlers narrow an artist to their own clients (ArtistClientAccess), with 404.</summary>
public static class ClientNoteEndpoints
{
    public static void MapClientNoteEndpoints(this IEndpointRouteBuilder app)
    {
        RouteGroupBuilder group = app.MapGroup("/api/v1/clients/{clientId:guid}/notes").RequireAuthorization("ArtistAndAbove");

        group.MapGet("", GetNotes);
        group.MapPost("", AddNote);
        group.MapPut("{noteId:guid}", EditNote);
        group.MapDelete("{noteId:guid}", DeleteNote);
    }

    private static async Task<IResult> GetNotes(Guid clientId, Guid? before, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new GetClientNotesQuery(clientId, before), ct));

    private static async Task<IResult> AddNote(Guid clientId, SaveClientNoteRequest request, ISender mediator, CancellationToken ct)
    {
        ClientNoteResponse note = await mediator.Send(new AddClientNoteCommand(clientId, request), ct);
        return Results.Created($"/api/v1/clients/{clientId}/notes/{note.Id}", note);
    }

    private static async Task<IResult> EditNote(
        Guid clientId, Guid noteId, SaveClientNoteRequest request, ISender mediator, CancellationToken ct) =>
        Results.Ok(await mediator.Send(new EditClientNoteCommand(clientId, noteId, request), ct));

    private static async Task<IResult> DeleteNote(Guid clientId, Guid noteId, ISender mediator, CancellationToken ct)
    {
        await mediator.Send(new DeleteClientNoteCommand(clientId, noteId), ct);
        return Results.NoContent();
    }
}
