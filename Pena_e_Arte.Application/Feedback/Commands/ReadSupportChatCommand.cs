using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback.Commands;

/// <summary>
/// An admin reads the text of the chat behind a request (D11). It is a command because reading leaves a trace: the reason and
/// the time are saved first, the person sees the day in their request, and only then is the text read.
/// </summary>
public record ReadSupportChatCommand(Guid RequestId, string Reason) : IRequest<SupportChatTextResponse>, IAuditableCommand
{
    public string AuditAction => AuditActions.SupportChatRead;
    public string AuditTargetType => AuditTargetTypes.FeedbackReport;
    public Guid AuditTargetId => RequestId;
    public Guid? AuditStudioId => ReportStudioId;

    /// <summary>Set by the handler. The owner's own log leaves out requests for the TattooOS team (GetMyStudioAuditLogHandler).</summary>
    public Guid? ReportStudioId { get; set; }
}

public class ReadSupportChatValidator : AbstractValidator<ReadSupportChatCommand>
{
    public ReadSupportChatValidator() =>
        RuleFor(c => c.Reason)
            .Must(r => (r ?? string.Empty).Trim().Length >= SupportAdminAccessLog.MinReasonLength)
            .WithMessage($"Say why in at least {SupportAdminAccessLog.MinReasonLength} characters.")
            .MaximumLength(SupportAdminAccessLog.MaxReasonLength)
            .WithMessage($"At most {SupportAdminAccessLog.MaxReasonLength} characters.");
}

public class ReadSupportChatHandler(IAppDbContext db, ICurrentUser user, TimeProvider clock)
    : IRequestHandler<ReadSupportChatCommand, SupportChatTextResponse>
{
    public async Task<SupportChatTextResponse> Handle(ReadSupportChatCommand command, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        (FeedbackReport request, SupportConversation chat) = await SupportRequestChatForAdmin.LoadAsync(db, command.RequestId, now, ct);
        command.ReportStudioId = request.StudioId;

        db.SupportAdminAccessLogs.Add(SupportAdminAccessLog.Create(request.Id, user.UserId, command.Reason, now));
        await db.SaveChangesAsync(ct);

        return new SupportChatTextResponse(await db.SupportMessages.AsNoTracking()
            .Where(m => m.ConversationId == chat.Id)
            .OrderBy(m => m.Number)
            .Select(m => new SupportChatLine(m.CreatedAt, m.Sender == SupportMessage.FromPerson, m.Text, m.ScreenshotKey != null))
            .ToListAsync(ct));
    }
}
