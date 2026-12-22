using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SavedReplies;

/// <summary>Everybody on the studio's team reads the saved replies; an artist changes their own, the owner all of them.</summary>
internal static class SavedReplyAccess
{
    public static async Task<SavedReply> LoadToChangeAsync(IAppDbContext db, ICurrentUser user, Guid id, CancellationToken ct)
    {
        SavedReply? reply = await db.SavedReplies.FirstOrDefaultAsync(r => r.Id == id, ct);
        // Somebody else's is 404, like one that doesn't exist.
        return reply is not null && MayChange(user, reply) ? reply : throw new NotFoundException(nameof(SavedReply), id);
    }

    public static bool MayChange(ICurrentUser user, SavedReply reply) =>
        user.Role == "owner" || reply.CreatedByUserId == user.UserId;

    public static SavedReplyResponse Map(ICurrentUser user, SavedReply reply) =>
        new(reply.Id, reply.Title, reply.Body, MayChange(user, reply));
}
