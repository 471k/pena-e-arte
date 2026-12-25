using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback.Commands;

/// <param name="UserId">An admin; null for nobody.</param>
public record AssignFeedbackCommand(Guid Id, Guid? UserId) : IRequest, IAuditableCommand
{
    public string AuditAction => AuditActions.FeedbackAssigned;
    public string AuditTargetType => AuditTargetTypes.FeedbackReport;
    public Guid AuditTargetId => Id;
    public Guid? AuditStudioId => ReportStudioId;

    /// <summary>Set by the handler. The owner's own log leaves out requests for the TattooOS team (GetMyStudioAuditLogHandler).</summary>
    public Guid? ReportStudioId { get; set; }
}

public class AssignFeedbackValidator : AbstractValidator<AssignFeedbackCommand>
{
    public AssignFeedbackValidator() =>
        RuleFor(c => c.UserId).NotEqual(Guid.Empty).WithMessage("Pick an admin, or nobody.");
}

public class AssignFeedbackHandler(IAppDbContext db, IIdentityService identity) : IRequestHandler<AssignFeedbackCommand>
{
    public async Task Handle(AssignFeedbackCommand command, CancellationToken ct)
    {
        FeedbackReport report = await db.FeedbackReports.FirstOrDefaultAsync(r => r.Id == command.Id, ct)
            ?? throw new NotFoundException(nameof(FeedbackReport), command.Id);
        if (command.UserId is Guid userId && !(await identity.GetUserIdsInRoleAsync("admin", ct)).Contains(userId))
            throw new NotFoundException("Admin", userId);

        command.ReportStudioId = report.StudioId;
        report.AssignTo(command.UserId);
        await db.SaveChangesAsync(ct);
    }
}
