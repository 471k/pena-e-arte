using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Requests;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback.Commands;

public record SubmitFeedbackCommand(SubmitFeedbackRequest Request) : IRequest<MyFeedbackReportResponse>;

public class SubmitFeedbackHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    ICurrentUser user,
    IR2Service r2,
    INotificationService notifications,
    IAppSettings appSettings,
    TimeProvider clock,
    ILogger<SubmitFeedbackHandler> logger)
    : IRequestHandler<SubmitFeedbackCommand, MyFeedbackReportResponse>
{
    public async Task<MyFeedbackReportResponse> Handle(SubmitFeedbackCommand command, CancellationToken ct)
    {
        Studio studio = await db.Studios
            .FirstOrDefaultAsync(s => s.Id == tenant.StudioId, ct)
            ?? throw new InvalidOperationException("Studio not found for current tenant.");

        FeedbackType type = Enum.Parse<FeedbackType>(command.Request.Type, ignoreCase: true);

        FeedbackReport report = FeedbackReport.Create(
            studioId: tenant.StudioId,
            submitterUserId: user.UserId,
            submitterRole: user.Role,
            studioName: studio.Name,
            type: type,
            title: command.Request.Title,
            body: command.Request.Body,
            attachmentUrls: command.Request.AttachmentUrls);

        // Only a support request waits for an answer; a bug report or an idea is read in the inbox. The help window sends its
        // requests to /support/requests since 17.1; this way in stays for a page that was loaded before.
        if (type == FeedbackType.SupportRequest)
        {
            await SupportRequestNotifier.SaveAndTellReaderAsync(
                db, notifications, appSettings, clock, report, ownerEmail: null, logger, ct);
        }
        else
        {
            db.FeedbackReports.Add(report);
            await db.SaveChangesAsync(ct);
        }

        return Map(report, r2);
    }

    // Returned to the submitter, so the submitter's shape: no AdminNote.
    internal static MyFeedbackReportResponse Map(FeedbackReport r, IR2Service r2) => new(
        r.Id,
        r.Type.ToString(),
        r.Title,
        r.Body,
        r.Status.ToString(),
        r.StudioName,
        r.SubmitterRole,
        r.CreatedAt,
        r.ResolvedAt,
        r.RoutedTo.ToString(),
        HasNewAnswer: false,
        ChatReadAt: [],
        r2.GetReadUrls(r.AttachmentUrls));
}
