using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback.Commands;

/// <summary>The requester has the answers to their support request in front of them: the dot on the help button goes out.</summary>
public record MarkSupportRequestReadCommand(Guid RequestId) : IRequest<Unit>;

public class MarkSupportRequestReadHandler(IAppDbContext db, ICurrentUser user, ICurrentTenant tenant, TimeProvider clock)
    : IRequestHandler<MarkSupportRequestReadCommand, Unit>
{
    public async Task<Unit> Handle(MarkSupportRequestReadCommand command, CancellationToken ct)
    {
        FeedbackReport? report = await db.FeedbackReports.FirstOrDefaultAsync(r => r.Id == command.RequestId, ct);
        // The admin and the studio's owner open it too, but whether they have read it says nothing about the requester.
        if (report is null || report.SubmitterUserId != user.UserId || !report.IsAccessibleBy(user.UserId, tenant.StudioId, user.Role))
            throw new NotFoundException(nameof(FeedbackReport), command.RequestId);

        report.MarkReadByRequester(clock.GetUtcNow().UtcDateTime);
        await db.SaveChangesAsync(ct);
        return Unit.Value;
    }
}
