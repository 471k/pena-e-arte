using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Application.Platform.Revenue;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

public enum PokSyncOutcome
{
    /// <summary>Nothing to change (POK pending or trialing, or the row already matches POK).</summary>
    NoChange,

    /// <summary>First activation, through <see cref="PokActivation.ActivateAsync"/>.</summary>
    Activated,

    /// <summary>POK active and the row already active on it, nothing newer to take.</summary>
    AlreadyActive,

    /// <summary>A renewal: the paid period moved forward.</summary>
    PeriodExtended,

    /// <summary>POK now says the subscription ends at the period end (R9).</summary>
    CancelScheduled,

    /// <summary>Active → PastDue (R3).</summary>
    PastDue,

    /// <summary>PastDue → Active (R4).</summary>
    Recovered,

    /// <summary>Terminal POK state on an activated subscription: the studio is on Free now (R6/R8).</summary>
    DroppedToFree,

    /// <summary>Terminal POK state on a checkout that never activated the studio: POK fields cleared (R7).</summary>
    PendingCheckoutEnded,

    /// <summary>The studio's stored POK subscription is another one (or the studio is gone): nothing changed.</summary>
    NotCurrent,

    /// <summary>The stored POK plan row is missing: nothing changed (logged as an error).</summary>
    PlanRowMissing,

    /// <summary>A state the mapping doesn't cover (logged as a warning): nothing changed.</summary>
    Unhandled,

    /// <summary>#596 (a): the subscription ended at its period end and a saved-card charge follows, so the studio keeps
    /// its plan until the charge's outcome is known (the POK fields are cleared, nothing else changes).</summary>
    PlanKept,
}

/// <summary>Who is applying POK's state. <paramref name="EventId"/> (event-driven calls only) keys the revenue rows
/// (R10); <paramref name="FailedAt"/> is the failed event's time, used as <see cref="Subscription.PastDueSince"/>.
/// <paramref name="ScheduledChange"/> (W1 S4c): the owner's downgrade, stored as the pending plan when POK's period-end
/// cancel is applied (only then, and in the same transaction). <paramref name="EndedNow"/> (S5B-A): TattooOS itself asked
/// POK to end the subscription now (an admin's cancel, a suspension, the owner's immediate cancel), so its end is never
/// mistaken for the period end, however close to it, and no period-end charge follows it.</summary>
public sealed record PokSyncSource(
    string Name, string? EventId = null, DateTime? FailedAt = null, PokScheduledChange? ScheduledChange = null,
    bool EndedNow = false);

/// <summary>W1 S4c (S4-4): the plan a POK card plan moves to at its period end (a downgrade, or yearly → monthly).</summary>
/// <param name="Charge">S4-auto / S5b: what the owner is told about the new plan's price when it differs from a plain
/// downgrade (a saved-card charge at the period end, or the step-up to the standard price); null = as before.</param>
public sealed record PokScheduledChange(Guid PlanId, BillingInterval Interval, PokChargeNotice? Charge = null);

/// <summary>S4-auto / S5b: the price of the plan that follows the period end, and whether the saved card is charged
/// for it then (<paramref name="Automatic"/>) or the owner confirms it with a card.</summary>
public sealed record PokChargeNotice(PokPeriodEndChargeKind Kind, decimal Amount, string Currency, bool Automatic);

public sealed record PokSyncResult(PokSyncOutcome Outcome, Guid StudioId, Guid? SubscriptionId)
{
    public bool StatusChanged => Outcome is PokSyncOutcome.Activated or PokSyncOutcome.PastDue
        or PokSyncOutcome.Recovered or PokSyncOutcome.DroppedToFree or PokSyncOutcome.PlanKept;
}

