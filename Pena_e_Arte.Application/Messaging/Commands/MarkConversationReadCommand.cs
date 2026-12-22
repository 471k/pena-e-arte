using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Messaging.Commands;

public record MarkConversationReadCommand(Guid ConversationId) : IRequest;

public class MarkConversationReadHandler(IAppDbContext db, ICurrentUser user, IRealtimeNotifier realtime)
    : IRequestHandler<MarkConversationReadCommand>
{
    public async Task Handle(MarkConversationReadCommand command, CancellationToken ct)
    {
        Conversation conversation = await ConversationAccessGuard.LoadParticipantConversationAsync(
            db, command.ConversationId, user.UserId, ct);

        List<ChatMessage> unread = await db.ChatMessages.Where(m =>
            m.ConversationId == conversation.Id && m.SenderUserId != user.UserId && m.ReadAt == null)
            .ToListAsync(ct);
        ConversationState? markedUnread = await db.ConversationStates.FirstOrDefaultAsync(s =>
            s.ConversationId == conversation.Id && s.UserId == user.UserId && s.MarkedUnreadAt != null, ct);
        if (unread.Count == 0 && markedUnread is null) return;

        foreach (ChatMessage m in unread) m.MarkRead();
        markedUnread?.ClearUnreadMark();
        await db.SaveChangesAsync(ct);

        // The caller's other tabs and devices: their number at Messages goes down too.
        await realtime.NotifyUserAsync(user.UserId, ConversationStates.ChangedEvent, new { conversation.Id }, ct);
        if (unread.Count == 0) return; // Only the caller's own mark went; nothing the other person can see.

        (Guid otherId, _) = conversation.OtherParticipant(user.UserId);
        await realtime.NotifyUserAsync(otherId, "ConversationRead",
            new { conversation.Id, ReadByUserId = user.UserId }, ct);
    }
}
