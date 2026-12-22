using MediatR;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Messaging.Commands;

/// <summary>Puts a conversation away for the caller only; the next message, from either side, brings it back.</summary>
public record CloseConversationCommand(Guid ConversationId) : IRequest;

public class CloseConversationHandler(IAppDbContext db, ICurrentUser user, IRealtimeNotifier realtime, TimeProvider time)
    : IRequestHandler<CloseConversationCommand>
{
    public async Task Handle(CloseConversationCommand command, CancellationToken ct)
    {
        Conversation conversation = await ConversationAccessGuard.LoadParticipantConversationAsync(
            db, command.ConversationId, user.UserId, ct);

        await ConversationStates.ChangeAsync(db, realtime, conversation, user.UserId, s => s.Close(time.GetUtcNow().UtcDateTime), ct);
    }
}
