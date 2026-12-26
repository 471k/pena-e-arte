using System.Linq.Expressions;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback.Queries;

public record GetMyFeedbackReportsQuery(string? Type = null) : IRequest<List<MyFeedbackReportResponse>>;

public class GetMyFeedbackReportsHandler(IAppDbContext db, ICurrentUser user, ICurrentTenant tenant, IR2Service r2)
    : IRequestHandler<GetMyFeedbackReportsQuery, List<MyFeedbackReportResponse>>
{
    // The submitter's projection: no AdminNote (the admin's internal note). An Expression so EF
    // translates it into the SQL projection; the note column isn't even read.
    internal static Expression<Func<FeedbackReport, MyFeedbackReportResponse>> ToSubmitterResponse(Guid me) => r =>
        new MyFeedbackReportResponse(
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
            // The same condition as SupportRequestReads.HasNewAnswer, which can't be called inside a projection.
            r.Type == FeedbackType.SupportRequest
                && r.Messages.Any(m => m.AuthorUserId != me && (r.RequesterReadAt == null || m.CreatedAt > r.RequesterReadAt)),
            r.ChatReads.OrderBy(l => l.ReadAt).Select(l => l.ReadAt).ToList(),
            r.AttachmentUrls,
            r.RemovedPictureCount);

    public async Task<List<MyFeedbackReportResponse>> Handle(GetMyFeedbackReportsQuery query, CancellationToken ct)
    {
        IQueryable<FeedbackReport> q = db.FeedbackReports.Mine(user, tenant).OrderByDescending(r => r.CreatedAt);

        if (!string.IsNullOrEmpty(query.Type) && Enum.TryParse(query.Type, ignoreCase: true, out FeedbackType type))
            q = q.Where(r => r.Type == type);

        return (await q.Select(ToSubmitterResponse(user.UserId)).ToListAsync(ct))
            .Select(r => r with { AttachmentUrls = r2.GetReadUrls(r.AttachmentUrls ?? []) })
            .ToList();
    }
}
