using FluentValidation;
using MediatR;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Campaigns.Queries;

/// <summary>
/// GET /api/v1/campaigns/usage (OwnerOnly, CMP1): the studio's campaign emails this calendar month (UTC) against its
/// plan's allowance, for the "N of M campaign emails used this month" line on the Campaigns page. The same figures
/// SendCampaignHandler decides on (<see cref="ICampaignEmailAllowance"/>).
/// </summary>
public record GetCampaignEmailUsageQuery : IRequest<CampaignEmailUsageResponse>;

public class GetCampaignEmailUsageValidator : AbstractValidator<GetCampaignEmailUsageQuery>
{
    // No input: the studio is the caller's own (ICurrentTenant).
}

public class GetCampaignEmailUsageHandler(ICampaignEmailAllowance allowance, ICurrentTenant tenant)
    : IRequestHandler<GetCampaignEmailUsageQuery, CampaignEmailUsageResponse>
{
    public async Task<CampaignEmailUsageResponse> Handle(GetCampaignEmailUsageQuery query, CancellationToken ct)
    {
        CampaignEmailUsage usage = await allowance.GetUsageAsync(tenant.StudioId, excludeCampaignId: null, ct);
        return new CampaignEmailUsageResponse(usage.Limit, usage.Used, usage.Remaining);
    }
}
