using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Designs;
using Pena_e_Arte.Application.Designs.Commands;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Designs.Commands;

public record ReviewDesignCommand(ReviewDesignRequest Request) : IRequest<DesignRevisionResponse>;

public class ReviewDesignHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    ICurrentUser currentUser,
    IRealtimeNotifier realtime,
    ISender sender,
    IR2Service r2)
    : IRequestHandler<ReviewDesignCommand, DesignRevisionResponse>
{
    public async Task<DesignRevisionResponse> Handle(ReviewDesignCommand command, CancellationToken ct)
    {
        ReviewDesignRequest req = command.Request;

        DesignRevision revision = await db.DesignRevisions
            .Include(r => r.Approval)
            .Include(r => r.Design)
            .FirstOrDefaultAsync(r => r.Id == req.DesignRevisionId, ct)
            ?? throw new NotFoundException(nameof(DesignRevision), req.DesignRevisionId);

        // Only the design's own client may approve/reject a revision — this is the
        // client-approval workflow, not a staff action. A client must not be able to
        // review a revision on a design that isn't theirs by guessing the revision id.
        if (currentUser.Role == "client")
        {
            Client? me = await db.FindClientForUserAsync(currentUser, ct);
            if (me is null || me.Id != revision.Design.ClientId)
                throw new NotFoundException(nameof(DesignRevision), req.DesignRevisionId);
        }

        // Latest-only (Phi, 2026-11-06): a review applies to the design's newest version. A client who prefers
        // an earlier one asks for it back (RequestDesignVersionAgainCommand) and the artist brings it back as
        // the newest version, so "the design follows its latest version" stays true.
        DesignRevision? latest = await DesignReviewState.LatestRevisionAsync(db, revision.DesignId, ct);
        if (latest is not null && latest.Id != revision.Id)
            throw new BusinessRuleViolationException(
                $"Version {latest.VersionNumber} is newer. Review version {latest.VersionNumber}, or ask for version {revision.VersionNumber} back.");

        if (revision.Approval?.Status == DesignApprovalStatus.Approved)
            throw new DesignAlreadyApprovedException();

        DesignApprovalStatus newStatus = req.Approved
            ? DesignApprovalStatus.Approved
            : DesignApprovalStatus.ChangesRequested;

        DesignApproval approval;
        if (revision.Approval is null)
        {
            approval = new DesignApproval
            {
                StudioId = tenant.StudioId,
                DesignRevisionId = revision.Id,
                Status = newStatus,
                ClientNotes = req.Notes,
                ReviewedAt = DateTime.UtcNow
            };
            db.DesignApprovals.Add(approval);
        }
        else
        {
            revision.Approval.Status = newStatus;
            revision.Approval.ClientNotes = req.Notes;
            revision.Approval.ReviewedAt = DateTime.UtcNow;
            revision.Approval.UpdatedAt = DateTime.UtcNow;
            approval = revision.Approval;
        }

        await db.SaveChangesAsync(ct);

        // RT3: one event for both outcomes, on the design hub, which the artist and owner Designs screens listen for
        // (useSignalR invalidates the Design tags). The approval status is in the payload and in the refetch.
        DesignRevisionResponse response = UploadDesignRevisionHandler.Map(revision, r2.GetReadUrl(revision.FileUrl), approval);
        await realtime.NotifyStudioAsync(tenant.StudioId, "DesignReviewed", response with { FileUrl = string.Empty }, ct);

        await sender.Send(new SendDesignReviewNotificationCommand(req.DesignRevisionId, req.Approved), ct);

        return response;
    }
}
