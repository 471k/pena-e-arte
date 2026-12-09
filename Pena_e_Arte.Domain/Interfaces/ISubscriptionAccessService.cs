using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Domain.Interfaces;

public interface ISubscriptionAccessService
{
    Task<bool> IsStudioActiveAsync(Guid studioId, CancellationToken ct = default);
    Task<SubscriptionSnapshot?> GetSnapshotAsync(Guid studioId, CancellationToken ct = default);
    Task InvalidateCacheAsync(Guid studioId, CancellationToken ct = default);
}

/// <param name="KeepsAccessWhenPastDue">W1 S3 (D16): a POK-billed studio (billed on its stored POK plan row) keeps
/// full access while PastDue, because POK keeps retrying the card; when the retries run out it drops to Free. Any other
/// past-due studio (a cash plan) keeps the 402. Defaults to false, so snapshots cached before the field existed read as today.</param>
public sealed record SubscriptionSnapshot(
    SubscriptionStatus Status,
    DateTime? TrialExpiresAt,
    DateTime GracePeriodEnd,
    bool KeepsAccessWhenPastDue = false);
