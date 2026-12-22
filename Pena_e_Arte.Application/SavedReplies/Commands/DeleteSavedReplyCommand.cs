using MediatR;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SavedReplies.Commands;

public record DeleteSavedReplyCommand(Guid Id) : IRequest;

public class DeleteSavedReplyHandler(IAppDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<DeleteSavedReplyCommand>
{
    public async Task Handle(DeleteSavedReplyCommand command, CancellationToken ct)
    {
        SavedReply reply = await SavedReplyAccess.LoadToChangeAsync(db, user, command.Id, ct);
        reply.DeletedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
    }
}
