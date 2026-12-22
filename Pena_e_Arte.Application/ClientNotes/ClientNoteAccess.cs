using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Clients;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.ClientNotes;

/// <summary>Who reads and changes team notes: the owner and the client's own artists read them, the author changes theirs,
/// the author or the owner deletes one. Everything else is 404, like a client or a note that doesn't exist.</summary>
internal static class ClientNoteAccess
{
    public static async Task<Client> LoadClientAsync(IAppDbContext db, ICurrentUser user, Guid clientId, CancellationToken ct)
    {
        Client? client = await db.Clients.FirstOrDefaultAsync(c => c.Id == clientId, ct);
        return client is not null && await ArtistClientAccess.CanSeeAsync(db, user, clientId, ct)
            ? client
            : throw new NotFoundException(nameof(Client), clientId);
    }

    public static async Task<ClientNote> LoadNoteAsync(
        IAppDbContext db, ICurrentUser user, Guid clientId, Guid noteId, Func<ICurrentUser, ClientNote, bool> may, CancellationToken ct)
    {
        await LoadClientAsync(db, user, clientId, ct);
        ClientNote? note = await db.ClientNotes.FirstOrDefaultAsync(n => n.Id == noteId && n.ClientId == clientId, ct);
        return note is not null && may(user, note) ? note : throw new NotFoundException(nameof(ClientNote), noteId);
    }

    public static bool MayEdit(ICurrentUser user, ClientNote note) => note.AuthorUserId == user.UserId;

    public static bool MayDelete(ICurrentUser user, ClientNote note) => MayEdit(user, note) || user.Role == "owner";
}
