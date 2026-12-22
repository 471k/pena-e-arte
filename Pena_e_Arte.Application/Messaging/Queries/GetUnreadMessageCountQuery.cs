using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Messaging.Queries;

public record GetUnreadMessageCountQuery : IRequest<int>;

public class GetUnreadMessageCountHandler(IAppDbContext db, ICurrentUser user)
    : IRequestHandler<GetUnreadMessageCountQuery, int>
{
    public async Task<int> Handle(GetUnreadMessageCountQuery query, CancellationToken ct)
    {
        List<Guid> myConversationIds = await db.Conversations
            .Where(c => c.ParticipantAUserId == user.UserId || c.ParticipantBUserId == user.UserId)
            .Select(c => c.Id).ToListAsync(ct);

        // Unread messages, plus one for each conversation the caller marked unread themselves and that has none.
        Dictionary<Guid, int> unreadByConversation = await db.ChatMessages
            .Where(m => myConversationIds.Contains(m.ConversationId) && m.SenderUserId != user.UserId && m.ReadAt == null)
            .GroupBy(m => m.ConversationId)
            .Select(g => new { ConversationId = g.Key, Count = g.Count() })
            .ToDictionaryAsync(x => x.ConversationId, x => x.Count, ct);
        List<Guid> marked = await db.ConversationStates
            .Where(s => s.UserId == user.UserId && s.MarkedUnreadAt != null && myConversationIds.Contains(s.ConversationId))
            .Select(s => s.ConversationId).ToListAsync(ct);

        return unreadByConversation.Values.Sum() + marked.Count(id => !unreadByConversation.ContainsKey(id));
    }
}
