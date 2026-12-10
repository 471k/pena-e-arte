using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Campaigns.Commands;

/// <summary>
/// POST /api/v1/campaigns/{id}/duplicate (OwnerOnly, CMP3 in RUN6): a new Draft with the same subject, message and
/// audience as an existing campaign of this studio, whatever its status. This is how a sent campaign goes out again:
/// sending a Sent campaign is refused (409). The copy starts with no counters, no failure reason and no recipients;
/// its audience is resolved again when it is sent, so opt-outs since are respected. Tenant: the source is read through
/// the global filter, so another studio's campaign is a 404.
/// </summary>
public record DuplicateCampaignCommand(Guid CampaignId) : IRequest<CampaignResponse>;

public class DuplicateCampaignHandler(IAppDbContext db, ICurrentTenant tenant)
    : IRequestHandler<DuplicateCampaignCommand, CampaignResponse>
{
    public async Task<CampaignResponse> Handle(DuplicateCampaignCommand command, CancellationToken ct)
    {
        Campaign source = await db.Campaigns
            .AsNoTracking()
            .FirstOrDefaultAsync(c => c.Id == command.CampaignId, ct)
            ?? throw new NotFoundException(nameof(Campaign), command.CampaignId);

        Campaign copy = new()
        {
            StudioId = tenant.StudioId,
            Subject = source.Subject,
            BodyHtml = source.BodyHtml,
            Audience = source.Audience,
            Status = CampaignStatus.Draft,
            NoRecentVisitDays = source.NoRecentVisitDays,
            CustomClientIds = [.. source.CustomClientIds],
        };

        db.Campaigns.Add(copy);
        await db.SaveChangesAsync(ct);

        return CampaignMapper.Map(copy);
    }
}

public class DuplicateCampaignValidator : AbstractValidator<DuplicateCampaignCommand>
{
    public DuplicateCampaignValidator()
    {
        RuleFor(x => x.CampaignId).NotEmpty();
    }
}
