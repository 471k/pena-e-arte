using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.SavedReplies.Commands;

public record CreateSavedReplyCommand(SaveReplyRequest Request) : IRequest<SavedReplyResponse>;

public class CreateSavedReplyHandler(IAppDbContext db, ICurrentTenant tenant, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<CreateSavedReplyCommand, SavedReplyResponse>
{
    public async Task<SavedReplyResponse> Handle(CreateSavedReplyCommand command, CancellationToken ct)
    {
        // Two at the same moment can make 51: a limit to keep the list usable, not one that something depends on.
        if (await db.SavedReplies.CountAsync(ct) >= SavedReply.MaxPerStudio)
            throw new ConflictException(
                $"You have {SavedReply.MaxPerStudio} saved replies, the most a studio can keep. Delete one to add another.");

        DateTime now = clock.GetUtcNow().UtcDateTime;
        SavedReply reply = new()
        {
            StudioId = tenant.StudioId,
            Title = command.Request.Title.Trim(),
            Body = command.Request.Body.Trim(),
            CreatedByUserId = user.UserId,
            CreatedAt = now,
            UpdatedAt = now,
        };
        db.SavedReplies.Add(reply);
        await db.SaveChangesAsync(ct);
        return SavedReplyAccess.Map(user, reply);
    }
}
