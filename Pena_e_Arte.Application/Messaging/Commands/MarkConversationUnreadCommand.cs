using MediatR;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Messaging.Commands;

/// <summary>Keeps a conversation in the caller's unread ones until they open it again.</summary>
public record MarkConversationUnreadCommand(Guid ConversationId) : IRequest;

public class MarkConversationUnreadHandler(IAppDbContext db, ICurrentUser user, IRealtimeNotifier realtime, TimeProvider time)
    : IRequestHandler<MarkConversationUnreadCommand>
{
    public async Task Handle(MarkConversationUnreadCommand command, CancellationToken ct)
    {
        Conversation conversation = await ConversationAccessGuard.LoadParticipantConversationAsync(
            db, command.ConversationId, user.UserId, ct);

        await ConversationStates.ChangeAsync(db, realtime, conversation, user.UserId, s => s.MarkUnread(time.GetUtcNow().UtcDateTime), ct);
    }
}
