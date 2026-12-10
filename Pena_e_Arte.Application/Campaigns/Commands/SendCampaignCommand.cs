using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Contracts.Responses;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Campaigns.Commands;

public record SendCampaignCommand(Guid CampaignId) : IRequest<CampaignResponse>, IAuditableCommand
{
    /// <summary>CMP3 (RUN6): a Sent campaign is never sent again (409); the owner duplicates it.</summary>
    public const string AlreadySentMessage = "This campaign has already been sent. Duplicate it to send again.";

    public string AuditAction => AuditActions.CampaignSent;
    public string AuditTargetType => AuditTargetTypes.Campaign;
    public Guid AuditTargetId => CampaignId;
}

public class SendCampaignHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    IJobScheduler jobs,
    ICampaignEmailAllowance allowance,
    TimeProvider clock)
    : IRequestHandler<SendCampaignCommand, CampaignResponse>
{
    public async Task<CampaignResponse> Handle(SendCampaignCommand command, CancellationToken ct)
    {
        Campaign campaign = await db.Campaigns
            .FirstOrDefaultAsync(c => c.Id == command.CampaignId, ct)
            ?? throw new NotFoundException(nameof(Campaign), command.CampaignId);

        if (campaign.Status == CampaignStatus.Sent)
            throw new ConflictException(SendCampaignCommand.AlreadySentMessage);
        if (campaign.Status != CampaignStatus.Draft)
            throw new BusinessRuleViolationException("Only a draft campaign can be sent.");

        // AllowApiAccess gates the read-only API keys and webhooks feature (also real and
        // enforced); PrioritySupport has no implementation and stays hidden from UI/Help.
        // See Plan.AllowMarketingCampaigns's doc comment and architecture.md Decisions Log.
        Subscription? subscription = await db.Subscriptions
            .Include(s => s.Plan)
            .FirstOrDefaultAsync(s => s.StudioId == tenant.StudioId, ct);

        if (subscription?.Plan?.AllowMarketingCampaigns != true)
            throw new BusinessRuleViolationException(
                "Marketing campaigns aren't included on this studio's plan. Upgrade to send campaigns.");

        List<Client> audience = await db.ResolveCampaignAudienceAsync(campaign, clock.GetUtcNow().UtcDateTime, ct);

        // CMP1: the plan's monthly campaign-email allowance, after the feature gate above. A campaign larger than
        // what is left is refused whole (422): it stays a draft and nothing is queued. SendCampaignJob checks
        // again before the first email, because time passes between this and the job.
        CampaignEmailUsage usage = await allowance.GetUsageAsync(tenant.StudioId, campaign.Id, ct);
        if (!usage.Allows(audience.Count))
            throw new BusinessRuleViolationException(
                CampaignEmailUsage.RefusalMessage(audience.Count, usage.Remaining));

        campaign.Status = CampaignStatus.Sending;
        campaign.RecipientCount = audience.Count;
        campaign.DeliveredCount = 0;
        campaign.FailureReason = null;
        // From here the campaign reserves its audience in this month's count (ICampaignEmailAllowance).
        campaign.UpdatedAt = clock.GetUtcNow().UtcDateTime;
        await db.SaveChangesAsync(ct);

        jobs.EnqueueCampaignSend(campaign.Id);

        return CampaignMapper.Map(campaign);
    }
}

public class SendCampaignValidator : AbstractValidator<SendCampaignCommand>
{
    public SendCampaignValidator()
    {
        RuleFor(x => x.CampaignId).NotEmpty();
    }
}
