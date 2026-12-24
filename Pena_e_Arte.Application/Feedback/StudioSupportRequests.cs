using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Feedback;

/// <summary>
/// The requests a studio's owner reads: sent to this studio, and to nobody else. FeedbackReport has no tenant filter, so
/// this is the one way in for the owner's page. One that went to the TattooOS team isn't in it, also when it names this studio.
/// </summary>
internal static class StudioSupportRequests
{
    public static IQueryable<FeedbackReport> SentToStudio(this IQueryable<FeedbackReport> reports, ICurrentTenant tenant)
    {
        // OwnerOnly also admits the platform admin, who has no studio.
        if (!tenant.IsSet || tenant.StudioId == Guid.Empty) throw new NotFoundException(nameof(Studio), Guid.Empty);
        Guid studioId = tenant.StudioId;
        return reports.Where(r => r.Type == FeedbackType.SupportRequest && r.RoutedTo == SupportRoute.StudioOwner && r.StudioId == studioId);
    }
}