/// <summary>
/// The one method that maps a POK subscription, as POK's GET reports it now, onto the studio's
/// <see cref="Subscription"/> row (W1 S3, rulings R1–R8). Every path calls it: the event job, the reconciliation job's
/// stale check, the owner's retry, the admin re-sync. Events can arrive twice and out of order, so the decision is
/// always made from POK's current state, never from the event that triggered the call.
/// <para>Runs under <see cref="IAppDbContext.ClaimSubscriptionAsync"/> (row lock) and re-reads the row inside it, so two
/// callers on one studio serialise and the second sees the first one's commit. Callers must not have the row tracked
/// (read it with AsNoTracking). First activations go through <see cref="PokActivation.ActivateAsync"/>, unchanged; its
/// own claim joins this one's transaction.</para>
/// <para>Platform scope: <see cref="Subscription"/> and <see cref="PokSubscriptionPlan"/> carry no tenant query filter, so
/// no <c>IgnoreQueryFilters()</c>. Logs ids only (POK ids by prefix).</para>
/// </summary>
public class PokSubscriptionSync(
    IAppDbContext db,
    ISubscriptionAccessService subscriptionAccess,
    INotificationService notifications,
    TimeProvider clock,
    ILogger<PokSubscriptionSync> logger,
    ISavedCardPlanChange? savedCard = null)
{
    public const string Active = "active";
    public const string PastDueStatus = "past_due";
    public const string Pending = "pending";
    public const string Trialing = "trialing";
    public const string Canceled = "canceled";
    public const string Unpaid = "unpaid";
    public const string Expired = "expired";

    public async Task<PokSyncResult> ApplyAsync(Guid studioId, PokSubscriptionInfo pok, PokSyncSource source, CancellationToken ct)
    {
        string pokPrefix = PokIds.Prefix(pok.Id);
        switch (pok.Status)
        {
            case Pending:
                return new PokSyncResult(PokSyncOutcome.NoChange, studioId, null);
            case Trialing:
                logger.LogWarning("POK subscription {PokSubscriptionPrefix} of studio {StudioId} is trialing; TattooOS sells no POK trials, nothing changed",
                    pokPrefix, studioId);
                return new PokSyncResult(PokSyncOutcome.Unhandled, studioId, null);
            case Active or PastDueStatus or Canceled or Unpaid or Expired:
                break;
            default:
                logger.LogWarning("POK subscription {PokSubscriptionPrefix} of studio {StudioId} has unknown status {PokStatus}; nothing changed",
                    pokPrefix, studioId, pok.Status);
                return new PokSyncResult(PokSyncOutcome.Unhandled, studioId, null);
        }

        PendingEmail? email = null;
        PokSyncResult result;

        await using (IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, ct))
        {
            Subscription? subscription = await db.Subscriptions
                .Include(s => s.Studio)
                .Include(s => s.Plan)
                .FirstOrDefaultAsync(s => s.StudioId == studioId, ct);
            if (subscription is null || subscription.PokSubscriptionId != pok.Id)
            {
                logger.LogWarning("POK sync skipped for studio {StudioId}: POK subscription {PokSubscriptionPrefix} is not the stored one",
                    studioId, pokPrefix);
                return new PokSyncResult(PokSyncOutcome.NotCurrent, studioId, subscription?.Id);
            }

            PokSubscriptionPlan? plan = subscription.PokSubscriptionPlanId is { } planRowId
                ? await db.PokSubscriptionPlans.FirstOrDefaultAsync(p => p.Id == planRowId, ct)
                : null;
            if (plan is null)
            {
                logger.LogError("POK sync skipped for studio {StudioId}: the stored POK plan row is missing", studioId);
                return new PokSyncResult(PokSyncOutcome.PlanRowMissing, studioId, subscription.Id);
            }

            DateTime now = clock.GetUtcNow().UtcDateTime;
            bool activated = IsActivatedOn(subscription, plan, pok);
            PokSyncOutcome outcome;

            // #596 (e): POK's period-end flag arrives (by event or a later read) for an end the launch-offer step-up
            // asked for, but the save after POK's answer failed. It is the step-up's change, not the owner's
            // cancellation: the same plan is stored as pending and the email is the step-up's.
            if (pok.CancelAtPeriodEnd && !subscription.CancelAtPeriodEnd && source.ScheduledChange is null
                && await StepUpEndRequestedAsync(subscription, pok, ct) is { } stepUpChange)
            {
                source = source with { ScheduledChange = stepUpChange };
            }

            switch (pok.Status)
            {
                case Active when !activated:
                    PokActivationResult activation = await PokActivation.ActivateAsync(db, studioId, pok, clock, source.Name, logger, ct);
                    outcome = activation.Outcome switch
                    {
                        PokActivationOutcome.Activated => PokSyncOutcome.Activated,
                        PokActivationOutcome.AlreadyActive => PokSyncOutcome.AlreadyActive,
                        _ => PokSyncOutcome.NotCurrent,
                    };
                    break;

                case Active when subscription.Status == SubscriptionStatus.PastDue:
                    // R4: the failed renewal was paid (POK retry, the owner's retry, or POK's portal).
                    MrrAmount recoveredMrr = MrrRules.Billed(subscription);
                    subscription.Status = SubscriptionStatus.Active;
                    subscription.PastDueSince = null;
                    subscription.PokNextRetryAt = null; // S4-8: nothing left to retry
                    if (pok.CurrentPeriodEnd is { } recoveredEnd && recoveredEnd > subscription.CurrentPeriodEnd)
                        subscription.CurrentPeriodEnd = recoveredEnd;
                    email = SyncCancelAtPeriodEnd(subscription, pok, source);
                    RevenueEventRecorder.Record(db, subscription, recoveredMrr, recoveredMrr, RevenueEventType.Recovered,
                        source.Name, LedgerKey(source), now);
                    outcome = PokSyncOutcome.Recovered;
                    break;

                case Active:
                    // Active on this subscription: take a later period (renewal) and POK's period-end cancel flag.
                    bool extended = pok.CurrentPeriodEnd is { } end && end > subscription.CurrentPeriodEnd;
                    if (extended)
                        subscription.CurrentPeriodEnd = pok.CurrentPeriodEnd!.Value;
                    subscription.PokNextRetryAt = null; // S4-8: an active subscription has no retry pending
                    email = SyncCancelAtPeriodEnd(subscription, pok, source);
                    outcome = email is not null ? PokSyncOutcome.CancelScheduled
                        : extended ? PokSyncOutcome.PeriodExtended
                        : PokSyncOutcome.AlreadyActive;
                    break;

                case PastDueStatus when activated && subscription.Status == SubscriptionStatus.Active:
                    // R3: access is kept for a POK-billed studio (TenantMiddleware, KeepsAccessWhenPastDue).
                    MrrAmount pastDueMrr = MrrRules.Billed(subscription);
                    subscription.Status = SubscriptionStatus.PastDue;
                    subscription.PastDueSince ??= source.FailedAt ?? now;
                    email = SyncCancelAtPeriodEnd(subscription, pok, source);
                    RevenueEventRecorder.Record(db, subscription, pastDueMrr, pastDueMrr, RevenueEventType.PastDue,
                        source.Name, LedgerKey(source), now);
                    outcome = PokSyncOutcome.PastDue;
                    break;

                case PastDueStatus when activated:
                    email = SyncCancelAtPeriodEnd(subscription, pok, source);
                    outcome = email is not null ? PokSyncOutcome.CancelScheduled : PokSyncOutcome.NoChange;
                    break;

                case PastDueStatus:
                    // Paid on POK but never activated here, and the renewal failed: activation needs "active", so wait.
                    logger.LogWarning("POK subscription {PokSubscriptionPrefix} of studio {StudioId} is past due but never activated here; nothing changed",
                        pokPrefix, studioId);
                    outcome = PokSyncOutcome.Unhandled;
                    break;

                case Canceled or Unpaid or Expired when activated:
                    // R6 (R8 for expired): POK has stopped billing, so the studio drops to Free at once.
                    if (pok.Status == Expired)
                        logger.LogWarning("POK subscription {PokSubscriptionPrefix} of studio {StudioId} expired: fixed-length plans are S5's; treated as cancelled",
                            pokPrefix, studioId);
                    // W1 S4c: a scheduled change keeps its plan through the drop, so Billing can offer "confirm with
                    // your card" (FreePlanState clears it for every other path).
                    PokScheduledChange? keptChange = subscription is { CancelAtPeriodEnd: true, PendingPlanId: { } pendingPlan }
                        ? new PokScheduledChange(pendingPlan, subscription.PendingBillingInterval ?? BillingInterval.Monthly)
                        : null;
                    // #596 (e): the step-up's own end, never recorded here because the database failed right after
                    // POK accepted it: the same plan follows, as the step-up meant.
                    if (keptChange is null && pok.Status == Canceled)
                        keptChange = await StepUpEndRequestedAsync(subscription, pok, ct);

                    // S4-auto: a saved-card charge scheduled for this period end. No such row exists while the switch
                    // has always been off. A subscription that ended unpaid, one TattooOS asked POK to end now (an
                    // admin's cancel, a suspension: S5B-A, however close to the period end), or one that ended well
                    // before its period end (cancelled in POK Business) is never followed by a charge: the row is
                    // closed here. Otherwise, while the switch is on, the job charges within minutes and sends the
                    // email that fits the outcome, so "confirm with your card" is not sent first.
                    bool chargeFollows = false;
                    PokPeriodEndCharge? scheduledCharge = await db.PokPeriodEndCharges.FirstOrDefaultAsync(
                        c => c.StudioId == studioId && c.Status == PokPeriodEndChargeStatus.Scheduled && c.ChargeAttemptedAt == null, ct);
                    if (scheduledCharge is not null)
                    {
                        if (source.EndedNow || keptChange is null || pok.Status != Canceled
                            || now < scheduledCharge.DueAt.AddHours(-PokPeriodEndCharger.EarlyEndToleranceHours))
                        {
                            scheduledCharge.Status = PokPeriodEndChargeStatus.Superseded;
                            scheduledCharge.Outcome = source.EndedNow ? PokPeriodEndCharger.SkippedCancelled
                                : pok.Status == Canceled ? "EndedBeforePeriodEnd"
                                : "Ended_" + pok.Status;
                            scheduledCharge.ClosedAt = now;
                        }
                        else if (savedCard?.Enabled == true)
                        {
                            chargeFollows = true;
                        }
                        else
                        {
                            // Switched off since it was scheduled: no charge days later; the owner confirms the plan.
                            scheduledCharge.Status = PokPeriodEndChargeStatus.Superseded;
                            scheduledCharge.Outcome = "SwitchedOff";
                            scheduledCharge.ClosedAt = now;
                        }
                    }

                    if (chargeFollows)
                    {
                        // #596 (a): no Free window before the charge. The studio keeps its plan (and access) until the
                        // charge's outcome is known; the job ends this hold within 24 hours of the period end, by the
                        // new plan, by the retries of (b), or by Free. Only the ended subscription's POK fields go.
                        subscription.Status = SubscriptionStatus.Active;
                        subscription.CancelAtPeriodEnd = false;
                        subscription.PastDueSince = null;
                        subscription.PokNextRetryAt = null;
                        subscription.PokSubscriptionId = null;
                        subscription.PokSubscriptionPlanId = null;
                        subscription.PokMerchantId = null;
                        subscription.PendingPlanId = keptChange!.PlanId;
                        subscription.PendingBillingInterval = keptChange.Interval;
                        scheduledCharge!.PlanKeptAt = now;
                        outcome = PokSyncOutcome.PlanKept;
                        break;
                    }

                    Guid freePlanId = await FreePlanState.FindPlanIdAsync(db, ct);
                    MrrAmount mrrBefore = MrrRules.Billed(subscription);
                    // Recorded before the move, so the churn row names the plan the studio left. Always written: a
                    // plan in a currency that isn't counted reads 0 before and after, and its end must still be recorded.
                    RevenueEventRecorder.Record(db, subscription, mrrBefore, MrrAmount.None, RevenueEventType.Churn,
                        source.Name, LedgerKey(source), now, recordWhenUnchanged: true);
                    FreePlanState.Apply(subscription, freePlanId, now, pokSubscriptionEnded: true);
                    if (keptChange is not null)
                    {
                        subscription.PendingPlanId = keptChange.PlanId;
                        subscription.PendingBillingInterval = keptChange.Interval;
                    }

                    email = keptChange is not null && pok.Status == Canceled
                        ? (chargeFollows ? null : PendingEmail.PlanReady(keptChange))
                        : PendingEmail.NowOnFree(pok.Status switch
                        {
                            Unpaid => PokFreeDropReason.PaymentsFailed,
                            Expired => PokFreeDropReason.Ended,
                            _ => PokFreeDropReason.Cancelled,
                        });
                    outcome = PokSyncOutcome.DroppedToFree;
                    break;

                default:
                    // R7: a checkout that never activated the studio ended. Forget it; a trial keeps its trial.
                    subscription.PokSubscriptionId = null;
                    subscription.PokSubscriptionPlanId = null;
                    subscription.PokMerchantId = null;
                    outcome = PokSyncOutcome.PendingCheckoutEnded;
                    break;
            }

            await db.SaveChangesAsync(ct); // a no-op when nothing changed (or activation already saved)
            await claim.CommitAsync(ct);

            result = new PokSyncResult(outcome, studioId, subscription.Id);

            if (result.StatusChanged)
                await subscriptionAccess.InvalidateCacheAsync(studioId, ct);

            if (email is not null)
            {
                // After the commit, so a rolled-back change never sends; once per transition, so a duplicate event
                // (which finds the row already moved) sends nothing.
                await SendAsync(subscription, email, now, ct);
                await db.SaveChangesAsync(ct);
            }
        }

        logger.LogInformation("POK sync for studio {StudioId}, subscription {SubscriptionId}, POK subscription {PokSubscriptionPrefix} ({PokStatus}) via {Source}: {Outcome}",
            studioId, result.SubscriptionId, pokPrefix, pok.Status, source.Name, result.Outcome);
        return result;
    }

    /// <summary>
    /// #596 (a)/(b): ends a plan kept for a period-end charge. The studio moves to Free now (churn recorded then), the
    /// new plan stays pending so Billing offers "Confirm with your card", and the stored POK subscription (the unpaid
    /// checkout, if any) is kept, so paying it still activates the studio. Nothing changes, and false is returned, when
    /// the studio already pays on its stored POK plan row, is already on Free, or is not active. No email: the caller
    /// sends the one that fits. Runs under the studio's subscription lock (joins the caller's).
    /// </summary>
    public async Task<bool> ReleaseHeldPlanAsync(Guid studioId, string sourceName, CancellationToken ct)
    {
        await using (IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, ct))
        {
            Subscription? subscription = await db.Subscriptions.FirstOrDefaultAsync(s => s.StudioId == studioId, ct);
            PokSubscriptionPlan? stored = subscription?.PokSubscriptionPlanId is { } planRowId
                ? await db.PokSubscriptionPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == planRowId, ct)
                : null;
            if (subscription is not { Status: SubscriptionStatus.Active or SubscriptionStatus.PastDue, BilledUnitAmount: > 0m }
                || PokSubscriptionStates.BilledBy(subscription, stored) == nameof(BillingProvider.Pok))
                return false;

            DateTime now = clock.GetUtcNow().UtcDateTime;
            Guid freePlanId = await FreePlanState.FindPlanIdAsync(db, ct);
            MrrAmount mrrBefore = MrrRules.Billed(subscription);
            Guid? pendingPlan = subscription.PendingPlanId;
            BillingInterval? pendingInterval = subscription.PendingBillingInterval;
            RevenueEventRecorder.Record(db, subscription, mrrBefore, MrrAmount.None, RevenueEventType.Churn,
                sourceName, null, now, recordWhenUnchanged: true);
            FreePlanState.Apply(subscription, freePlanId, now, pokSubscriptionEnded: false);
            subscription.PendingPlanId = pendingPlan;
            subscription.PendingBillingInterval = pendingInterval;
            await db.SaveChangesAsync(ct);
            await claim.CommitAsync(ct);
        }

        await subscriptionAccess.InvalidateCacheAsync(studioId, ct);
        logger.LogInformation("POK period-end charge: the plan kept for studio {StudioId} ended, the studio is on Free with its new plan pending ({Source})",
            studioId, sourceName);
        return true;
    }

    /// <summary>
    /// S5B-A: TattooOS asked POK to end <paramref name="endedPokSubscriptionId"/> now (an admin's cancel, a suspension,
    /// the owner's immediate cancel). A period-end charge scheduled from it and not yet asked of POK is closed, never
    /// charged, and a plan kept for it ends (Free with the new plan pending, no email: the action is its own notice).
    /// Normally <see cref="ApplyAsync"/> has closed it already (<see cref="PokSyncSource.EndedNow"/>); this covers POK's
    /// canceled event being applied first. A charge already asked of POK is the job's to settle. Returns whether a charge
    /// was closed. Runs under the studio's subscription lock; ids only in the log.
    /// </summary>
    public async Task<bool> StopScheduledChargeAsync(Guid studioId, string endedPokSubscriptionId, string sourceName, CancellationToken ct)
    {
        bool released = false;
        Guid chargeId;
        await using (IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, ct))
        {
            PokPeriodEndCharge? charge = await db.PokPeriodEndCharges.FirstOrDefaultAsync(c => c.StudioId == studioId
                && c.Status == PokPeriodEndChargeStatus.Scheduled && c.ChargeAttemptedAt == null
                && c.SourcePokSubscriptionId == endedPokSubscriptionId, ct);
            if (charge is null)
                return false;

            DateTime now = clock.GetUtcNow().UtcDateTime;
            chargeId = charge.Id;
            charge.Status = PokPeriodEndChargeStatus.Superseded;
            charge.Outcome = PokPeriodEndCharger.SkippedCancelled;
            charge.ClosedAt = now;
            await db.SaveChangesAsync(ct);
            if (charge.PlanKeptAt is not null)
                released = await ReleaseHeldPlanAsync(studioId, sourceName, ct);
            await claim.CommitAsync(ct);
            db.PokPeriodEndCharges.Entry(charge).State = EntityState.Detached;
            if (db.Subscriptions.Local.FirstOrDefault(s => s.StudioId == studioId) is { } tracked)
                db.Subscriptions.Entry(tracked).State = EntityState.Detached;
        }

        logger.LogWarning("POK period-end charge {ChargeId} of studio {StudioId} closed without a charge: its subscription was ended now ({Source}); kept plan ended {Released}",
            chargeId, studioId, sourceName, released);
        return true;
    }

    /// <summary>
    /// #596 (e): the change a launch-offer step-up meant when it asked POK to end this offer subscription (its
    /// <see cref="LaunchOfferStepUp.EndRequestedAt"/> is set and it is still waiting), or null. The same plan follows, at
    /// the standard price the notice named; charged to the saved card when that route applies.
    /// </summary>
    private async Task<PokScheduledChange?> StepUpEndRequestedAsync(Subscription subscription, PokSubscriptionInfo pok, CancellationToken ct)
    {
        LaunchOfferStepUp? stepUp = await db.LaunchOfferStepUps.AsNoTracking().FirstOrDefaultAsync(s =>
            s.SubscriptionId == subscription.Id && s.State == LaunchOfferStepUpState.Notified
            && s.EndRequestedAt != null && s.PokSubscriptionId == pok.Id, ct);
        if (stepUp is null)
            return null;

        PokSubscriptionPlan? offer = await db.PokSubscriptionPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == stepUp.OfferPokSubscriptionPlanId, ct);
        if (offer is null)
            return null;
        PokSubscriptionPlan? standard = await db.PokSubscriptionPlans.AsNoTracking()
            .FirstOrDefaultAsync(p => p.Id == stepUp.StandardPokSubscriptionPlanId, ct);
        bool automatic = standard is not null
            && PokPeriodEndCharger.Applies(savedCard?.Enabled == true, subscription.PokMerchantId, standard);

        logger.LogWarning("POK sync for studio {StudioId}, subscription {SubscriptionId}: the end of {PokSubscriptionPrefix} was asked for by the launch-offer step-up and not recorded then; the same plan follows",
            subscription.StudioId, subscription.Id, PokIds.Prefix(pok.Id));
        return new PokScheduledChange(offer.PlanId, offer.BillingInterval,
            new PokChargeNotice(PokPeriodEndChargeKind.StepUp, stepUp.StandardAmount, stepUp.Currency, automatic));
    }

    /// <summary>
    /// The row was activated on this POK subscription: it is billed on the stored POK plan row and POK has charged at
    /// least once. The charge count tells a paid subscription from a checkout that ended unpaid (R6 vs R7), whatever
    /// the row's own plan says (a cash studio on the same plan and amount must never be dropped by a dead checkout).
    /// </summary>
    internal static bool IsActivatedOn(Subscription subscription, PokSubscriptionPlan plan, PokSubscriptionInfo pok) =>
        subscription.Status is SubscriptionStatus.Active or SubscriptionStatus.PastDue
        && pok.CyclesCompleted >= 1
        && IsBilledOn(subscription, plan);

    /// <summary>The row is billed on this POK plan row: same plan, interval, amount and currency.</summary>
    public static bool IsBilledOn(Subscription subscription, PokSubscriptionPlan plan) =>
        subscription.PlanId == plan.PlanId
        && subscription.BillingInterval == plan.BillingInterval
        && subscription.BilledUnitAmount == plan.Amount
        && string.Equals(subscription.BilledCurrency, plan.Currency, StringComparison.OrdinalIgnoreCase);

    private static string? LedgerKey(PokSyncSource source) => source.EventId is { } id ? "pok:" + id : null;

    /// <summary>Copies POK's period-end cancel flag; returns the confirmation email when it has just turned on (R9). W1 S4c:
    /// with the owner's downgrade in <paramref name="source"/>, the new plan is stored as pending in the same change and
    /// the email says the plan changes, not that it ends.</summary>
    private static PendingEmail? SyncCancelAtPeriodEnd(Subscription subscription, PokSubscriptionInfo pok, PokSyncSource source)
    {
        bool newlyScheduled = pok.CancelAtPeriodEnd && !subscription.CancelAtPeriodEnd;
        subscription.CancelAtPeriodEnd = pok.CancelAtPeriodEnd;
        if (!newlyScheduled)
            return null;

        DateTime endsOn = pok.CurrentPeriodEnd ?? subscription.CurrentPeriodEnd;
        if (source.ScheduledChange is not { } change)
            return PendingEmail.CancelScheduled(endsOn);

        subscription.PendingPlanId = change.PlanId;
        subscription.PendingBillingInterval = change.Interval;
        return PendingEmail.ChangeScheduled(endsOn, change);
    }

    private async Task SendAsync(Subscription subscription, PendingEmail email, DateTime now, CancellationToken ct)
    {
        Studio studio = subscription.Studio;
        string planName = subscription.Plan?.Name ?? "current";
        string newPlan = email.Change is { } change
            ? PokBillingEmails.PlanLabel(PokPlanCatalog.TierName(change.PlanId) ?? "new", change.Interval)
            : string.Empty;
        switch (email.Kind)
        {
            case PendingEmailKind.CancelScheduled:
                await PokBillingEmails.SendAsync(db, notifications, studio,
                    PokBillingEmails.CancellationScheduledSubject(planName, email.EndsOn!.Value, studio.Timezone),
                    PokBillingEmails.CancellationScheduledBody(studio.Name, planName, email.EndsOn!.Value, studio.Timezone,
                        await CancelNowRefundAsync(subscription, now, ct)),
                    now, logger, "cancellation-scheduled", ct);
                break;
            case PendingEmailKind.ChangeScheduled when email.Change?.Charge is { } charge:
                // S4-auto / S5b: the amount and the date, before anything is charged.
                await PokBillingEmails.SendAsync(db, notifications, studio,
                    PokBillingEmails.ScheduledChargeSubject(newPlan, email.EndsOn!.Value, charge),
                    PokBillingEmails.ScheduledChargeBody(studio.Name, planName, newPlan, email.EndsOn!.Value, charge),
                    now, logger, "plan-change-scheduled", ct);
                break;
            case PendingEmailKind.ChangeScheduled:
                await PokBillingEmails.SendAsync(db, notifications, studio,
                    PokBillingEmails.PlanChangeScheduledSubject(newPlan, email.EndsOn!.Value),
                    PokBillingEmails.PlanChangeScheduledBody(studio.Name, planName, newPlan, email.EndsOn!.Value),
                    now, logger, "plan-change-scheduled", ct);
                break;
            case PendingEmailKind.PlanReady:
                await PokBillingEmails.SendAsync(db, notifications, studio,
                    PokBillingEmails.PlanReadySubject(newPlan), PokBillingEmails.PlanReadyBody(studio.Name, newPlan),
                    now, logger, "plan-ready", ct);
                break;
            default:
                await PokBillingEmails.SendAsync(db, notifications, studio,
                    PokBillingEmails.NowOnFreeSubject,
                    PokBillingEmails.NowOnFreeBody(studio.Name, email.Reason),
                    now, logger, "now-on-free", ct);
                break;
        }
    }

    /// <summary>RUN8 YRCX1: for a yearly plan, today's §8(b) formula refund (the quote the owner gets by cancelling in
    /// TattooOS now), formatted; null for a monthly plan, a refund of 0 (from month 10), or one that can't be worked out.
    /// The same calculation as the cancel itself (<see cref="CancellationQuotes.PokYearlyQuote"/> on the latest charge).</summary>
    private async Task<string?> CancelNowRefundAsync(Subscription subscription, DateTime now, CancellationToken ct)
    {
        if (subscription.BillingInterval != BillingInterval.Yearly)
            return null;
        SubscriptionInvoicePayment? charge = await CancellationQuotes.LatestPokChargeAsync(db, subscription.Id, ct);
        return CancellationQuotes.PokYearlyQuote(charge, now) is { RefundAmount: > 0m } quote
            ? MoneyText.Format(quote.RefundAmount, charge!.Currency)
            : null;
    }

    private enum PendingEmailKind { CancelScheduled, ChangeScheduled, NowOnFree, PlanReady }

    private sealed record PendingEmail(
        PendingEmailKind Kind, DateTime? EndsOn, PokFreeDropReason Reason, PokScheduledChange? Change)
    {
        public static PendingEmail CancelScheduled(DateTime endsOn) => new(PendingEmailKind.CancelScheduled, endsOn, default, null);
        public static PendingEmail ChangeScheduled(DateTime endsOn, PokScheduledChange change) =>
            new(PendingEmailKind.ChangeScheduled, endsOn, default, change);
        public static PendingEmail NowOnFree(PokFreeDropReason reason) => new(PendingEmailKind.NowOnFree, null, reason, null);
        public static PendingEmail PlanReady(PokScheduledChange change) =>
            new(PendingEmailKind.PlanReady, null, PokFreeDropReason.Cancelled, change);
    }
}
