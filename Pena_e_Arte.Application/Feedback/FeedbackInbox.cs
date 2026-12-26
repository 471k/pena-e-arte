using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Files;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback;

/// <summary>What the admin's inbox shows of a report. AdminOnly: it has the internal note and a visitor's email address.
/// The submitter gets GetMyFeedbackReportsHandler's shape and a studio's owner StudioSupportRequestResponse; neither has them.</summary>
internal static class FeedbackInbox
{
    public static async Task<List<FeedbackReportResponse>> ReadAsync(
        IQueryable<FeedbackReport> reports, IAppDbContext db, IR2Service r2, CancellationToken ct)
    {
        List<FeedbackReportResponse> items = await reports.AsNoTracking().Select(ToResponse(db)).ToListAsync(ct);
        return items.Select(r => r with { AttachmentUrls = r2.GetReadUrls(r.AttachmentUrls ?? []) }).ToList();
    }

    // An Expression, so EF translates it into the SQL projection instead of loading whole reports.
    private static Expression<Func<FeedbackReport, FeedbackReportResponse>> ToResponse(IAppDbContext db) => r =>
        new FeedbackReportResponse(
            r.Id,
            r.Type.ToString(),
            r.Title,
            r.Body,
            r.Status.ToString(),
            r.StudioName,
            r.SubmitterRole,
            r.AdminNote,
            r.CreatedAt,
            r.ResolvedAt,
            r.AttachmentUrls,
            r.GuestEmail,
            r.Category.ToString(),
            r.Source.ToString(),
            r.RoutedTo.ToString(),
            r.AboutStudioOwner,
            r.AssignedToUserId,
            db.SupportConversations.Any(c => c.Id == r.SupportConversationId),
            r.ChatReads.OrderBy(l => l.ReadAt).Select(l => l.ReadAt).ToList(),
            r.RemovedPictureCount);
}
