using System.Linq.Expressions;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback;

/// <summary>The requester's side of their own requests. FeedbackReport has no tenant filter, so every read starts here.</summary>
internal static class SupportRequestReads
{
    /// <summary>Everything the caller sent, as <see cref="FeedbackReport.IsAccessibleBy"/> lets them open it.</summary>
    public static IQueryable<FeedbackReport> Mine(this IQueryable<FeedbackReport> reports, ICurrentUser user, ICurrentTenant tenant)
    {
        Guid me = user.UserId;
        Guid studioId = tenant.StudioId;
        IQueryable<FeedbackReport> mine = reports.Where(r => r.SubmitterUserId == me);
        return studioId == Guid.Empty ? mine : mine.Where(r => r.StudioId == null || r.StudioId == studioId);
    }

    /// <summary>Someone else wrote after the requester last looked. Only support requests: a bug report has no page that
    /// shows an answer.</summary>
    public static Expression<Func<FeedbackReport, bool>> HasNewAnswer(Guid me) => r =>
        r.Type == FeedbackType.SupportRequest
        && r.Messages.Any(m => m.AuthorUserId != me && (r.RequesterReadAt == null || m.CreatedAt > r.RequesterReadAt));
}
