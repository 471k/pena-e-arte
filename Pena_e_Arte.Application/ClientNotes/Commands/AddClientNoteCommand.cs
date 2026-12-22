using MediatR;
using Pena_e_Arte.Application.ClientNotes.Queries;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.ClientNotes.Commands;

public record AddClientNoteCommand(Guid ClientId, SaveClientNoteRequest Request) : IRequest<ClientNoteResponse>;

public class AddClientNoteHandler(IAppDbContext db, ICurrentUser user, IIdentityService identity, TimeProvider clock)
    : IRequestHandler<AddClientNoteCommand, ClientNoteResponse>
{
    public async Task<ClientNoteResponse> Handle(AddClientNoteCommand command, CancellationToken ct)
    {
        Client client = await ClientNoteAccess.LoadClientAsync(db, user, command.ClientId, ct);
        // The request has already marked the notes there were; a later one would outlive the client's data.
        if (client.ErasureRequestedAt is not null)
            throw new ConflictException("This client's data is being deleted, so you can't add a note.");

        DateTime now = clock.GetUtcNow().UtcDateTime;
        ClientNote note = new()
        {
            StudioId = client.StudioId,
            ClientId = client.Id,
            AuthorUserId = user.UserId,
            AuthorRole = user.Role,
            Body = command.Request.Body.Trim(),
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.ClientNotes.Add(note);
        await db.SaveChangesAsync(ct);
        return (await GetClientNotesHandler.MapAsync(db, identity, user, [note], ct))[0];
    }
}
