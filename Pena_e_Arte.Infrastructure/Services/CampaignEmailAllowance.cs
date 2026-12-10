using Microsoft.EntityFrameworkCore;
using Pena_e_Arte.Application.Campaigns;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Infrastructure.Services;

/// <summary>
/// <see cref="ICampaignEmailAllowance"/> (CMP1). No cache: a studio sends a few campaigns a month, and the count is
/// one read on ix_campaigns_studio_id_status. No query-filter bypass: Campaigns are read through the global tenant
/// filter, so the caller's tenant must be the studio asked about (checked below; with no tenant the filter would
/// match nothing and the count would silently be zero). Subscriptions and Plans carry no tenant filter.
/// </summary>
public class CampaignEmailAllowance(
    IAppDbContext db,
    ICurrentTenant tenant,
    TimeProvider clock) : ICampaignEmailAllowance
{
    public async Task<CampaignEmailUsage> GetUsageAsync(
        Guid studioId, Guid? excludeCampaignId = null, CancellationToken ct = default)
    {
        if (tenant.StudioId != studioId)
            throw new InvalidOperationException(
                "CampaignEmailAllowance reads Campaigns through the tenant filter: set the studio as the current tenant first.");

        // CMP3: a null cap, or no subscription or plan, is 0 (fail closed). The feature gate is checked first anyway.
        int? cap = await db.Subscriptions
            .AsNoTracking()
            .Where(s => s.StudioId == studioId)
            .Select(s => s.Plan != null ? s.Plan.MaxCampaignEmailsPerMonth : null)
            .FirstOrDefaultAsync(ct);

        DateTime now = clock.GetUtcNow().UtcDateTime;
        DateTime monthStart = new(now.Year, now.Month, 1, 0, 0, 0, DateTimeKind.Utc);
        Guid exclude = excludeCampaignId ?? Guid.Empty;

        // A finished campaign counts what it delivered, in the month it finished (SentAt; a Failed one has only
        // UpdatedAt). A campaign that is queued or sending reserves its whole audience until it finishes.
        int used = await db.Campaigns
            .Where(c => c.StudioId == studioId
                        && c.Id != exclude
                        && c.Status != CampaignStatus.Draft
                        && (c.SentAt ?? c.UpdatedAt) >= monthStart)
            .SumAsync(c => c.Status == CampaignStatus.Sending ? c.RecipientCount : c.DeliveredCount, ct);

        return new CampaignEmailUsage(cap ?? 0, Math.Max(0, used));
    }
}
