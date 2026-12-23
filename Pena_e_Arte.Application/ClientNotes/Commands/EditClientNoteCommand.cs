using MediatR;
using Pena_e_Arte.Application.ClientNotes.Queries;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.ClientNotes.Commands;

public record EditClientNoteCommand(Guid ClientId, Guid NoteId, SaveClientNoteRequest Request) : IRequest<ClientNoteResponse>;

public class EditClientNoteHandler(IAppDbContext db, ICurrentUser user, IIdentityService identity, TimeProvider clock)
    : IRequestHandler<EditClientNoteCommand, ClientNoteResponse>
{
    public async Task<ClientNoteResponse> Handle(EditClientNoteCommand command, CancellationToken ct)
    {
        ClientNote note = await ClientNoteAccess.LoadNoteAsync(
            db, user, command.ClientId, command.NoteId, ClientNoteAccess.MayEdit, ct);
        string body = command.Request.Body.Trim();
        if (body != note.Body)
        {
            DateTime now = clock.GetUtcNow().UtcDateTime;
            note.Body = body;
            note.EditedAt = now;
            note.UpdatedAt = now;
            await db.SaveChangesAsync(ct);
        }
        return (await GetClientNotesHandler.MapAsync(db, identity, user, [note], ct))[0];
    }
}
