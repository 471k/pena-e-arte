using MediatR;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Messaging.Commands;

/// <summary>Undoes <see cref="CloseConversationCommand"/>.</summary>
public record ReopenConversationCommand(Guid ConversationId) : IRequest;

public class ReopenConversationHandler(IAppDbContext db, ICurrentUser user, IRealtimeNotifier realtime)
    : IRequestHandler<ReopenConversationCommand>
{
    public async Task Handle(ReopenConversationCommand command, CancellationToken ct)
    {
        Conversation conversation = await ConversationAccessGuard.LoadParticipantConversationAsync(
            db, command.ConversationId, user.UserId, ct);

        await ConversationStates.ChangeAsync(db, realtime, conversation, user.UserId, s => s.Reopen(), ct);
    }
}
