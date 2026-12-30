using FluentValidation;
using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>
/// Processes one stored POK subscription event, from <c>ProcessPokSubscriptionEventJob</c> (W1 S2 activation, W1 S3
/// every event). Events can be duplicated and out of order (POK docs, Respond and retries), so for every event that can
/// change state this GETs the subscription and lets <see cref="PokSubscriptionSync"/> apply POK's current state (R1,
/// R2); the event body only says that something happened. Event-specific side effects use the event's own data: a
/// <c>charged</c> event records its payment (R11) and emails the owner a confirmation, <c>card_expiring</c> emails the owner, a customer's
/// <c>cancellation_scheduled</c> writes an audit entry (R9).
/// <para>Events for unowned plans are ignored before counting an attempt. Every other run counts in <see cref="PokSubscriptionEvent.ProcessingAttempts"/>; a failed run leaves the exception
/// TYPE (and POK's status code) in <see cref="PokSubscriptionEvent.LastError"/>, never a message, and rethrows so
/// Hangfire retries. A processed event is never processed again.</para>
/// <para>Platform scope: no tenant context in a job. <see cref="Subscription"/>, <see cref="PokSubscriptionEvent"/>
/// and <see cref="PokSubscriptionPlan"/> carry no tenant query filter, so no <c>IgnoreQueryFilters()</c> is needed.</para>
/// </summary>
public record ProcessPokSubscriptionEventCommand(Guid PokSubscriptionEventId) : IRequest;

public class ProcessPokSubscriptionEventValidator : AbstractValidator<ProcessPokSubscriptionEventCommand>
{
    public ProcessPokSubscriptionEventValidator()
    {
        RuleFor(c => c.PokSubscriptionEventId).NotEmpty();
    }
}

