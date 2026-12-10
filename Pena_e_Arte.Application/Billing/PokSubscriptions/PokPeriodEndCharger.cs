using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>What one charge scheduled for a period end came to in this run.</summary>
public enum PokPeriodEndOutcome
{
    /// <summary>Nothing to do yet: not due, the old subscription has not ended, POK can't be read, or another worker has it.</summary>
    Waiting,
    /// <summary>The saved card paid and the studio is on the new plan.</summary>
    Charged,
    /// <summary>Not charged and nothing left to try: Free, "Confirm with your card", and an email.</summary>
    FellBack,
    /// <summary>The row was closed without a charge and without an email (stopped, superseded, already closed).</summary>
    Closed,
    /// <summary>#596 (b): not charged this time; the studio keeps its plan and the next step (day 1, 3 or 7) is set.</summary>
    Retrying,
}

public sealed record PokPeriodEndRun(int Due, int Charged, int FellBack, int Waiting, int Closed, int Retrying = 0);

/// <summary>
/// S4-auto: pays a plan scheduled for a period end (<see cref="PokPeriodEndCharge"/>: a downgrade, or the S5b step-up)
/// with the saved card, with nobody present. Called by the recurring job; dormant behind
/// <see cref="ISavedCardPlanChange"/> (the command checks the switch).
/// <para><b>One charge or none per attempt, and never two for one period.</b></para>
/// <list type="number">
/// <item>Nothing happens before <see cref="PokPeriodEndCharge.DueAt"/>, and nothing while the old POK subscription is
/// still the studio's: its end is applied first by the one sync every path uses. <b>#596 (a):</b> the studio keeps its
/// plan then (<see cref="PokSyncOutcome.PlanKept"/>, <see cref="PokPeriodEndCharge.PlanKeptAt"/>), never Free, until the
/// charge's outcome is known, at most <see cref="OverdueAfterHours"/> hours after the period end. A subscription that
/// ended early or unpaid closes the row there, uncharged.</item>
/// <item>Under the studio's subscription lock the row and the studio are checked again: still scheduled, the same plan
/// still pending, no other checkout, the agreed price unchanged. Then the new POK subscription is created and stored
/// (as a checkout stores it), and <see cref="PokPeriodEndCharge.ChargeAttemptedAt"/> is committed.</item>
/// <item>One call asks POK to charge, with the lock held. A run that finds the attempt already recorded never calls
/// again: it only reads POK's state (and leaves a fresh attempt alone for <see cref="SettleMinutes"/>).</item>
/// <item>Only "active" is believed. Active: the same activation as a paid checkout, then "Completed". Anything else,
/// or no outcome within the 24 hours, is a failure.</item>
/// <item><b>#596 (b):</b> after a failure the row is <c>Retrying</c>: the studio keeps its plan (access kept, as past
/// due) and on days 1, 3 and 7 (<see cref="RetryDays"/>) the card is tried again (one attempt per step, POK's state read
/// first, so a charge that went through is never made twice), or, when the agreed price can no longer be sold, the
/// owner is only asked to confirm the plan with a card. Each step emails the owner. Success at any step completes the
/// row; after day 7 the studio moves to Free with the plan pending and "Confirm with your card".</item>
/// </list>
/// <para><b>S5B-A:</b> a charge is never made for an account that was ended or paused since it was scheduled. An end
/// TattooOS asked POK for (an admin's cancel, a suspension) closes the row when it is applied
/// (<see cref="PokSyncSource.EndedNow"/>), and every check under the lock, the last one immediately before POK is asked,
/// re-reads the subscription and the studio: cancelled, suspended or gone closes the row "Skipped..." without a charge
/// and without an email. An account ended after POK was asked (in flight) is not undone here: POK's state decides, the
/// studio is billed on POK again, an Error is logged, and the admin's cancel on POK records the refund.</para>
/// <para>The payment row is written by the <c>subscription.charged</c> event alone, as for every POK charge. Platform
/// scope: no tenant query filter on these tables. Logs ids only (POK ids by prefix).</para>
/// </summary>
public class PokPeriodEndCharger(
    IAppDbContext db,
    IPokSubscriptionClient pok,
    PokSubscriptionSync sync,
    ILaunchOffer launchOffer,
    INotificationService notifications,
    TimeProvider clock,
    ILogger<PokPeriodEndCharger> logger)
{
    public const string Source = "PokPeriodEndCharge";

    /// <summary>The audit log's actor role for what this job settles with nobody present.</summary>
    public const string AuditActorRole = "billing-job";

    /// <summary>How long a recorded charge attempt is left alone before a later run reads POK's state.</summary>
    public const int SettleMinutes = 5;

    /// <summary>A subscription that ended more than this long before <see cref="PokPeriodEndCharge.DueAt"/> did not
    /// end at its period end (cancelled in POK Business, say): its scheduled charge is dropped. An end TattooOS asked
    /// for (an admin's cancel, a suspension) drops it whatever the hour (S5B-A, <see cref="PokSyncSource.EndedNow"/>).</summary>
    public const int EarlyEndToleranceHours = 1;

    /// <summary>S5B-A: the outcome of a charge closed because the subscription was cancelled (by an admin or the owner)
    /// or ended now at TattooOS's request since the charge was scheduled. Never charged; no email.</summary>
    public const string SkippedCancelled = "SkippedCancelled";

    /// <summary>S5B-A: closed because the studio was suspended since the charge was scheduled.</summary>
    public const string SkippedSuspended = "SkippedSuspended";

    /// <summary>S5B-A: closed because the studio or its subscription is gone.</summary>
    public const string SkippedDeleted = "SkippedDeleted";

    private static bool IsSkipped(string code) => code is SkippedCancelled or SkippedSuspended or SkippedDeleted;

    /// <summary>#596 (a): the longest the studio keeps its plan after <see cref="PokPeriodEndCharge.DueAt"/> while the
    /// charge's outcome is unknown. A charge not started by then is never started, and one with no outcome by then is
    /// failed: both go to the retries of (b).</summary>
    public const int OverdueAfterHours = 24;

    /// <summary>#596 (b): the retry days after a failed period-end charge, POK's own dunning rhythm. After the last
    /// one the studio drops to Free.</summary>
    public static readonly IReadOnlyList<int> RetryDays = [1, 3, 7];

    /// <summary>When retry step <paramref name="step"/> (1-based) is due.</summary>
    public static DateTime RetryStepAt(DateTime failedAt, int step) => failedAt.AddDays(RetryDays[step - 1]);

    /// <summary>#596 (b): the studio keeps its plan until the last retry day at the latest.</summary>
    public static DateTime KeptUntil(DateTime failedAt) => RetryStepAt(failedAt, RetryDays.Count);

    /// <summary>A period-end charge is offered and scheduled only when the switch is on and the new plan row is under
    /// the merchant that holds the current subscription (a saved card belongs to its merchant).</summary>
    public static bool Applies(bool enabled, string? currentMerchant, PokSubscriptionPlan newPlan) =>
        enabled && currentMerchant is not null
        && string.Equals(newPlan.PokMerchantId, currentMerchant, StringComparison.Ordinal);

    /// <summary>Scheduled or retrying: the job still has work on it.</summary>
    public static bool IsOpen(PokPeriodEndChargeStatus status) =>
        status is PokPeriodEndChargeStatus.Scheduled or PokPeriodEndChargeStatus.Retrying;

    public async Task<PokPeriodEndRun> RunDueAsync(CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        List<Guid> due = await db.PokPeriodEndCharges.AsNoTracking()
            .Where(c => (c.Status == PokPeriodEndChargeStatus.Scheduled && c.DueAt <= now)
                || (c.Status == PokPeriodEndChargeStatus.Retrying && c.NextRetryAt != null && c.NextRetryAt <= now))
            .OrderBy(c => c.DueAt)
            .Select(c => c.Id)
            .ToListAsync(ct);

        int charged = 0, fellBack = 0, waiting = 0, closed = 0, retrying = 0;
        foreach (Guid id in due)
        {
            PokPeriodEndOutcome outcome;
            try
            {
                outcome = await ProcessAsync(id, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One studio's failure never stops the others; the row is still open and the next run reads it again.
                logger.LogError("POK period-end charge {ChargeId} failed this run ({ErrorType}); left for the next run", id, ex.GetType().Name);
                outcome = PokPeriodEndOutcome.Waiting;
            }

            switch (outcome)
            {
                case PokPeriodEndOutcome.Charged: charged++; break;
                case PokPeriodEndOutcome.FellBack: fellBack++; break;
                case PokPeriodEndOutcome.Closed: closed++; break;
                case PokPeriodEndOutcome.Retrying: retrying++; break;
                default: waiting++; break;
            }
        }

        return new PokPeriodEndRun(due.Count, charged, fellBack, waiting, closed, retrying);
    }

    /// <summary>
    /// #596: the switch was turned off while studios were keeping their plan for a charge (a) or its retries (b). Nothing
    /// is charged any more, so each of them moves to Free now with the new plan pending ("Confirm with your card", the
    /// "plan ready" email). No call to POK. Returns how many studios moved; with no such row (always, while the switch
    /// has never been on) it reads one query and does nothing.
    /// </summary>
    public async Task<int> ReleaseHeldAsync(CancellationToken ct)
    {
        List<Guid> held = await db.PokPeriodEndCharges.AsNoTracking()
            .Where(c => (c.Status == PokPeriodEndChargeStatus.Scheduled && c.PlanKeptAt != null)
                || c.Status == PokPeriodEndChargeStatus.Retrying)
            .Select(c => c.Id)
            .ToListAsync(ct);

        int released = 0;
        foreach (Guid id in held)
        {
            try
            {
                bool moved = false;
                Guid studioId;
                PokPeriodEndCharge? peek = await db.PokPeriodEndCharges.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
                if (peek is null)
                    continue;
                studioId = peek.StudioId;
                await using (IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, ct))
                {
                    PokPeriodEndCharge? charge = await db.PokPeriodEndCharges.FirstOrDefaultAsync(c => c.Id == id, ct);
                    if (charge is null || !IsOpen(charge.Status))
                        continue;
                    DateTime now = clock.GetUtcNow().UtcDateTime;
                    Close(charge, PokPeriodEndChargeStatus.Superseded, "SwitchedOff", now);
                    await CloseStepUpAsync(charge, moved: false, now, ct);
                    await db.SaveChangesAsync(ct);
                    moved = await sync.ReleaseHeldPlanAsync(studioId, Source, ct);
                    await claim.CommitAsync(ct);
                    db.PokPeriodEndCharges.Entry(charge).State = EntityState.Detached;
                }

                logger.LogWarning("POK period-end charge {ChargeId} of studio {StudioId}: switched off while the plan was kept; closed, studio moved to Free {Moved}",
                    id, studioId, moved);
                if (moved)
                {
                    released++;
                    await SendReleasedEmailAsync(id);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError("POK period-end charge {ChargeId}: ending the kept plan after the switch-off failed ({ErrorType}); left for the next run",
                    id, ex.GetType().Name);
            }
        }

        return released;
    }

    private enum Step { Wait, Closed, FellBack, Retrying, Charge, Settle }

    private sealed record Prepared(Step Step, Guid StudioId, string Merchant, string NewPokSubscriptionId);

    public async Task<PokPeriodEndOutcome> ProcessAsync(Guid chargeId, CancellationToken ct)
    {
        PokPeriodEndCharge? peek = await db.PokPeriodEndCharges.AsNoTracking().FirstOrDefaultAsync(c => c.Id == chargeId, ct);
        if (peek is null || !IsOpen(peek.Status))
            return PokPeriodEndOutcome.Closed;
        if (peek.Status == PokPeriodEndChargeStatus.Retrying)
            return await ProcessRetryAsync(peek, ct);

        Prepared prepared = await PrepareAsync(chargeId, ct);
        switch (prepared.Step)
        {
            case Step.Wait: return PokPeriodEndOutcome.Waiting;
            case Step.Closed: return PokPeriodEndOutcome.Closed;
            case Step.FellBack: return PokPeriodEndOutcome.FellBack;
            case Step.Retrying: return PokPeriodEndOutcome.Retrying;
        }

        PokSavedCardResult? result = null;
        if (prepared.Step == Step.Charge && (result = await ChargeAsync(chargeId, prepared)) is null)
            return PokPeriodEndOutcome.Closed; // S5B-A: the account was ended before POK was asked
        return await SettleAsync(chargeId, prepared, result, ownCharge: true);
    }

    // ── 1. prepare ───────────────────────────────────────────────────────────────────────────────────────────

    private async Task<Prepared> PrepareAsync(Guid chargeId, CancellationToken ct)
    {
        PokPeriodEndCharge? peek = await db.PokPeriodEndCharges.AsNoTracking().FirstOrDefaultAsync(c => c.Id == chargeId, ct);
        if (peek is not { Status: PokPeriodEndChargeStatus.Scheduled })
            return new Prepared(Step.Closed, peek?.StudioId ?? Guid.Empty, string.Empty, string.Empty);
        Prepared wait = new(Step.Wait, peek.StudioId, peek.PokMerchantId, string.Empty);
        if (clock.GetUtcNow().UtcDateTime < peek.DueAt)
            return wait;

        // The old subscription is still the studio's: apply its end first, through the sync every path uses (it keeps
        // the plan, #596 (a)). Nothing is started while POK still reports it running, so one period is never paid twice.
        Subscription? before = await db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(s => s.StudioId == peek.StudioId, ct);
        if (before?.PokSubscriptionId == peek.SourcePokSubscriptionId)
        {
            PokSubscriptionInfo? source = await pok.GetSubscriptionAsync(peek.PokMerchantId, peek.SourcePokSubscriptionId, ct);
            if (source is null || !IsEnded(source.Status))
            {
                logger.LogInformation("POK period-end charge {ChargeId} of studio {StudioId}: the old subscription {PokSubscriptionPrefix} has not ended on POK ({PokStatus}); waiting",
                    chargeId, peek.StudioId, PokIds.Prefix(peek.SourcePokSubscriptionId), source?.Status ?? "not found");
                return wait;
            }

            await sync.ApplyAsync(peek.StudioId, source, new PokSyncSource(Source), ct);
        }

        string? fallbackCode = null;
        bool released = false;
        Prepared next;
        await using (IBookingClaim claim = await db.ClaimSubscriptionAsync(peek.StudioId, ct))
        {
            PokPeriodEndCharge? charge = await db.PokPeriodEndCharges.FirstOrDefaultAsync(c => c.Id == chargeId, ct);
            if (charge is not { Status: PokPeriodEndChargeStatus.Scheduled })
                return new Prepared(Step.Closed, peek.StudioId, peek.PokMerchantId, string.Empty);

            DateTime now = clock.GetUtcNow().UtcDateTime;
            Subscription? row = await db.Subscriptions.FirstOrDefaultAsync(s => s.StudioId == charge.StudioId, ct);
            PokSubscriptionPlan? plan = await db.PokSubscriptionPlans.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == charge.PokSubscriptionPlanId, ct);

            if (row?.PokSubscriptionId is not null && row.PokSubscriptionId == charge.SourcePokSubscriptionId)
                return wait; // the end was not applied (another worker has it): next run

            bool held = charge.PlanKeptAt is not null;
            bool holdOver = held && now > charge.DueAt.AddHours(OverdueAfterHours);
            string? ended = await AccountEndedAsync(row, charge.StudioId, ct);

            if (charge is { ChargeAttemptedAt: { } attempted, NewPokSubscriptionId: { } attemptedOn })
            {
                // POK was (or was about to be) asked once already: never ask again, only read its state, and leave a
                // fresh attempt to the worker that made it. Whatever the studio's row says now, POK's state decides.
                if (!holdOver)
                {
                    return now - attempted < TimeSpan.FromMinutes(SettleMinutes)
                        ? wait
                        : new Prepared(Step.Settle, charge.StudioId, charge.PokMerchantId, attemptedOn);
                }

                // #596 (a): no outcome within 24 hours of the period end: failed. The first retry reads POK's state
                // before anything else, so a charge that did go through is completed then, never made again.
                StartRetrying(charge, "NoOutcome", now);
                await db.SaveChangesAsync(ct);
                await claim.CommitAsync(ct);
                Forget(charge, row);
                logger.LogWarning("POK period-end charge {ChargeId} of studio {StudioId}: no outcome within {Hours} h of the period end; retrying, the plan is kept",
                    chargeId, charge.StudioId, OverdueAfterHours);
                next = new Prepared(Step.Retrying, charge.StudioId, charge.PokMerchantId, attemptedOn);
            }
            else if (Refusal(charge, row, plan, now, held, ended) is { } stop)
            {
                if (stop.Status == PokPeriodEndChargeStatus.Failed && held)
                {
                    // #596 (b): what was agreed can't be charged now (price changed, offer ended, too late): the plan
                    // is kept and the retry days begin (the owner is asked, or the card is tried again).
                    StartRetrying(charge, stop.Code, now);
                    await db.SaveChangesAsync(ct);
                    await claim.CommitAsync(ct);
                    Forget(charge, row);
                    logger.LogWarning("POK period-end charge {ChargeId} of studio {StudioId} not charged ({Outcome}); retrying, the plan is kept",
                        chargeId, charge.StudioId, stop.Code);
                    next = new Prepared(Step.Retrying, charge.StudioId, charge.PokMerchantId, string.Empty);
                }
                else
                {
                    Close(charge, stop.Status, stop.Code, now);
                    Audit(charge);
                    await CloseStepUpAsync(charge, moved: false, now, ct);
                    await db.SaveChangesAsync(ct);
                    // A plan kept for this charge never outlives it: Free with the plan pending, unless the studio
                    // already pays on POK (the owner's own checkout won).
                    released = held && await sync.ReleaseHeldPlanAsync(charge.StudioId, Source, ct);
                    await claim.CommitAsync(ct);
                    Forget(charge, row);
                    logger.LogWarning("POK period-end charge {ChargeId} of studio {StudioId} closed without a charge: {Status} ({Outcome}); kept plan ended {Released}",
                        chargeId, charge.StudioId, stop.Status, stop.Code, released);
                    if (stop.Status == PokPeriodEndChargeStatus.Failed)
                    {
                        fallbackCode = stop.Code;
                        next = new Prepared(Step.FellBack, charge.StudioId, charge.PokMerchantId, string.Empty);
                    }
                    else if (IsSkipped(stop.Code))
                    {
                        // S5B-A: cancelled, suspended or gone. The admin's (or owner's) action is its own notice: no
                        // "plan ready" email, even when a kept plan ended.
                        released = false;
                        next = new Prepared(Step.Closed, charge.StudioId, charge.PokMerchantId, string.Empty);
                    }
                    else
                    {
                        next = new Prepared(released ? Step.FellBack : Step.Closed, charge.StudioId, charge.PokMerchantId, string.Empty);
                    }
                }
            }
            else
            {
                if (charge.NewPokSubscriptionId is null)
                {
                    PokSubscriptionInfo created = await pok.CreateSubscriptionAsync(
                        charge.PokMerchantId, plan!.PokPlanId, charge.StudioId.ToString(),
                        CreatePokSubscriptionCheckoutHandler.CheckoutExpiresAfterMinutes, ct);
                    charge.NewPokSubscriptionId = created.Id;
                    // Stored as a checkout stores it, so the webhook, the return page and "Confirm with your card" all
                    // find this subscription and no second one is started for the same plan.
                    row!.PokSubscriptionId = created.Id;
                    row.PokSubscriptionPlanId = plan.Id;
                    row.PokMerchantId = charge.PokMerchantId;
                }

                charge.ChargeAttemptedAt = now;
                await db.SaveChangesAsync(ct);
                await claim.CommitAsync(ct);
                Forget(charge, row);
                logger.LogInformation("POK period-end charge {ChargeId} of studio {StudioId} ({Kind}): new subscription {PokSubscriptionPrefix} started, asking POK to charge the saved card",
                    chargeId, charge.StudioId, charge.Kind, PokIds.Prefix(charge.NewPokSubscriptionId));
                return new Prepared(Step.Charge, charge.StudioId, charge.PokMerchantId, charge.NewPokSubscriptionId);
            }
        }

        if (next.Step == Step.Retrying)
            await SendRetryEmailAsync(chargeId);
        else if (fallbackCode is not null)
            await SendFallbackEmailAsync(chargeId, fallbackCode);
        else if (released)
            await SendReleasedEmailAsync(chargeId);
        return next;
    }

    /// <summary>Why this charge must not happen, or null. "Superseded": something else decided first, no email.
    /// "Failed": what was agreed can no longer be sold, or it is too late, so the owner confirms the plan (at today's
    /// price) themselves; with the plan kept (#596 (a)) this starts the retries of (b) instead of Free.</summary>
    private (PokPeriodEndChargeStatus Status, string Code)? Refusal(
        PokPeriodEndCharge charge, Subscription? row, PokSubscriptionPlan? plan, DateTime now, bool held, string? ended)
    {
        if (ended is not null)
            return (PokPeriodEndChargeStatus.Superseded, ended);
        if (row is null)
            return (PokPeriodEndChargeStatus.Superseded, SkippedDeleted);
        if (row.Status != SubscriptionStatus.Active)
            return (PokPeriodEndChargeStatus.Superseded, "Status" + row.Status);
        if (row.PokSubscriptionId != charge.NewPokSubscriptionId)
            return (PokPeriodEndChargeStatus.Superseded, "OtherCheckoutStarted"); // also: already paying on another subscription
        if (!held && row.BilledUnitAmount > 0m) // a kept plan is billed above zero by design (#596 (a))
            return (PokPeriodEndChargeStatus.Superseded, "AlreadyPaying");
        if (plan is null || row.PendingPlanId != plan.PlanId || row.PendingBillingInterval != plan.BillingInterval)
            return (PokPeriodEndChargeStatus.Superseded, "NoLongerPending");
        if (PriceRefusal(charge, plan, now) is { } priceCode)
            return (PokPeriodEndChargeStatus.Failed, priceCode);
        if (now > charge.DueAt.AddHours(OverdueAfterHours))
            return (PokPeriodEndChargeStatus.Failed, "Overdue");
        return null;
    }

    /// <summary>
    /// S5B-A: the studio's account was ended or paused since the charge was scheduled: a "Skipped..." code, or null.
    /// Read under the subscription lock: the subscription (cancelled by an admin or the owner, or gone) and the studio
    /// (suspended, or gone). A suspension leaves a kept plan's subscription Active, so the studio is read too.
    /// </summary>
    private async Task<string?> AccountEndedAsync(Subscription? row, Guid studioId, CancellationToken ct)
    {
        if (row is null)
            return SkippedDeleted;
        bool? studioActive = await db.Studios.AsNoTracking()
            .Where(s => s.Id == studioId)
            .Select(s => (bool?)s.IsActive)
            .FirstOrDefaultAsync(ct);
        if (studioActive is null)
            return SkippedDeleted;
        if (studioActive == false)
            return SkippedSuspended;
        return row.Status is SubscriptionStatus.Active or SubscriptionStatus.PastDue ? null : SkippedCancelled;
    }

    /// <summary>The agreed plan row can no longer be sold at the agreed price: a code, or null.</summary>
    private string? PriceRefusal(PokPeriodEndCharge charge, PokSubscriptionPlan plan, DateTime now)
    {
        if (!plan.IsActive || plan.Amount != charge.Amount
            || !string.Equals(plan.Currency, charge.Currency, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(plan.PokMerchantId, charge.PokMerchantId, StringComparison.Ordinal))
            return "PriceChanged";
        if (plan.IsLaunchOffer && !launchOffer.IsOpen(now))
            return "OfferEnded";
        return null;
    }

    /// <summary>#596 (b): the row starts its retry days; the studio keeps its plan.</summary>
    private static void StartRetrying(PokPeriodEndCharge charge, string code, DateTime now)
    {
        charge.Status = PokPeriodEndChargeStatus.Retrying;
        charge.Outcome = Truncate(code);
        charge.FailedAt = now;
        charge.RetryCount = 0;
        charge.NextRetryAt = RetryStepAt(now, 1);
    }

    // ── 1b. the retry days (#596 (b)) ────────────────────────────────────────────────────────────────────────

    /// <summary>The attempt of the current step is recorded and not read yet.</summary>
    private static bool AwaitsReading(PokPeriodEndCharge charge) =>
        charge.ChargeAttemptedAt is { } attempted && charge.NextRetryAt == attempted.AddMinutes(SettleMinutes);

    private async Task<PokPeriodEndOutcome> ProcessRetryAsync(PokPeriodEndCharge peek, CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        if (peek.NextRetryAt is not { } nextAt || now < nextAt)
            return PokPeriodEndOutcome.Waiting;
        DateTime failedAt = peek.FailedAt ?? now;

        if (AwaitsReading(peek))
        {
            Prepared settle = new(Step.Settle, peek.StudioId, peek.PokMerchantId, peek.NewPokSubscriptionId!);
            // POK could not be read for a whole day after the last day: the attempt counts as failed (POK's own event
            // still activates the studio if it was paid, since the stored subscription is kept).
            if (now > KeptUntil(failedAt).AddHours(OverdueAfterHours))
                return await FailAsync(peek.Id, peek.StudioId, "NoOutcome");
            return await SettleAsync(peek.Id, settle, null, ownCharge: true);
        }

        int step = peek.RetryCount + 1;
        if (step > RetryDays.Count)
            return await FailAsync(peek.Id, peek.StudioId, peek.Outcome ?? "RetriesFailed", final: true);
        return await RetryStepAsync(peek.Id, peek.StudioId, step, ct);
    }

    private async Task<PokPeriodEndOutcome> RetryStepAsync(Guid chargeId, Guid studioId, int step, CancellationToken ct)
    {
        string? email = null; // "ask" or "final"
        string? finalCode = null;
        PokPeriodEndOutcome outcome;
        Prepared? charge = null;
        PokSubscriptionInfo? alreadyActive = null;
        bool ours = true;

        await using (IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, ct))
        {
            PokPeriodEndCharge? row = await db.PokPeriodEndCharges.FirstOrDefaultAsync(c => c.Id == chargeId, ct);
            if (row is not { Status: PokPeriodEndChargeStatus.Retrying })
                return PokPeriodEndOutcome.Closed;
            if (row.RetryCount != step - 1 || AwaitsReading(row))
                return PokPeriodEndOutcome.Waiting; // another worker took this step

            DateTime now = clock.GetUtcNow().UtcDateTime;
            DateTime failedAt = row.FailedAt ?? now;
            Subscription? subscription = await db.Subscriptions.FirstOrDefaultAsync(s => s.StudioId == studioId, ct);
            PokSubscriptionPlan? plan = await db.PokSubscriptionPlans.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == row.PokSubscriptionPlanId, ct);
            PokSubscriptionPlan? stored = subscription?.PokSubscriptionPlanId is { } storedId
                ? await db.PokSubscriptionPlans.AsNoTracking().FirstOrDefaultAsync(p => p.Id == storedId, ct)
                : null;

            // Already paying on POK: the owner confirmed it with a card, or an earlier attempt went through and its
            // event activated the studio. Nothing is tried again.
            if (subscription is not null && PokSubscriptionStates.BilledBy(subscription, stored) == nameof(BillingProvider.Pok))
            {
                ours = subscription.PokSubscriptionId == row.NewPokSubscriptionId;
                Close(row, ours ? PokPeriodEndChargeStatus.Completed : PokPeriodEndChargeStatus.Superseded,
                    ours ? "Charged" : "ConfirmedByOwner", now);
                Audit(row);
                await CloseStepUpAsync(row, moved: ours, now, ct);
                await db.SaveChangesAsync(ct);
                await claim.CommitAsync(ct);
                Forget(row, subscription);
                logger.LogInformation("POK period-end charge {ChargeId} of studio {StudioId}: already paying on POK at retry step {Step} ({Outcome})",
                    chargeId, studioId, step, ours ? "Charged" : "ConfirmedByOwner");
                if (ours)
                    await SendChargedEmailAsync(chargeId);
                return ours ? PokPeriodEndOutcome.Charged : PokPeriodEndOutcome.Closed;
            }

            string? ended = await AccountEndedAsync(subscription, studioId, ct);
            if (subscription is null || ended is not null)
            {
                ended ??= SkippedDeleted;
                // S5B-A: suspended, cancelled (by an admin or the owner), or gone: the retries stop, nothing is charged.
                // A suspended studio's kept plan ends (Free with the plan pending); no email, the action is its notice.
                Close(row, PokPeriodEndChargeStatus.Superseded, ended, now);
                await CloseStepUpAsync(row, moved: false, now, ct);
                await db.SaveChangesAsync(ct);
                bool moved = await sync.ReleaseHeldPlanAsync(studioId, Source, ct);
                await claim.CommitAsync(ct);
                Forget(row, subscription);
                logger.LogWarning("POK period-end charge {ChargeId} of studio {StudioId} closed at retry step {Step} without a charge ({Outcome}); kept plan ended {Released}",
                    chargeId, studioId, step, ended, moved);
                return PokPeriodEndOutcome.Closed;
            }

            string? target = row.NewPokSubscriptionId;
            string? supersede = null;
            if (plan is null || subscription.PendingPlanId != plan.PlanId || subscription.PendingBillingInterval != plan.BillingInterval)
                supersede = "NoLongerPending";
            else if (subscription.PokSubscriptionId is { } current && current != target)
            {
                // The owner opened "Confirm with your card" meanwhile: the same plan row is that checkout (charged
                // here, never a second subscription); another plan is the owner's choice, and nothing is charged.
                if (subscription.PokSubscriptionPlanId == row.PokSubscriptionPlanId)
                {
                    target = current;
                    ours = false;
                }
                else
                {
                    supersede = "OtherCheckoutStarted";
                }
            }

            if (supersede is not null)
            {
                Close(row, PokPeriodEndChargeStatus.Superseded, supersede, now);
                await CloseStepUpAsync(row, moved: false, now, ct);
                await db.SaveChangesAsync(ct);
                bool moved = await sync.ReleaseHeldPlanAsync(studioId, Source, ct);
                await claim.CommitAsync(ct);
                Forget(row, subscription);
                logger.LogWarning("POK period-end charge {ChargeId} of studio {StudioId} superseded at retry step {Step} ({Outcome}); kept plan ended {Released}",
                    chargeId, studioId, step, supersede, moved);
                if (moved)
                    await SendReleasedEmailAsync(chargeId);
                return moved ? PokPeriodEndOutcome.FellBack : PokPeriodEndOutcome.Closed;
            }

            if (PriceRefusal(row, plan!, now) is { } priceCode)
            {
                // Can't be charged at the agreed price: this step only asks the owner; after the last one, Free.
                row.RetryCount = step;
                row.Outcome = Truncate(priceCode);
                if (step < RetryDays.Count)
                {
                    row.NextRetryAt = RetryStepAt(failedAt, step + 1);
                    email = "ask";
                    outcome = PokPeriodEndOutcome.Retrying;
                }
                else
                {
                    Close(row, PokPeriodEndChargeStatus.Failed, priceCode, now);
                    Audit(row);
                    await CloseStepUpAsync(row, moved: false, now, ct);
                    email = "final";
                    finalCode = priceCode;
                    outcome = PokPeriodEndOutcome.FellBack;
                }

                await db.SaveChangesAsync(ct);
                if (outcome == PokPeriodEndOutcome.FellBack)
                    await sync.ReleaseHeldPlanAsync(studioId, Source, ct);
                await claim.CommitAsync(ct);
                Forget(row, subscription);
                logger.LogInformation("POK period-end charge {ChargeId} of studio {StudioId}: retry step {Step}, the agreed price can't be charged ({Outcome}); {Result}",
                    chargeId, studioId, step, priceCode, outcome);
            }
            else
            {
                // POK's state of the subscription to charge is read first: one that is paid is completed, never
                // charged again; an unpaid checkout is reused; an ended one is replaced by one fresh subscription.
                PokSubscriptionInfo? state;
                try
                {
                    state = target is null ? null : await pok.GetSubscriptionAsync(row.PokMerchantId, target, ct);
                }
                catch (ServiceUnavailableException)
                {
                    logger.LogError("POK period-end charge {ChargeId} of studio {StudioId}: POK could not be read at retry step {Step}; left for the next run",
                        chargeId, studioId, step);
                    return PokPeriodEndOutcome.Waiting;
                }

                if (state?.Status == PokSubscriptionSync.Active)
                {
                    alreadyActive = state;
                    if (target != row.NewPokSubscriptionId)
                        row.NewPokSubscriptionId = target;
                    await db.SaveChangesAsync(ct);
                    await claim.CommitAsync(ct);
                    Forget(row, subscription);
                    charge = new Prepared(Step.Settle, studioId, row.PokMerchantId, target!);
                    outcome = PokPeriodEndOutcome.Waiting; // decided by the settle below
                }
                else
                {
                    if (state is not null && state.Status != PokSubscriptionSync.Pending && !IsEnded(state.Status))
                    {
                        // Neither a checkout nor ended (for example past due): end it so it is never charged later.
                        try
                        {
                            await pok.CancelSubscriptionAsync(row.PokMerchantId, target!, atPeriodEnd: false, ct);
                        }
                        catch (ServiceUnavailableException)
                        {
                            logger.LogError("POK period-end charge {ChargeId} of studio {StudioId}: {PokSubscriptionPrefix} is {PokStatus} and POK didn't cancel it at retry step {Step}; left for the next run",
                                chargeId, studioId, PokIds.Prefix(target!), state.Status, step);
                            return PokPeriodEndOutcome.Waiting;
                        }

                        state = null;
                    }

                    if (state is null || IsEnded(state.Status))
                    {
                        PokSubscriptionInfo created = await pok.CreateSubscriptionAsync(
                            row.PokMerchantId, plan!.PokPlanId, studioId.ToString(),
                            CreatePokSubscriptionCheckoutHandler.CheckoutExpiresAfterMinutes, ct);
                        target = created.Id;
                        ours = true;
                        subscription.PokSubscriptionId = created.Id;
                        subscription.PokSubscriptionPlanId = plan.Id;
                        subscription.PokMerchantId = row.PokMerchantId;
                    }

                    row.NewPokSubscriptionId = target;
                    row.RetryCount = step;
                    row.ChargeAttemptedAt = now;
                    row.NextRetryAt = now.AddMinutes(SettleMinutes);
                    await db.SaveChangesAsync(ct);
                    await claim.CommitAsync(ct);
                    Forget(row, subscription);
                    logger.LogInformation("POK period-end charge {ChargeId} of studio {StudioId}: retry step {Step}, asking POK to charge the saved card for {PokSubscriptionPrefix}",
                        chargeId, studioId, step, PokIds.Prefix(target!));
                    charge = new Prepared(Step.Charge, studioId, row.PokMerchantId, target!);
                    outcome = PokPeriodEndOutcome.Waiting; // decided by the settle below
                }
            }
        }

        if (charge is not null)
        {
            if (alreadyActive is not null)
                return await SettleAsync(chargeId, charge, new PokSavedCardResult(PokSavedCardOutcome.Charged, alreadyActive), ownCharge: ours);
            PokSavedCardResult? result = await ChargeAsync(chargeId, charge);
            if (result is null)
                return PokPeriodEndOutcome.Closed; // S5B-A: the account was ended before POK was asked
            return await SettleAsync(chargeId, charge, result, ownCharge: true);
        }

        if (email == "ask")
            await SendRetryEmailAsync(chargeId);
        else if (email == "final")
            await SendFallbackEmailAsync(chargeId, finalCode);
        return outcome;
    }

    // ── 2. charge ────────────────────────────────────────────────────────────────────────────────────────────

    /// <returns>POK's answer, or null when POK was not asked because the account was ended (S5B-A): the row is closed
    /// then.</returns>
    private async Task<PokSavedCardResult?> ChargeAsync(Guid chargeId, Prepared prepared)
    {
        // No cancellation from here on: a stopping worker must not leave a charge half-way.
        CancellationToken none = CancellationToken.None;
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(prepared.StudioId, none);

        PokPeriodEndCharge? charge = await db.PokPeriodEndCharges.AsNoTracking().FirstOrDefaultAsync(c => c.Id == chargeId, none);
        Subscription? row = await db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(s => s.StudioId == prepared.StudioId, none);
        if (charge is null || !IsOpen(charge.Status)
            || charge.NewPokSubscriptionId != prepared.NewPokSubscriptionId
            || row?.PokSubscriptionId != prepared.NewPokSubscriptionId)
        {
            logger.LogWarning("POK period-end charge {ChargeId} of studio {StudioId} changed before the charge; POK was not asked to charge",
                chargeId, prepared.StudioId);
            return new PokSavedCardResult(PokSavedCardOutcome.CardUnavailable, null);
        }

        // S5B-A: the last look before POK is asked, under the lock that an admin's cancel and a suspension wait for. An
        // account cancelled (by an admin or the owner), suspended or gone since the row was prepared is never charged.
        if (await AccountEndedAsync(row, prepared.StudioId, none) is { } ended)
        {
            DateTime now = clock.GetUtcNow().UtcDateTime;
            PokPeriodEndCharge open = await db.PokPeriodEndCharges.FirstAsync(c => c.Id == chargeId, none);
            bool held = open.PlanKeptAt is not null || open.Status == PokPeriodEndChargeStatus.Retrying;
            Close(open, PokPeriodEndChargeStatus.Superseded, ended, now);
            await CloseStepUpAsync(open, moved: false, now, none);
            await db.SaveChangesAsync(none);
            bool moved = held && await sync.ReleaseHeldPlanAsync(prepared.StudioId, Source, none);
            await claim.CommitAsync(none);
            db.PokPeriodEndCharges.Entry(open).State = EntityState.Detached;
            if (db.Subscriptions.Local.FirstOrDefault(s => s.StudioId == prepared.StudioId) is { } tracked)
                db.Subscriptions.Entry(tracked).State = EntityState.Detached;
            logger.LogWarning("POK period-end charge {ChargeId} of studio {StudioId} closed before POK was asked to charge ({Outcome}); kept plan ended {Released}",
                chargeId, prepared.StudioId, ended, moved);
            return null;
        }

        // The card's source is the studio's own earlier subscription, stored from its row on the server when the
        // charge was scheduled; the client checks again that it belongs to this studio before POK is asked.
        PokSavedCardResult result = await pok.ConfirmWithSavedCardAsync(
            charge.PokMerchantId, charge.NewPokSubscriptionId, charge.SourcePokSubscriptionId, prepared.StudioId.ToString(), none);
        await claim.CommitAsync(none);
        return result;
    }

    // ── 3. settle ────────────────────────────────────────────────────────────────────────────────────────────

    /// <param name="ownCharge">False when the subscription that is paid is the owner's own checkout: the studio is
    /// completed the same way, but the "we charged your saved card" email is not sent.</param>
    private async Task<PokPeriodEndOutcome> SettleAsync(Guid chargeId, Prepared prepared, PokSavedCardResult? result, bool ownCharge)
    {
        CancellationToken none = CancellationToken.None;
        string prefix = PokIds.Prefix(prepared.NewPokSubscriptionId);
        if (result is not null)
        {
            logger.LogInformation("POK period-end charge {ChargeId} of studio {StudioId}, new subscription {PokSubscriptionPrefix}: {Outcome} (HTTP {HttpStatus}, POK status {ServerStatusCode})",
                chargeId, prepared.StudioId, prefix, result.Outcome, result.HttpStatus, result.ServerStatusCode);
        }

        PokSubscriptionInfo? state = result is { Outcome: PokSavedCardOutcome.Charged } ? result.Subscription : null;
        if (state is null)
        {
            try
            {
                state = await pok.GetSubscriptionAsync(prepared.Merchant, prepared.NewPokSubscriptionId, none);
            }
            catch (ServiceUnavailableException)
            {
                logger.LogError("POK period-end charge {ChargeId} of studio {StudioId}: POK's state of {PokSubscriptionPrefix} could not be read; left for the next run",
                    chargeId, prepared.StudioId, prefix);
                return PokPeriodEndOutcome.Waiting;
            }
        }

        if (state?.Status == PokSubscriptionSync.Active)
        {
            // S5B-A, in flight: an account ended after POK was asked (the admin's cancel waited for the lock). POK has
            // taken the money, so POK's state decides, as its charged event would: the studio is billed on POK again, and
            // the admin cancels it on POK from the admin page, which records the refund owed by bank transfer.
            Subscription? current = await db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(s => s.StudioId == prepared.StudioId, none);
            string? endedMeanwhile = await AccountEndedAsync(current, prepared.StudioId, none);
            PokSyncResult applied = await sync.ApplyAsync(prepared.StudioId, state, new PokSyncSource(Source), none);
            if (endedMeanwhile is not null)
                logger.LogError("POK period-end charge {ChargeId} of studio {StudioId}: charged on {PokSubscriptionPrefix} while the account was ended ({Outcome}); POK billed it, so the studio is billed on POK again ({SyncOutcome}): cancel it on the admin page, which records the refund",
                    chargeId, prepared.StudioId, prefix, endedMeanwhile, applied.Outcome);
            if (applied.Outcome is not (PokSyncOutcome.Activated or PokSyncOutcome.AlreadyActive or PokSyncOutcome.PeriodExtended
                or PokSyncOutcome.CancelScheduled))
            {
                logger.LogError("POK period-end charge {ChargeId} of studio {StudioId}: POK reports {PokSubscriptionPrefix} active but the sync answered {Outcome}; left for the next run",
                    chargeId, prepared.StudioId, prefix, applied.Outcome);
                return PokPeriodEndOutcome.Waiting;
            }

            if (await CloseAsync(chargeId, prepared.StudioId, PokPeriodEndChargeStatus.Completed, "Charged") && ownCharge)
                await SendChargedEmailAsync(chargeId);
            return PokPeriodEndOutcome.Charged;
        }

        string code = state is null ? "NewSubscriptionNotFound"
            : state.Status == PokSubscriptionSync.Pending ? "NotCharged" + (result?.Outcome.ToString() ?? "AfterRestart")
            : "NewSubscription_" + state.Status;
        if (state is not null && state.Status != PokSubscriptionSync.Pending && !IsEnded(state.Status))
        {
            // Neither paid nor a plain checkout (for example past due): end it on POK so it is never charged later.
            try
            {
                await pok.CancelSubscriptionAsync(prepared.Merchant, prepared.NewPokSubscriptionId, atPeriodEnd: false, none);
            }
            catch (ServiceUnavailableException) // a refusal included
            {
                logger.LogError("POK period-end charge {ChargeId} of studio {StudioId}: {PokSubscriptionPrefix} is {PokStatus} and POK didn't cancel it; left for the next run",
                    chargeId, prepared.StudioId, prefix, state.Status);
                return PokPeriodEndOutcome.Waiting;
            }
        }

        // A pending subscription stays stored: it is the checkout "Confirm with your card" offers, and it expires unpaid.
        return await FailAsync(chargeId, prepared.StudioId, code);
    }

    /// <summary>
    /// A charge that was not paid. With the plan kept (#596 (a)) the retry days of (b) begin, or move on to the next
    /// step, or, after the last one, the studio moves to Free; without a kept plan (the studio is already on Free) the
    /// row fails at once. Under the lock and once: a worker that finds the row moved on does nothing, so its email is
    /// sent once.
    /// </summary>
    /// <param name="final">The last step is done: no further retry, whatever the row says.</param>
    private async Task<PokPeriodEndOutcome> FailAsync(Guid chargeId, Guid studioId, string code, bool final = false)
    {
        CancellationToken none = CancellationToken.None;
        string email;
        string? finalCode = null;
        PokPeriodEndOutcome outcome;
        await using (IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, none))
        {
            PokPeriodEndCharge? charge = await db.PokPeriodEndCharges.FirstOrDefaultAsync(c => c.Id == chargeId, none);
            if (charge is null)
                return PokPeriodEndOutcome.Closed;
            DateTime now = clock.GetUtcNow().UtcDateTime;
            bool release = false;

            switch (charge.Status)
            {
                case PokPeriodEndChargeStatus.Scheduled when charge.PlanKeptAt is not null:
                    StartRetrying(charge, code, now);
                    email = "retry";
                    outcome = PokPeriodEndOutcome.Retrying;
                    break;

                case PokPeriodEndChargeStatus.Scheduled:
                    Close(charge, PokPeriodEndChargeStatus.Failed, code, now);
                    Audit(charge);
                    await CloseStepUpAsync(charge, moved: false, now, none);
                    email = "fallback";
                    finalCode = code;
                    outcome = PokPeriodEndOutcome.FellBack;
                    break;

                case PokPeriodEndChargeStatus.Retrying when final || AwaitsReading(charge):
                    if (!final && charge.RetryCount < RetryDays.Count)
                    {
                        charge.Outcome = Truncate(code);
                        charge.NextRetryAt = RetryStepAt(charge.FailedAt ?? now, charge.RetryCount + 1);
                        email = "retry";
                        outcome = PokPeriodEndOutcome.Retrying;
                    }
                    else
                    {
                        string closing = code.StartsWith("NotCharged", StringComparison.Ordinal)
                            || code.StartsWith("NewSubscription", StringComparison.Ordinal) || code == "NoOutcome"
                            ? "RetriesFailed"
                            : code;
                        Close(charge, PokPeriodEndChargeStatus.Failed, closing, now);
                        Audit(charge);
                        await CloseStepUpAsync(charge, moved: false, now, none);
                        email = "fallback";
                        finalCode = closing;
                        release = true;
                        outcome = PokPeriodEndOutcome.FellBack;
                    }

                    break;

                default:
                    return PokPeriodEndOutcome.Closed; // another worker settled it
            }

            await db.SaveChangesAsync(none);
            if (release)
                await sync.ReleaseHeldPlanAsync(studioId, Source, none);
            await claim.CommitAsync(none);
            db.PokPeriodEndCharges.Entry(charge).State = EntityState.Detached;
            logger.LogInformation("POK period-end charge {ChargeId} of studio {StudioId} ({Kind}) not charged ({Outcome}): {Result}, retry step {Step}",
                chargeId, studioId, charge.Kind, code, outcome, charge.RetryCount);
        }

        if (email == "retry")
            await SendRetryEmailAsync(chargeId);
        else
            await SendFallbackEmailAsync(chargeId, finalCode);
        return outcome;
    }

    /// <summary>Closes the row once (under the lock): false when another worker already closed it, so its email is
    /// sent once.</summary>
    private async Task<bool> CloseAsync(Guid chargeId, Guid studioId, PokPeriodEndChargeStatus status, string code)
    {
        CancellationToken none = CancellationToken.None;
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, none);
        PokPeriodEndCharge? charge = await db.PokPeriodEndCharges.FirstOrDefaultAsync(c => c.Id == chargeId, none);
        if (charge is null || !IsOpen(charge.Status))
            return false;

        DateTime now = clock.GetUtcNow().UtcDateTime;
        Close(charge, status, code, now);
        Audit(charge);
        await CloseStepUpAsync(charge, moved: status == PokPeriodEndChargeStatus.Completed, now, none);
        await db.SaveChangesAsync(none);
        await claim.CommitAsync(none);
        db.PokPeriodEndCharges.Entry(charge).State = EntityState.Detached;
        logger.LogInformation("POK period-end charge {ChargeId} of studio {StudioId} ({Kind}): {Status} ({Outcome})",
            chargeId, studioId, charge.Kind, status, code);
        return true;
    }

    /// <summary>Stops tracking rows written under the lock, so a later read in this run (the sync's) sees what another
    /// process (the charged event) committed since, not this context's copy.</summary>
    private void Forget(PokPeriodEndCharge charge, Subscription? row)
    {
        db.PokPeriodEndCharges.Entry(charge).State = EntityState.Detached;
        if (row is not null)
            db.Subscriptions.Entry(row).State = EntityState.Detached;
    }

    /// <summary>One audit entry per charge settled with nobody present (completed or failed); ids and codes only.</summary>
    private void Audit(PokPeriodEndCharge charge)
    {
        if (charge.Status is not (PokPeriodEndChargeStatus.Completed or PokPeriodEndChargeStatus.Failed))
            return;
        string kind = charge.Kind == PokPeriodEndChargeKind.StepUp ? "step_up" : "downgrade";
        string status = charge.Status == PokPeriodEndChargeStatus.Completed ? "completed" : "failed";
        db.AuditLogEntries.Add(AuditLogEntry.Create(
            actorUserId: Guid.Empty,
            actorRole: AuditActorRole,
            action: AuditActions.SubscriptionPokPeriodEndChargeSettled,
            targetType: AuditTargetTypes.Subscription,
            targetId: charge.StudioId,
            studioId: charge.StudioId,
            metadata: $$"""{"kind":"{{kind}}","status":"{{status}}","outcome":"{{charge.Outcome}}","retries":{{charge.RetryCount}},"pokSubscription":"{{PokIds.PrefixOrNull(charge.NewPokSubscriptionId) ?? ""}}"}"""));
    }

    private static void Close(PokPeriodEndCharge charge, PokPeriodEndChargeStatus status, string code, DateTime now)
    {
        charge.Status = status;
        charge.Outcome = Truncate(code);
        charge.ClosedAt = now;
        charge.NextRetryAt = null;
    }

    private static string Truncate(string code) => code.Length <= 64 ? code : code[..64];

    /// <summary>S5b: the step-up this charge belongs to follows it (moved, or fell back).</summary>
    private async Task CloseStepUpAsync(PokPeriodEndCharge charge, bool moved, DateTime now, CancellationToken ct)
    {
        if (charge.Kind != PokPeriodEndChargeKind.StepUp)
            return;
        LaunchOfferStepUp? stepUp = await db.LaunchOfferStepUps
            .FirstOrDefaultAsync(s => s.SubscriptionId == charge.SubscriptionId && s.State == LaunchOfferStepUpState.Scheduled, ct);
        if (stepUp is null)
            return;
        stepUp.State = moved ? LaunchOfferStepUpState.Moved : LaunchOfferStepUpState.FellBack;
        stepUp.Outcome = moved ? "SavedCard" : charge.Outcome;
        stepUp.ClosedAt = moved ? now : null;
    }

    internal static bool IsEnded(string status) =>
        status is PokSubscriptionSync.Canceled or PokSubscriptionSync.Unpaid or PokSubscriptionSync.Expired;

    // ── emails ───────────────────────────────────────────────────────────────────────────────────────────────

    private Task SendChargedEmailAsync(Guid chargeId) => SendEmailAsync(chargeId, "period-end-charged",
        (studio, _, plan, amount, now) => (
            PokBillingEmails.PeriodEndChargedSubject(plan),
            PokBillingEmails.PeriodEndChargedBody(studio.Name, plan, amount, PokBillingEmails.FormatDateIn(now, studio.Timezone))));

    private Task SendFallbackEmailAsync(Guid chargeId, string? code) => SendEmailAsync(chargeId, "period-end-charge-failed",
        (studio, _, plan, amount, _) => (
            PokBillingEmails.PeriodEndChargeFailedSubject(plan),
            PokBillingEmails.PeriodEndChargeFailedBody(studio.Name, plan, amount, code)));

    /// <summary>#596 (b): the plan is kept; the next try (or, when the price can't be charged, only the deadline).</summary>
    private Task SendRetryEmailAsync(Guid chargeId) => SendEmailAsync(chargeId, "period-end-charge-retry",
        (studio, charge, plan, amount, now) =>
        {
            DateTime failedAt = charge.FailedAt ?? now;
            bool cardTriedAgain = charge.Outcome is not ("PriceChanged" or "OfferEnded");
            string? nextTry = cardTriedAgain && charge.NextRetryAt is { } next
                ? PokBillingEmails.FormatDateIn(next, studio.Timezone)
                : null;
            return (
                PokBillingEmails.PeriodEndChargeFailedSubject(plan),
                PokBillingEmails.PeriodEndChargeRetryBody(studio.Name, plan, amount, charge.Outcome, nextTry,
                    PokBillingEmails.FormatDateIn(KeptUntil(failedAt), studio.Timezone)));
        });

    /// <summary>The kept plan ended without a charge (superseded, switched off): the "plan ready" email.</summary>
    private Task SendReleasedEmailAsync(Guid chargeId) => SendEmailAsync(chargeId, "plan-ready",
        (studio, _, plan, _, _) => (PokBillingEmails.PlanReadySubject(plan), PokBillingEmails.PlanReadyBody(studio.Name, plan)));

    /// <summary>The owner's record of what happened with nobody present. Sent by the worker that changed the row, so at
    /// most once per change; a failure never undoes the change.</summary>
    private async Task SendEmailAsync(
        Guid chargeId, string kind, Func<Studio, PokPeriodEndCharge, string, string, DateTime, (string Subject, string Body)> compose)
    {
        CancellationToken none = CancellationToken.None;
        try
        {
            PokPeriodEndCharge charge = await db.PokPeriodEndCharges.AsNoTracking().FirstAsync(c => c.Id == chargeId, none);
            Studio studio = await db.Studios.AsNoTracking().FirstAsync(s => s.Id == charge.StudioId, none);
            PokSubscriptionPlan? plan = await db.PokSubscriptionPlans.AsNoTracking()
                .FirstOrDefaultAsync(p => p.Id == charge.PokSubscriptionPlanId, none);
            DateTime now = clock.GetUtcNow().UtcDateTime;
            string planLabel = plan is null
                ? "new"
                : PokBillingEmails.PlanLabel(PokPlanCatalog.TierName(plan.PlanId) ?? "new", plan.BillingInterval);
            (string subject, string body) = compose(studio, charge, planLabel, MoneyText.Format(charge.Amount, charge.Currency), now);
            await PokBillingEmails.SendAsync(db, notifications, studio, subject, body, now, logger, kind, none);
            await db.SaveChangesAsync(none);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogWarning("POK period-end charge {ChargeId}: the {EmailKind} email was not recorded ({ErrorType})",
                chargeId, kind, ex.GetType().Name);
        }
    }
}
