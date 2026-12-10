using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Application.Campaigns.Queries;

/// <summary>Owner's campaign list — draft compose/send history, newest first. CMP3: with each campaign's count of
/// emails whose outcome is unknown (CampaignRecipients, through the same tenant filter).</summary>
public record GetCampaignsQuery : IRequest<IReadOnlyList<CampaignResponse>>;

public class GetCampaignsHandler(IAppDbContext db)
    : IRequestHandler<GetCampaignsQuery, IReadOnlyList<CampaignResponse>>
{
    public async Task<IReadOnlyList<CampaignResponse>> Handle(GetCampaignsQuery query, CancellationToken ct) =>
        await db.Campaigns
            .OrderByDescending(c => c.CreatedAt)
            .Select(c => new CampaignResponse(
                c.Id, c.Subject, c.BodyHtml, c.Audience.ToString(), c.Status.ToString(),
                c.NoRecentVisitDays, c.CustomClientIds, c.SentAt, c.RecipientCount, c.DeliveredCount, c.CreatedAt,
                c.FailureReason,
                db.CampaignRecipients.Count(r => r.CampaignId == c.Id && r.Status == CampaignRecipientStatus.Unknown)))
            .ToListAsync(ct);
}
