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
    /// <summary>Not charged: Free, "Confirm with your card", and an email.</summary>
    FellBack,
    /// <summary>The row was closed without a charge and without an email (stopped, superseded, already closed).</summary>
    Closed,
}

public sealed record PokPeriodEndRun(int Due, int Charged, int FellBack, int Waiting, int Closed);

/// <summary>
/// S4-auto: pays a plan scheduled for a period end (<see cref="PokPeriodEndCharge"/>: a downgrade, or the S5b step-up)
/// with the saved card, with nobody present. Called by the recurring job; dormant behind
/// <see cref="ISavedCardPlanChange"/> (the command checks the switch).
/// <para><b>One charge or none, and never two for one period.</b></para>
/// <list type="number">
/// <item>Nothing happens before <see cref="PokPeriodEndCharge.DueAt"/>, and nothing while the old POK subscription is
/// still the studio's: its end is applied first by the one sync every path uses (the studio drops to Free with the new
/// plan pending). A subscription that ended early or unpaid closes the row there, uncharged.</item>
/// <item>Under the studio's subscription lock the row and the studio are checked again: still scheduled, the same plan
/// still pending, no other checkout, the agreed price unchanged. Then the new POK subscription is created and stored
/// (as a checkout stores it), and <see cref="PokPeriodEndCharge.ChargeAttemptedAt"/> is committed.</item>
/// <item>One call asks POK to charge, with the lock held. A run that finds the attempt already recorded never calls
/// again: it only reads POK's state (and leaves a fresh attempt alone for <see cref="SettleMinutes"/>).</item>
/// <item>Only "active" is believed. Active: the same activation as a paid checkout, then "Completed". Pending or
/// anything else: "Failed", the studio stays on Free with the plan waiting for the owner's card, and an email says so.
/// POK not readable: the row is left for the next run.</item>
/// </list>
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
    /// end at its period end (an admin's cancel, a suspension): its scheduled charge is dropped.</summary>
    public const int EarlyEndToleranceHours = 1;

    /// <summary>A charge not started within this long after <see cref="PokPeriodEndCharge.DueAt"/> (the job was
    /// stopped, or POK could not be read for a day) is never started: the owner confirms the plan.</summary>
    public const int OverdueAfterHours = 24;

    /// <summary>A period-end charge is offered and scheduled only when the switch is on and the new plan row is under
    /// the merchant that holds the current subscription (a saved card belongs to its merchant).</summary>
    public static bool Applies(bool enabled, string? currentMerchant, PokSubscriptionPlan newPlan) =>
        enabled && currentMerchant is not null
        && string.Equals(newPlan.PokMerchantId, currentMerchant, StringComparison.Ordinal);

    public async Task<PokPeriodEndRun> RunDueAsync(CancellationToken ct)
    {
        DateTime now = clock.GetUtcNow().UtcDateTime;
        List<Guid> due = await db.PokPeriodEndCharges.AsNoTracking()
            .Where(c => c.Status == PokPeriodEndChargeStatus.Scheduled && c.DueAt <= now)
            .OrderBy(c => c.DueAt)
            .Select(c => c.Id)
            .ToListAsync(ct);

        int charged = 0, fellBack = 0, waiting = 0, closed = 0;
        foreach (Guid id in due)
        {
            PokPeriodEndOutcome outcome;
            try
            {
                outcome = await ProcessAsync(id, ct);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One studio's failure never stops the others; the row is still scheduled and the next run reads it again.
                logger.LogError("POK period-end charge {ChargeId} failed this run ({ErrorType}); left for the next run", id, ex.GetType().Name);
                outcome = PokPeriodEndOutcome.Waiting;
            }

            switch (outcome)
            {
                case PokPeriodEndOutcome.Charged: charged++; break;
                case PokPeriodEndOutcome.FellBack: fellBack++; break;
                case PokPeriodEndOutcome.Closed: closed++; break;
                default: waiting++; break;
            }
        }

        return new PokPeriodEndRun(due.Count, charged, fellBack, waiting, closed);
    }

    private enum Step { Wait, Closed, FellBack, Charge, Settle }

    private sealed record Prepared(Step Step, Guid StudioId, string Merchant, string NewPokSubscriptionId);

    public async Task<PokPeriodEndOutcome> ProcessAsync(Guid chargeId, CancellationToken ct)
    {
        Prepared prepared = await PrepareAsync(chargeId, ct);
        switch (prepared.Step)
        {
            case Step.Wait: return PokPeriodEndOutcome.Waiting;
            case Step.Closed: return PokPeriodEndOutcome.Closed;
            case Step.FellBack: return PokPeriodEndOutcome.FellBack;
        }

        PokSavedCardResult? result = prepared.Step == Step.Charge ? await ChargeAsync(chargeId, prepared) : null;
        return await SettleAsync(chargeId, prepared, result);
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

        // The old subscription is still the studio's: apply its end first, through the sync every path uses. Nothing is
        // started while POK still reports it running, so one period is never paid twice.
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

        string? failed = null;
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

            if (charge is { ChargeAttemptedAt: { } attempted, NewPokSubscriptionId: { } attemptedOn })
            {
                // POK was (or was about to be) asked once already: never ask again, only read its state, and leave a
                // fresh attempt to the worker that made it. Whatever the studio's row says now, POK's state decides.
                return now - attempted < TimeSpan.FromMinutes(SettleMinutes)
                    ? wait
                    : new Prepared(Step.Settle, charge.StudioId, charge.PokMerchantId, attemptedOn);
            }

            (PokPeriodEndChargeStatus Status, string Code)? refusal = Refusal(charge, row, plan, now);
            if (refusal is { } stop)
            {
                Close(charge, stop.Status, stop.Code, now);
                Audit(charge);
                await CloseStepUpAsync(charge, moved: false, now, ct);
                await db.SaveChangesAsync(ct);
                await claim.CommitAsync(ct);
                Forget(charge, row);
                logger.LogWarning("POK period-end charge {ChargeId} of studio {StudioId} closed without a charge: {Status} ({Outcome})",
                    chargeId, charge.StudioId, stop.Status, stop.Code);
                if (stop.Status != PokPeriodEndChargeStatus.Failed)
                    return new Prepared(Step.Closed, charge.StudioId, charge.PokMerchantId, string.Empty);
                failed = stop.Code;
                next = new Prepared(Step.FellBack, charge.StudioId, charge.PokMerchantId, string.Empty);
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

        await SendFallbackEmailAsync(chargeId, failed);
        return next;
    }

    /// <summary>Why this charge must not happen, or null. "Superseded": something else decided first, no email.
    /// "Failed": what was agreed can no longer be sold, so the owner confirms the plan (at today's price) themselves.</summary>
    private (PokPeriodEndChargeStatus, string)? Refusal(PokPeriodEndCharge charge, Subscription? row, PokSubscriptionPlan? plan, DateTime now)
    {
        if (row is null)
            return (PokPeriodEndChargeStatus.Superseded, "NoSubscription");
        if (row.Status != SubscriptionStatus.Active)
            return (PokPeriodEndChargeStatus.Superseded, "Status" + row.Status);
        if (row.PokSubscriptionId != charge.NewPokSubscriptionId)
            return (PokPeriodEndChargeStatus.Superseded, "OtherCheckoutStarted"); // also: already paying on another subscription
        if (row.BilledUnitAmount > 0m)
            return (PokPeriodEndChargeStatus.Superseded, "AlreadyPaying");
        if (plan is null || row.PendingPlanId != plan.PlanId || row.PendingBillingInterval != plan.BillingInterval)
            return (PokPeriodEndChargeStatus.Superseded, "NoLongerPending");
        if (!plan.IsActive || plan.Amount != charge.Amount
            || !string.Equals(plan.Currency, charge.Currency, StringComparison.OrdinalIgnoreCase)
            || !string.Equals(plan.PokMerchantId, charge.PokMerchantId, StringComparison.Ordinal))
            return (PokPeriodEndChargeStatus.Failed, "PriceChanged");
        if (plan.IsLaunchOffer && !launchOffer.IsOpen(now))
            return (PokPeriodEndChargeStatus.Failed, "OfferEnded");
        if (now > charge.DueAt.AddHours(OverdueAfterHours))
            return (PokPeriodEndChargeStatus.Failed, "Overdue");
        return null;
    }

    // ── 2. charge ────────────────────────────────────────────────────────────────────────────────────────────

    private async Task<PokSavedCardResult> ChargeAsync(Guid chargeId, Prepared prepared)
    {
        // No cancellation from here on: a stopping worker must not leave a charge half-way.
        CancellationToken none = CancellationToken.None;
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(prepared.StudioId, none);

        PokPeriodEndCharge? charge = await db.PokPeriodEndCharges.AsNoTracking().FirstOrDefaultAsync(c => c.Id == chargeId, none);
        Subscription? row = await db.Subscriptions.AsNoTracking().FirstOrDefaultAsync(s => s.StudioId == prepared.StudioId, none);
        if (charge is not { Status: PokPeriodEndChargeStatus.Scheduled }
            || charge.NewPokSubscriptionId != prepared.NewPokSubscriptionId
            || row?.PokSubscriptionId != prepared.NewPokSubscriptionId)
        {
            logger.LogWarning("POK period-end charge {ChargeId} of studio {StudioId} changed before the charge; POK was not asked to charge",
                chargeId, prepared.StudioId);
            return new PokSavedCardResult(PokSavedCardOutcome.CardUnavailable, null);
        }

        // The card's source is the studio's own earlier subscription, stored from its row on the server when the
        // charge was scheduled; the client checks again that it belongs to this studio before POK is asked.
        PokSavedCardResult result = await pok.ConfirmWithSavedCardAsync(
            charge.PokMerchantId, charge.NewPokSubscriptionId, charge.SourcePokSubscriptionId, prepared.StudioId.ToString(), none);
        await claim.CommitAsync(none);
        return result;
    }

    // ── 3. settle ────────────────────────────────────────────────────────────────────────────────────────────

    private async Task<PokPeriodEndOutcome> SettleAsync(Guid chargeId, Prepared prepared, PokSavedCardResult? result)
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
            PokSyncResult applied = await sync.ApplyAsync(prepared.StudioId, state, new PokSyncSource(Source), none);
            if (applied.Outcome is not (PokSyncOutcome.Activated or PokSyncOutcome.AlreadyActive or PokSyncOutcome.PeriodExtended
                or PokSyncOutcome.CancelScheduled))
            {
                logger.LogError("POK period-end charge {ChargeId} of studio {StudioId}: POK reports {PokSubscriptionPrefix} active but the sync answered {Outcome}; left for the next run",
                    chargeId, prepared.StudioId, prefix, applied.Outcome);
                return PokPeriodEndOutcome.Waiting;
            }

            if (await CloseAsync(chargeId, prepared.StudioId, PokPeriodEndChargeStatus.Completed, "Charged"))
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
        if (await CloseAsync(chargeId, prepared.StudioId, PokPeriodEndChargeStatus.Failed, code))
            await SendFallbackEmailAsync(chargeId, code);
        return PokPeriodEndOutcome.FellBack;
    }

    /// <summary>Closes the row once (under the lock): false when another worker already closed it, so its email is
    /// sent once.</summary>
    private async Task<bool> CloseAsync(Guid chargeId, Guid studioId, PokPeriodEndChargeStatus status, string code)
    {
        CancellationToken none = CancellationToken.None;
        await using IBookingClaim claim = await db.ClaimSubscriptionAsync(studioId, none);
        PokPeriodEndCharge? charge = await db.PokPeriodEndCharges.FirstOrDefaultAsync(c => c.Id == chargeId, none);
        if (charge is not { Status: PokPeriodEndChargeStatus.Scheduled })
            return false;

        DateTime now = clock.GetUtcNow().UtcDateTime;
        Close(charge, status, code, now);
        Audit(charge);
        await CloseStepUpAsync(charge, moved: status == PokPeriodEndChargeStatus.Completed, now, none);
        await db.SaveChangesAsync(none);
        await claim.CommitAsync(none);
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
            metadata: $$"""{"kind":"{{kind}}","status":"{{status}}","outcome":"{{charge.Outcome}}","pokSubscription":"{{PokIds.PrefixOrNull(charge.NewPokSubscriptionId) ?? ""}}"}"""));
    }

    private static void Close(PokPeriodEndCharge charge, PokPeriodEndChargeStatus status, string code, DateTime now)
    {
        charge.Status = status;
        charge.Outcome = code.Length <= 64 ? code : code[..64];
        charge.ClosedAt = now;
    }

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
        (studio, plan, amount, now) => (
            PokBillingEmails.PeriodEndChargedSubject(plan),
            PokBillingEmails.PeriodEndChargedBody(studio.Name, plan, amount, PokBillingEmails.FormatDateIn(now, studio.Timezone))));

    private Task SendFallbackEmailAsync(Guid chargeId, string? code) => SendEmailAsync(chargeId, "period-end-charge-failed",
        (studio, plan, amount, _) => (
            PokBillingEmails.PeriodEndChargeFailedSubject(plan),
            PokBillingEmails.PeriodEndChargeFailedBody(studio.Name, plan, amount, code)));

    /// <summary>The owner's record of what happened with nobody present. Sent by the worker that closed the row, so at
    /// most once; a failure never undoes the change.</summary>
    private async Task SendEmailAsync(
        Guid chargeId, string kind, Func<Studio, string, string, DateTime, (string Subject, string Body)> compose)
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
            (string subject, string body) = compose(studio, planLabel, MoneyText.Format(charge.Amount, charge.Currency), now);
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
