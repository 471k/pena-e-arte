using Microsoft.Extensions.Logging;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>What a POK cancel did: POK's answer and how the studio's row was brought in line with it.</summary>
public sealed record PokCancelResult(PokSubscriptionInfo Pok, PokSyncResult Sync);

/// <summary>
/// W1 S4: cancels a studio's POK subscription, POK first, then local (rule 1 of the S4 spec). POK is called before
/// anything changes here: if POK isn't answering (<see cref="ServiceUnavailableException"/>, a 503 to the caller) or
/// refuses (a 409 with a plain message; only POK's status codes are logged), nothing local has changed. Only after POK
/// accepts is its answer applied, through <see cref="PokSubscriptionSync"/>, the same method the webhook job, the
/// reconciliation job and the admin re-sync use (rule 2). So the later <c>cancellation_scheduled</c> and
/// <c>canceled</c> events find the row already moved and do nothing (no second email, no second churn row), and if
/// the local save fails after POK accepted, those events and the reconciliation job bring the row to the same state.
/// <para>POK refunds nothing on a cancel (docs, Part 15 S12); refunds are TattooOS's records, never a POK call.
/// Callers pass a row read with <see cref="PokBilledSubscription.LoadAsync"/> (untracked), as the sync requires.</para>
/// </summary>
public class PokCancellation(
    IPokSubscriptionClient pok,
    PokSubscriptionSync sync,
    ILogger<PokCancellation> logger)
{
    public const string RejectedByPok =
        "POK refused to cancel this subscription, so nothing was changed. Try again in a few minutes; if it keeps " +
        "happening, contact support.";

    /// <param name="atPeriodEnd">True: no further charge, the plan runs to the period end, then Free (owner, monthly).
    /// False: ends now and the studio moves to Free at once (admin, suspension).</param>
    /// <param name="source">Who cancelled, for the logs and the revenue rows (a handler or job name).</param>
    public async Task<PokCancelResult> CancelAsync(
        PokBilledSubscription billed, bool atPeriodEnd, string source, CancellationToken ct)
    {
        Guid studioId = billed.Subscription.StudioId;
        string prefix = PokIds.Prefix(billed.PokSubscriptionId);

        PokSubscriptionInfo info;
        try
        {
            info = await pok.CancelSubscriptionAsync(billed.Merchant, billed.PokSubscriptionId, atPeriodEnd, ct);
        }
        catch (PokSubscriptionRequestRejectedException rejected)
        {
            logger.LogWarning("POK refused to cancel {PokSubscriptionPrefix} of studio {StudioId} ({Source}): HTTP {HttpStatus}, POK status {ServerStatusCode}; nothing changed",
                prefix, studioId, source, rejected.HttpStatus, rejected.ServerStatusCode);
            throw new ConflictException(RejectedByPok);
        }

        if (!atPeriodEnd && !IsEnded(info.Status))
        {
            // POK accepted an immediate cancel but its answer doesn't show it ended yet: read it once more. A failure
            // here changes nothing: POK has cancelled, and its canceled event (or the reconciliation) finishes the job.
            try
            {
                info = await pok.GetSubscriptionAsync(billed.Merchant, billed.PokSubscriptionId, ct) ?? info;
            }
            catch (ServiceUnavailableException)
            {
                logger.LogWarning("POK cancelled {PokSubscriptionPrefix} of studio {StudioId} but the read-back failed; the canceled event will finish it",
                    prefix, studioId);
            }
        }

        PokSyncResult result = await sync.ApplyAsync(studioId, info, new PokSyncSource(source), ct);
        logger.LogInformation("POK cancel of {PokSubscriptionPrefix} for studio {StudioId} ({Source}, at period end {AtPeriodEnd}): POK {PokStatus}, {Outcome}",
            prefix, studioId, source, atPeriodEnd, info.Status, result.Outcome);
        return new PokCancelResult(info, result);
    }

    private static bool IsEnded(string status) =>
        status is PokSubscriptionSync.Canceled or PokSubscriptionSync.Unpaid or PokSubscriptionSync.Expired;
}
