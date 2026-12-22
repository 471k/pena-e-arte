using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Messaging.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.ClientNotes.Queries;

/// <summary>A page of a client's team notes, newest first; the next one starts <paramref name="Before"/> the last note seen.</summary>
public record GetClientNotesQuery(Guid ClientId, Guid? Before) : IRequest<List<ClientNoteResponse>>;

public class GetClientNotesHandler(IAppDbContext db, ICurrentUser user, IIdentityService identity)
    : IRequestHandler<GetClientNotesQuery, List<ClientNoteResponse>>
{
    public const int PageSize = 20;

    public async Task<List<ClientNoteResponse>> Handle(GetClientNotesQuery query, CancellationToken ct)
    {
        await ClientNoteAccess.LoadClientAsync(db, user, query.ClientId, ct);

        IQueryable<ClientNote> notes = db.ClientNotes.AsNoTracking().Where(n => n.ClientId == query.ClientId);
        if (query.Before is Guid before)
        {
            // Of this client only: a note id of another client must not say when that one was written.
            DateTime? from = await notes.Where(n => n.Id == before).Select(n => (DateTime?)n.CreatedAt).FirstOrDefaultAsync(ct);
            if (from is not null) notes = notes.Where(n => n.CreatedAt < from);
        }

        List<ClientNote> page = await notes.OrderByDescending(n => n.CreatedAt).Take(PageSize).ToListAsync(ct);
        return await MapAsync(db, identity, user, page, ct);
    }

    internal static async Task<List<ClientNoteResponse>> MapAsync(
        IAppDbContext db, IIdentityService identity, ICurrentUser user, List<ClientNote> notes, CancellationToken ct)
    {
        Dictionary<Guid, string> names = [];
        List<Guid> artistIds = [.. notes.Where(n => n.AuthorRole == "artist").Select(n => n.AuthorUserId).Distinct()];
        if (artistIds.Count > 0)
        {
            names = await db.Artists
                .Where(a => a.UserId != null && artistIds.Contains(a.UserId.Value))
                .ToDictionaryAsync(a => a.UserId!.Value, a => a.FirstName + " " + a.LastName, ct);
        }
        // One owner per studio in practice, and the identity service has no bulk lookup (as in GetConversationsHandler).
        foreach (Guid ownerId in notes.Where(n => n.AuthorRole == "owner").Select(n => n.AuthorUserId).Distinct())
            names[ownerId] = (await CreateConversationHandler.ResolveDisplayAsync(db, identity, ownerId, "owner", ct)).DisplayName;

        return [.. notes.Select(n => new ClientNoteResponse(
            n.Id,
            // An artist who has left the studio keeps the role, not the name.
            names.GetValueOrDefault(n.AuthorUserId, CreateConversationHandler.DefaultDisplayName(n.AuthorRole)),
            n.Body, n.CreatedAt, n.EditedAt, ClientNoteAccess.MayEdit(user, n), ClientNoteAccess.MayDelete(user, n)))];
    }
}
