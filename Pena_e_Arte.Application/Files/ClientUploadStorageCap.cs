using Microsoft.Extensions.Logging;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Files;

/// <summary>
/// E9 gap 1 (9 Dec 2026, Phi's answer 9: never block clients): the storage check for an upload URL asked for by a client
/// or a guest. Over the plan's storage limit the URL is still issued, and the owner is told by email (at most once a
/// day, StorageCapNoticeJob) and by the banner in the app. Staff uploads keep the plain refusal
/// (<see cref="IPlanLimitService.EnsureWithinLimitAsync(Guid, QuotaType, CancellationToken)"/>). The per-file size limit
/// (<see cref="UploadLimits"/>) and the guest rate limits are separate and still apply.
/// </summary>
public static class ClientUploadStorageCap
{
    /// <summary>Never throws for the storage limit. Returns true when the studio is over it (the notice was asked
    /// for). A failure to enqueue the notice is logged (ids only) and does not fail the upload.</summary>
    public static async Task<bool> CheckAsync(
        IPlanLimitService planLimits, IJobScheduler jobs, ILogger logger, Guid studioId, CancellationToken ct)
    {
        try
        {
            await planLimits.EnsureWithinLimitAsync(studioId, QuotaType.StorageBytes, ct);
            return false;
        }
        catch (PlanLimitExceededException)
        {
            logger.LogInformation(
                "Client upload allowed over the storage limit for studio {StudioId}; owner notice enqueued", studioId);
        }

        try
        {
            jobs.EnqueueStorageCapNotice(studioId);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning(ex, "Storage limit notice could not be enqueued for studio {StudioId}", studioId);
        }
        return true;
    }
}