public class ProcessPokSubscriptionEventHandler(
    IAppDbContext db,
    IPokSubscriptionClient pok,
    PokSubscriptionSync sync,
    INotificationService notifications,
    TimeProvider clock,
    PokUpgradeCompletion upgrades,
    ILogger<ProcessPokSubscriptionEventHandler> logger)
    : IRequestHandler<ProcessPokSubscriptionEventCommand>
{
    public const string CreatedEvent = "subscription.created";
    public const string ChargedEvent = "subscription.charged";
    public const string PaymentFailedEvent = "subscription.payment_failed";
    public const string PastDueEvent = "subscription.past_due";
    public const string CancellationScheduledEvent = "subscription.cancellation_scheduled";
    public const string CanceledEvent = "subscription.canceled";
    public const string TerminatedEvent = "subscription.terminated";
    public const string UnpaidEvent = "subscription.unpaid";
    public const string ExpiredEvent = "subscription.expired";
    public const string CardExpiringEvent = "subscription.card_expiring";
    public const string CardUpdatedEvent = "subscription.card_updated";
    public const string RetryScheduledEvent = "subscription.dunning.retry_scheduled";
    public const string TrialStartedEvent = "subscription.trial_started";
    public const string TrialEndingEvent = "subscription.trial_ending";

    /// <summary>The actor role of audit entries this job writes (no user: POK's server told us).</summary>
    public const string AuditActorRole = "pok-webhook";

    private static readonly HashSet<string> StateEvents =
    [
        CreatedEvent, ChargedEvent, PaymentFailedEvent, PastDueEvent, CancellationScheduledEvent,
        CanceledEvent, TerminatedEvent, UnpaidEvent, ExpiredEvent,
    ];

    public async Task Handle(ProcessPokSubscriptionEventCommand command, CancellationToken ct)
    {
        PokSubscriptionEvent? stored = await db.PokSubscriptionEvents
            .FirstOrDefaultAsync(e => e.Id == command.PokSubscriptionEventId, ct);
        if (stored is null || stored.ProcessedAt is not null)
            return;

        // The catch-up used to accept the shared merchant's entire event feed. Ignore old unowned rows
        // before reading payloads, making provider calls, changing subscriptions or sending notifications.
        // Compare the ID ordinally even when the database collation is case-insensitive.
        List<string> candidates = string.IsNullOrEmpty(stored.PokPlanId)
            ? []
            : await db.PokSubscriptionPlans.AsNoTracking().Where(p => p.PokPlanId == stored.PokPlanId)
                .Select(p => p.PokPlanId).ToListAsync(ct);
        if (!candidates.Contains(stored.PokPlanId, StringComparer.Ordinal))
        {
            stored.ProcessedAt = clock.GetUtcNow().UtcDateTime;
            stored.LastError = null;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("POK event {EventType} {PokEventPrefix} skipped: its plan isn't one of ours",
                stored.EventType, PokIds.Prefix(stored.EventId));
            return;
        }

        // Counted (and saved) before the work, so a run that dies half-way still shows as an attempt.
        stored.ProcessingAttempts++;
        await db.SaveChangesAsync(ct);

        try
        {
            string outcome = await ProcessAsync(stored, ct);
            stored.ProcessedAt = clock.GetUtcNow().UtcDateTime;
            stored.LastError = null;
            await db.SaveChangesAsync(ct);
            logger.LogInformation("POK event {EventType} {PokEventPrefix} for {PokSubscriptionPrefix} processed (attempt {Attempt}): {Outcome}",
                stored.EventType, PokIds.Prefix(stored.EventId), PokIds.Prefix(stored.PokSubscriptionId), stored.ProcessingAttempts, outcome);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            stored.LastError = DescribeFailure(ex);
            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (Exception saveEx) when (saveEx is not OperationCanceledException)
            {
                // The context still holds the change that failed; the error stays in the Hangfire log only.
                logger.LogWarning("POK event {PokEventPrefix}: could not record LastError ({SaveError})",
                    PokIds.Prefix(stored.EventId), saveEx.GetType().Name);
            }

            logger.LogWarning("POK event {EventType} {PokEventPrefix} failed (attempt {Attempt}): {LastError}",
                stored.EventType, PokIds.Prefix(stored.EventId), stored.ProcessingAttempts, stored.LastError);
            throw;
        }
    }

    /// <summary>The exception type, plus POK's HTTP and server status codes when POK refused: never a message (POK's
    /// can carry customer details).</summary>
    public static string DescribeFailure(Exception ex)
    {
        string text = ex is PokSubscriptionRequestRejectedException rejected
            ? $"{ex.GetType().Name} {rejected.HttpStatus}{(rejected.ServerStatusCode is { } code ? $" {code}" : "")}"
            : ex.GetType().Name;
        return text.Length <= 200 ? text : text[..200];
    }

    private async Task<string> ProcessAsync(PokSubscriptionEvent stored, CancellationToken ct)
    {
        string type = stored.EventType;
        string pokPrefix = PokIds.Prefix(stored.PokSubscriptionId);

        if (StateEvents.Contains(type))
            return await ProcessStateEventAsync(stored, pokPrefix, ct);

        switch (type)
        {
            case CardExpiringEvent:
                return await ProcessCardExpiringAsync(stored, ct);
            case RetryScheduledEvent:
                return await ProcessRetryScheduledAsync(stored, pokPrefix, ct);
            case CardUpdatedEvent:
                Subscription? row = await FindRowAsync(stored, ct);
                logger.LogInformation("POK event {EventType} for {PokSubscriptionPrefix}, studio {StudioId}: logged only",
                    type, pokPrefix, row?.StudioId);
                return "logged";
            case TrialStartedEvent or TrialEndingEvent:
                logger.LogWarning("POK event {EventType} for {PokSubscriptionPrefix}: TattooOS sells no POK trials; ignored", type, pokPrefix);
                return "ignored (no POK trials)";
            default:
                logger.LogWarning("POK event of unknown type {EventType} for {PokSubscriptionPrefix}; ignored", type, pokPrefix);
                return "ignored (unknown type)";
        }
    }

    private async Task<string> ProcessStateEventAsync(PokSubscriptionEvent stored, string pokPrefix, CancellationToken ct)
    {
        Subscription? row = await FindRowAsync(stored, ct);
        bool isCharge = stored.EventType == ChargedEvent;

        // W1 S4c: not the studio's current subscription, but maybe an upgrade's checkout: its payment completes the upgrade.
        if (row is null && await db.PokUpgrades.AsNoTracking()
                .FirstOrDefaultAsync(u => u.PokSubscriptionId == stored.PokSubscriptionId, ct) is { } upgrade)
            return await ProcessUpgradeEventAsync(stored, upgrade, isCharge, pokPrefix, ct);

        // Not (or no longer) any studio's current POK subscription. A charge still needs its studio (money was taken),
        // so only a charge goes on to POK; anything else is done.
        if (row is null && !isCharge)
        {
            logger.LogWarning("POK event {EventType} for {PokSubscriptionPrefix}: not any studio's current subscription; marked processed",
                stored.EventType, pokPrefix);
            return "not a current subscription";
        }

        string? merchant = row?.PokMerchantId ?? await MerchantOfPlanAsync(stored.PokPlanId, ct);
        if (merchant is null)
        {
            logger.LogWarning("POK event {EventType} for {PokSubscriptionPrefix}: no merchant known for it; marked processed",
                stored.EventType, pokPrefix);
            return "no merchant";
        }

        PokSubscriptionInfo? pokSubscription = await pok.GetSubscriptionAsync(merchant, stored.PokSubscriptionId, ct);
        if (pokSubscription is null)
        {
            logger.LogWarning("POK event {EventType}: POK no longer knows {PokSubscriptionPrefix}; marked processed",
                stored.EventType, pokPrefix);
            return "unknown to POK";
        }

        PokEventBody body = PokEventBody.Parse(stored.RawBody);
        string chargeOutcome = string.Empty;
        if (isCharge)
            chargeOutcome = await RecordChargeAsync(stored, body, row, pokSubscription, pokPrefix, ct);

        if (row is null)
        {
            // Only a charge gets here: its payment was recorded (or not) against the studio POK names; the studio's
            // current subscription is left as it is.
            logger.LogInformation("POK charge event for {PokSubscriptionPrefix}: not any studio's current subscription, so only the payment is handled",
                pokPrefix);
            return "not a current subscription" + chargeOutcome;
        }

        DateTime? failedAt = stored.EventType is PaymentFailedEvent or PastDueEvent ? stored.EventCreatedAt : null;
        PokSyncResult result = await sync.ApplyAsync(
            row.StudioId, pokSubscription, new PokSyncSource(nameof(ProcessPokSubscriptionEventHandler), stored.EventId, failedAt), ct);

        if (stored.EventType == CancellationScheduledEvent && string.Equals(body.InitiatedBy, "customer", StringComparison.OrdinalIgnoreCase))
            await AuditCustomerCancellationAsync(row, stored, ct);

        logger.LogInformation("POK event {EventType} for {PokSubscriptionPrefix}, studio {StudioId}, subscription {SubscriptionId}: {Outcome}",
            stored.EventType, pokPrefix, row.StudioId, row.Id, result.Outcome);
        return result.Outcome + chargeOutcome;
    }

    /// <summary>W1 S4c: an event on an upgrade's new subscription. A charge is recorded against the studio (money was
    /// taken), then <see cref="PokUpgradeCompletion"/> applies POK's state: active completes the upgrade, ended unpaid
    /// abandons it, pending waits.</summary>
    private async Task<string> ProcessUpgradeEventAsync(
        PokSubscriptionEvent stored, PokUpgrade upgrade, bool isCharge, string pokPrefix, CancellationToken ct)
    {
        PokSubscriptionInfo? pokSubscription = await pok.GetSubscriptionAsync(upgrade.PokMerchantId, stored.PokSubscriptionId, ct);
        if (pokSubscription is null)
        {
            logger.LogWarning("POK event {EventType}: POK no longer knows upgrade checkout {PokSubscriptionPrefix}; marked processed",
                stored.EventType, pokPrefix);
            return "upgrade: unknown to POK";
        }

        string chargeOutcome = string.Empty;
        if (isCharge)
        {
            PokEventBody body = PokEventBody.Parse(stored.RawBody);
            PokChargeOutcome recorded = await PokChargeRecorder.RecordAsync(
                db, upgrade.SubscriptionId, upgrade.StudioId, stored, body, pok.Environment, logger, ct);
            if (recorded == PokChargeOutcome.Recorded)
                await PokPaymentReceivedEmail.SendAsync(db, notifications, upgrade.StudioId, stored, body, pokSubscription,
                    paysTheCurrentPlan: true, clock.GetUtcNow().UtcDateTime, logger, ct);
            chargeOutcome = $", charge: {recorded}";
        }

        PokUpgradeOutcome outcome = await upgrades.CompleteAsync(pokSubscription, nameof(ProcessPokSubscriptionEventHandler), ct);
        logger.LogInformation("POK event {EventType} for upgrade checkout {PokSubscriptionPrefix}, studio {StudioId}: {Outcome}",
            stored.EventType, pokPrefix, upgrade.StudioId, outcome);
        return $"upgrade: {outcome}{chargeOutcome}";
    }

    private async Task<string> RecordChargeAsync(
        PokSubscriptionEvent stored, PokEventBody body, Subscription? row, PokSubscriptionInfo pokSubscription,
        string pokPrefix, CancellationToken ct)
    {
        // The studio: the row that holds this POK subscription, else the studio POK knows it by (S2 sends the studio id
        // as externalCustomerId), so a charge that arrives after the studio moved on is still recorded against it.
        (Guid SubscriptionId, Guid StudioId)? owner = row is not null
            ? (row.Id, row.StudioId)
            : await OwnerByExternalIdAsync(pokSubscription.ExternalCustomerId, ct);
        if (owner is null)
        {
            logger.LogWarning("POK charge {PokChargePrefix} on {PokSubscriptionPrefix} matches no studio; no payment recorded",
                PokIds.PrefixOrNull(body.Charge?.Id), pokPrefix);
            return ", charge: no studio";
        }

        PokChargeOutcome outcome = await PokChargeRecorder.RecordAsync(
            db, owner.Value.SubscriptionId, owner.Value.StudioId, stored, body, pok.Environment, logger, ct);
        if (outcome == PokChargeOutcome.Recorded)
            await PokPaymentReceivedEmail.SendAsync(db, notifications, owner.Value.StudioId, stored, body, pokSubscription,
                paysTheCurrentPlan: row is not null, clock.GetUtcNow().UtcDateTime, logger, ct);
        return $", charge: {outcome}";
    }

    private async Task<(Guid, Guid)?> OwnerByExternalIdAsync(string? externalCustomerId, CancellationToken ct)
    {
        if (!Guid.TryParse(externalCustomerId, out Guid studioId))
            return null;
        Guid? subscriptionId = await db.Subscriptions.AsNoTracking()
            .Where(s => s.StudioId == studioId).Select(s => (Guid?)s.Id).FirstOrDefaultAsync(ct);
        return subscriptionId is { } id ? (id, studioId) : null;
    }

    private async Task<string> ProcessCardExpiringAsync(PokSubscriptionEvent stored, CancellationToken ct)
    {
        Subscription? row = await db.Subscriptions.AsNoTracking()
            .Include(s => s.Studio)
            .FirstOrDefaultAsync(s => s.PokSubscriptionId == stored.PokSubscriptionId, ct);
        if (row is null || row.Status is not (SubscriptionStatus.Active or SubscriptionStatus.PastDue))
            return "card expiring: not a live subscription, no email";

        await PokBillingEmails.SendAsync(db, notifications, row.Studio,
            PokBillingEmails.CardExpiringSubject, PokBillingEmails.CardExpiringBody(row.Studio.Name),
            clock.GetUtcNow().UtcDateTime, logger, "card-expiring", ct);
        await db.SaveChangesAsync(ct);
        logger.LogInformation("POK card expiring for studio {StudioId}: owner emailed", row.StudioId);
        return "card expiring: owner emailed";
    }

    /// <summary>
    /// W1 S4 (S4-8): stores when POK tries the card again, for Billing, the past-due banner and the reminder emails.
    /// Only on the studio's current subscription while it is past due, and only a date still ahead: events arrive out
    /// of order, and a retry_scheduled that lands after the recovery must not put a date back on an active plan.
    /// </summary>
    private async Task<string> ProcessRetryScheduledAsync(PokSubscriptionEvent stored, string pokPrefix, CancellationToken ct)
    {
        Subscription? row = await db.Subscriptions
            .FirstOrDefaultAsync(s => s.PokSubscriptionId == stored.PokSubscriptionId, ct);
        DateTime? nextRetryAt = PokEventBody.Parse(stored.RawBody).NextRetryAt;
        DateTime now = clock.GetUtcNow().UtcDateTime;

        if (row is null)
            return "retry scheduled: not a current subscription";
        if (row.Status != SubscriptionStatus.PastDue)
            return "retry scheduled: not past due, ignored";
        if (nextRetryAt is not { } at || at <= now)
            return "retry scheduled: no future date, ignored";

        row.PokNextRetryAt = at;
        await db.SaveChangesAsync(ct);
        logger.LogInformation("POK retry scheduled for {PokSubscriptionPrefix}, studio {StudioId}: next try stored",
            pokPrefix, row.StudioId);
        return "retry scheduled: date stored";
    }

    private async Task AuditCustomerCancellationAsync(Subscription row, PokSubscriptionEvent stored, CancellationToken ct)
    {
        db.AuditLogEntries.Add(AuditLogEntry.Create(
            actorUserId: Guid.Empty,
            actorRole: AuditActorRole,
            action: AuditActions.SubscriptionCancellationScheduledOnPok,
            targetType: AuditTargetTypes.Subscription,
            targetId: row.StudioId,
            studioId: row.StudioId,
            metadata: $$"""{"initiatedBy":"customer","pokSubscription":"{{PokIds.Prefix(stored.PokSubscriptionId)}}"}"""));
        await db.SaveChangesAsync(ct);
    }

    private Task<Subscription?> FindRowAsync(PokSubscriptionEvent stored, CancellationToken ct) =>
        db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(s => s.PokSubscriptionId == stored.PokSubscriptionId, ct);

    private Task<string?> MerchantOfPlanAsync(string pokPlanId, CancellationToken ct) =>
        db.PokSubscriptionPlans.AsNoTracking()
            .Where(p => p.PokPlanId == pokPlanId).Select(p => p.PokMerchantId).FirstOrDefaultAsync(ct);
}
