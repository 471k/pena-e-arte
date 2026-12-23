using MediatR;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.ClientNotes.Commands;

/// <summary>Audited with the client's id and the note's id, never its text or its author's name.</summary>
public record DeleteClientNoteCommand(Guid ClientId, Guid NoteId) : IRequest, IAuditableCommand
{
    public string AuditAction => AuditActions.ClientNoteDeleted;
    public string AuditTargetType => AuditTargetTypes.Client;
    public Guid AuditTargetId => ClientId;
}

public class DeleteClientNoteHandler(IAppDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<DeleteClientNoteCommand>
{
    public async Task Handle(DeleteClientNoteCommand command, CancellationToken ct)
    {
        ClientNote note = await ClientNoteAccess.LoadNoteAsync(
            db, user, command.ClientId, command.NoteId, ClientNoteAccess.MayDelete, ct);
        note.DeletedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }
}
