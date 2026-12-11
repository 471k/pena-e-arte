using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Money;

namespace Pena_e_Arte.Application.Billing.PokSubscriptions;

/// <summary>What a POK cancel did: POK's answer and how the studio's row was brought in line with it.</summary>
public sealed record PokCancelResult(PokSubscriptionInfo Pok, PokSyncResult Sync);

/// <summary>W1 S4b: a refund TattooOS owes after a POK cancel, paid by bank transfer (POK has no subscription refund).
/// <paramref name="Charge"/> is the POK charge refunded (one refund per charge, unique index); MonthsUsed and
/// MonthlyReferencePrice are 0 when the rule isn't the yearly formula. <paramref name="ForUpgrade"/> (W1 S4c): owed
/// because the owner moved to a higher plan, not because the plan was cancelled (the email says which).</summary>
public sealed record OwedRefund(
    Guid SubscriptionId, Guid StudioId, SubscriptionInvoicePayment Charge, decimal Amount, int MonthsUsed,
    decimal MonthlyReferencePrice, RefundRule Rule, Guid InitiatedByUserId, string? AdminReason, bool ForUpgrade = false);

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
    IAppDbContext db,
    IPokSubscriptionClient pok,
    PokSubscriptionSync sync,
    INotificationService notifications,
    IBillingProviderSettings settings,
    ILogger<PokCancellation> logger)
{
    public const string RejectedByPok =
        "POK refused to cancel this subscription, so nothing was changed. Try again in a few minutes; if it keeps " +
        "happening, contact support.";

    /// <param name="atPeriodEnd">True: no further charge, the plan runs to the period end, then Free (owner, monthly).
    /// False: ends now and the studio moves to Free at once (admin, suspension).</param>
    /// <param name="source">Who cancelled, for the logs and the revenue rows (a handler or job name).</param>
    /// <param name="scheduledChange">W1 S4c: a downgrade (with <paramref name="atPeriodEnd"/> true): the new plan is
    /// stored as pending when POK's answer is applied, never before POK accepted.</param>
    public async Task<PokCancelResult> CancelAsync(
        PokBilledSubscription billed, bool atPeriodEnd, string source, CancellationToken ct,
        PokScheduledChange? scheduledChange = null)
    {
        // W9: nothing reaches POK with Billing:Provider = None (the one typed refusal, before anything changes).
        PaidPlans.EnsureAvailable(settings);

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

        // S5B-A: an end asked for now (an admin's cancel, a suspension, the owner's immediate cancel) is never taken for
        // the period end, so no period-end charge follows it. POK's own canceled event can be applied first (it can't
        // tell who asked, and keeps the plan for the charge) and the sync below then finds the row moved on: the
        // charge scheduled from this subscription is closed either way.
        PokSyncResult result = await sync.ApplyAsync(studioId, info,
            new PokSyncSource(source, ScheduledChange: scheduledChange, EndedNow: !atPeriodEnd), ct);
        if (!atPeriodEnd)
            await sync.StopScheduledChargeAsync(studioId, billed.PokSubscriptionId, source, ct);
        logger.LogInformation("POK cancel of {PokSubscriptionPrefix} for studio {StudioId} ({Source}, at period end {AtPeriodEnd}): POK {PokStatus}, {Outcome}",
            prefix, studioId, source, atPeriodEnd, info.Status, result.Outcome);
        return new PokCancelResult(info, result);
    }

    /// <summary>
    /// RUN8 YRCX1 (Phi, 10 Dec 2026): ends at once, in TattooOS only, a POK subscription that is already set to end at its
    /// period end (the owner cancelled on POK's page, or a change is scheduled). <b>POK is not called</b>: a subscription
    /// set to end is never charged again, and whether POK accepts an immediate cancel on one is untested. The row is moved
    /// exactly as POK's <c>canceled</c> answer moves it (the same <see cref="PokSubscriptionSync.ApplyAsync"/>, ended now:
    /// Free at once, one churn row, the "now on Free" email, any scheduled period-end charge closed). That clears the
    /// stored POK id, so POK's own <c>canceled</c> event at the period end finds the row moved and changes nothing.
    /// </summary>
    /// <returns>True when the studio moved to Free; false when the row had already moved on (nothing changed).</returns>
    public async Task<bool> EndAlreadyEndingAsync(PokBilledSubscription billed, string source, DateTime now, CancellationToken ct)
    {
        Subscription row = billed.Subscription;
        if (!row.CancelAtPeriodEnd)
            throw new InvalidOperationException("Only a POK subscription already set to end is ended without calling POK.");

        Guid studioId = row.StudioId;
        // What POK will say at the period end, said now: canceled, at least one paid cycle (the plan was activated).
        PokSubscriptionInfo endedNow = new(
            billed.PokSubscriptionId, PlanId: string.Empty, PokSubscriptionSync.Canceled, ExternalCustomerId: null,
            CurrentPeriodStart: null, row.CurrentPeriodEnd, NextChargeAt: null, TrialEndAt: null, CyclesCompleted: 1,
            CancelAtPeriodEnd: true, CanceledAt: now, EndedAt: now, ConfirmUrl: null);
        PokSyncResult result = await sync.ApplyAsync(studioId, endedNow, new PokSyncSource(source, EndedNow: true), ct);
        await sync.StopScheduledChargeAsync(studioId, billed.PokSubscriptionId, source, ct);
        logger.LogInformation("POK subscription {PokSubscriptionPrefix} of studio {StudioId} was already ending; ended now in TattooOS without calling POK ({Source}): {Outcome}",
            PokIds.Prefix(billed.PokSubscriptionId), studioId, source, result.Outcome);
        return result.Outcome == PokSyncOutcome.DroppedToFree;
    }

    /// <summary>
    /// W1 S4b: records a refund owed by bank transfer (Method BankTransfer; Pending = owed, or Succeeded at once when the
    /// amount is 0, the admin's recorded "no refund") and, when money is owed, emails the owner the amount (Terms §8(g)).
    /// Called after POK accepted the cancel. Idempotent per charge: a charge already refunded (a retried request) records
    /// nothing and returns null. If the save fails, the cancellation has still happened on POK: an Error is logged with
    /// the studio, amount and currency (no personal data) so the refund is settled by hand, and the exception propagates.
    /// </summary>
    public async Task<SubscriptionRefund?> RecordOwedRefundAsync(OwedRefund owed, DateTime now, CancellationToken ct)
    {
        if (await db.SubscriptionRefunds.AnyAsync(r => r.SubscriptionInvoicePaymentId == owed.Charge.Id, ct))
        {
            logger.LogInformation("Refund for studio {StudioId} already recorded for this charge; nothing added", owed.StudioId);
            return null;
        }

        SubscriptionRefund refund = new()
        {
            SubscriptionId = owed.SubscriptionId,
            StudioId = owed.StudioId,
            SubscriptionInvoicePaymentId = owed.Charge.Id,
            Method = RefundMethod.BankTransfer,
            Amount = owed.Amount,
            Currency = owed.Charge.Currency,
            MonthsUsed = owed.MonthsUsed,
            AmountPaid = owed.Charge.AmountPaid,
            MonthlyReferencePrice = owed.MonthlyReferencePrice,
            Rule = owed.Rule,
            InitiatedByUserId = owed.InitiatedByUserId,
            AdminReason = owed.AdminReason,
            Status = owed.Amount > 0m ? RefundStatus.Pending : RefundStatus.Succeeded,
            CreatedAt = now,
        };
        db.SubscriptionRefunds.Add(refund);
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex)
        {
            db.SubscriptionRefunds.Remove(refund);
            if (await db.SubscriptionRefunds.AsNoTracking().AnyAsync(r => r.SubscriptionInvoicePaymentId == owed.Charge.Id, ct))
                return null; // a concurrent request recorded it first
            logger.LogError(ex, "Refund owed NOT recorded for studio {StudioId}: {Amount} {Currency} ({Rule}); POK already cancelled, settle it by hand",
                owed.StudioId, owed.Amount, owed.Charge.Currency, owed.Rule);
            throw;
        }

        logger.LogInformation("Refund owed recorded for studio {StudioId}: {Amount} {Currency} ({Rule}), by bank transfer",
            owed.StudioId, owed.Amount, owed.Charge.Currency, owed.Rule);

        if (owed.Amount > 0m && await db.Studios.FirstOrDefaultAsync(s => s.Id == owed.StudioId, ct) is { } studio)
        {
            string amount = MoneyText.Format(owed.Amount, owed.Charge.Currency);
            await PokBillingEmails.SendAsync(db, notifications, studio,
                PokBillingEmails.RefundOwedSubject(amount), PokBillingEmails.RefundOwedBody(studio.Name, amount, owed.ForUpgrade),
                now, logger, "refund-owed", ct);
            await db.SaveChangesAsync(ct);
        }

        return refund;
    }

    private static bool IsEnded(string status) =>
        status is PokSubscriptionSync.Canceled or PokSubscriptionSync.Unpaid or PokSubscriptionSync.Expired;
}
