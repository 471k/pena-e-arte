using MediatR;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SavedReplies.Commands;

public record UpdateSavedReplyCommand(Guid Id, SaveReplyRequest Request) : IRequest<SavedReplyResponse>;

public class UpdateSavedReplyHandler(IAppDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<UpdateSavedReplyCommand, SavedReplyResponse>
{
    public async Task<SavedReplyResponse> Handle(UpdateSavedReplyCommand command, CancellationToken ct)
    {
        SavedReply reply = await SavedReplyAccess.LoadToChangeAsync(db, user, command.Id, ct);
        reply.Title = command.Request.Title.Trim();
        reply.Body = command.Request.Body.Trim();
        reply.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);
        return SavedReplyAccess.Map(user, reply);
    }
}
