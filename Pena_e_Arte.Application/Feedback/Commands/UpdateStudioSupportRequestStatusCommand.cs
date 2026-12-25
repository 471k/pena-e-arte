using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback.Commands;

/// <summary>The owner says where a request to their studio stands: Reviewing or Resolved. Opening it again is the sender's,
/// by writing in it.</summary>
public record UpdateStudioSupportRequestStatusCommand(Guid Id, string Status) : IRequest, IAuditableCommand
{
    public static readonly FeedbackStatus[] Allowed = [FeedbackStatus.Reviewing, FeedbackStatus.Resolved];

    public string AuditAction => AuditActions.FeedbackStatusUpdated;
    public string AuditTargetType => AuditTargetTypes.FeedbackReport;
    public Guid AuditTargetId => Id;
}

public class UpdateStudioSupportRequestStatusValidator : AbstractValidator<UpdateStudioSupportRequestStatusCommand>
{
    public UpdateStudioSupportRequestStatusValidator()
    {
        RuleFor(c => c.Status)
            .Must(s => UpdateStudioSupportRequestStatusCommand.Allowed.Any(a => string.Equals(a.ToString(), s, StringComparison.Ordinal)))
            .WithMessage("Status must be Reviewing or Resolved.");
    }
}

public class UpdateStudioSupportRequestStatusHandler(IAppDbContext db, ICurrentTenant tenant)
    : IRequestHandler<UpdateStudioSupportRequestStatusCommand>
{
    public async Task Handle(UpdateStudioSupportRequestStatusCommand command, CancellationToken ct)
    {
        FeedbackReport request = await db.FeedbackReports.SentToStudio(tenant).FirstOrDefaultAsync(r => r.Id == command.Id, ct)
            ?? throw new NotFoundException(nameof(FeedbackReport), command.Id);

        // The admin's note goes along unchanged: the owner can't see it, and leaving it out here would erase it.
        request.UpdateStatus(Enum.Parse<FeedbackStatus>(command.Status), request.AdminNote);
        await db.SaveChangesAsync(ct);
    }
}
