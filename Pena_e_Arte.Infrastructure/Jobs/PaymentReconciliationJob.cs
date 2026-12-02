using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Infrastructure.Jobs;

/// <summary>
/// Source of truth for Flow A card payment state (ADR-0001: webhooks and widget callbacks are
/// triggers, never facts). Every pass asks the provider BEFORE changing local state; no pass ever
/// cancels a hold the client has authorised on a live appointment (a hold authorised on a CANCELLED
/// appointment is released). Runs daily (Program.cs, Cron.Daily(2)) and on every POK webhook
/// (JobScheduler.TriggerPaymentReconciliationNow).
/// </summary>
public class PaymentReconciliationJob(
    IAppDbContext db, IPaymentProvider paymentProvider, IJobScheduler jobScheduler, ILogger<PaymentReconciliationJob> logger)
{
    public async Task RunAsync(CancellationToken ct = default)
    {
        (int held, int heldFailed) = await ReconcileHeldAsync(ct);
        (int pending, int pendingFailed) = await ReconcilePendingAsync(ct);

        // Each transition has its own line above; this one says the run happened and how much it saw,
        // zero included (architecture.md "Jobs: one line per run").
        logger.LogInformation(
            "PaymentReconciliationJob checked {Held} held and {Pending} pending card payment(s); {Failed} failed to check",
            held, pending, heldFailed + pendingFailed);
    }

    /// <summary>
    /// Held deposits (PaymentStatus.Captured = authorised, not yet captured): promote to Paid when the
    /// provider reports the capture happened elsewhere (e.g. in the POK dashboard); mark Failed when
    /// the provider reports the hold is gone, so "Capture deposit" stops offering an impossible action;
    /// release a hold left on a CANCELLED appointment, or refund it in full if it was captured there
    /// (unless it is a forfeit, which the studio keeps).
    /// </summary>
    private async Task<(int Checked, int Failed)> ReconcileHeldAsync(CancellationToken ct)
    {
        int failed = 0;
        List<Payment> held = await db.Payments
            .IgnoreQueryFilters()
            .Include(p => p.Appointment)
            .Where(p => p.Status == PaymentStatus.Captured
                     && p.Method == ClientPaymentMethod.Card
                     && p.ProviderReferenceId != null
                     && p.DeletedAt == null)
            .ToListAsync(ct);

        foreach (Payment payment in held)
        {
            try
            {
                PaymentProviderStatus? status = await paymentProvider.GetStatusAsync(
                    payment.StudioId, payment.ProviderReferenceId!, ct);
                DateTime now = DateTime.UtcNow;
                RecordProviderAnswer(payment, status, now);
                bool tellOwnerHoldLost = false;
                bool tellClientPaid = false;

                switch (status)
                {
                    case PaymentProviderStatus.Captured
                        when payment.Appointment.Status == AppointmentStatus.Cancelled
                          && payment.Appointment.DepositStatus != DepositStatus.Forfeited:
                        // Held on a cancelled appointment, then captured before this job could release
                        // it (in the POK dashboard, say). Only the cancel-then-heal race leaves a
                        // non-forfeit hold on a cancelled appointment: every money branch of the
                        // cancellation either settles the hold or refuses. So the cancellation applied
                        // no policy, and this job can't apply one afterwards: refund in full, exactly
                        // like ReconcilePendingAsync's charged twin. Before this, the row became Paid
                        // with only a log line, then left the job and every owner view for good.
                        // A failed refund throws before the save: the row stays held and is retried
                        // on the next run, and the owner's "Not settled yet" lists it meanwhile (as a
                        // provider disagreement, or as check overdue).
                        // The amount is explicit: POK rejects a refund without one.
                        await paymentProvider.RefundAsync(
                            payment.StudioId, payment.ProviderReferenceId!, payment.Amount, payment.Currency, ct);
                        payment.Status = PaymentStatus.Refunded;
                        payment.PaidAt = now; // the card WAS charged: "Deposit refunded", kept 0
                        payment.RefundedAmount = payment.Amount;
                        payment.UpdatedAt = now;
                        payment.Appointment.DepositStatus = DepositStatus.Refunded;
                        payment.Appointment.UpdatedAt = now;
                        logger.LogWarning(
                            "Held deposit {PaymentId} for studio {StudioId} was captured at the provider on a cancelled appointment; refunded in full.",
                            payment.Id, payment.StudioId);
                        break;
                    case PaymentProviderStatus.Captured:
                        MarkPaid(payment, now);
                        if (payment.Appointment.Status == AppointmentStatus.Cancelled)
                            // A late-cancel forfeit whose capture POK refused at cancellation time, now
                            // captured: the studio keeps it, as its policy said. MarkPaid keeps Forfeited.
                            logger.LogInformation(
                                "Forfeited deposit {PaymentId} for studio {StudioId} was captured at the provider; the studio keeps it.",
                                payment.Id, payment.StudioId);
                        else
                            tellClientPaid = true; // captured in the POK dashboard: same email as "Capture deposit"
                        break;
                    case PaymentProviderStatus.Canceled or PaymentProviderStatus.Failed:
                        payment.Status = PaymentStatus.Failed;
                        payment.UpdatedAt = now;
                        logger.LogWarning(
                            "Held deposit {PaymentId} for studio {StudioId} lost its provider hold ({ProviderStatus}); marked Failed.",
                            payment.Id, payment.StudioId, status);
                        // C-15: the owner expected to charge this. Not on a cancelled appointment, where
                        // nothing was left to charge — except a forfeit the studio was keeping.
                        tellOwnerHoldLost = payment.Appointment.Status != AppointmentStatus.Cancelled
                            || payment.Appointment.DepositStatus == DepositStatus.Forfeited;
                        break;
                    case PaymentProviderStatus.Authorized
                        when payment.Appointment.Status == AppointmentStatus.Cancelled
                          && payment.Appointment.DepositStatus != DepositStatus.Forfeited:
                        // The cancellation saw a Pending payment, so it settled nothing; then a heal path
                        // moved the order to held. The heal paths (ConfirmCardPaymentCommand,
                        // CreateDepositPaymentCommand's resume branch, which the saved-card flow shares,
                        // and DeclareCashDepositCommand) all refuse a cancelled appointment now, so
                        // what's left is a race: a heal that read the appointment just before the
                        // cancellation saved. Release it, exactly like ReconcilePendingAsync does. A B3
                        // forfeit whose capture POK refused is Forfeited and stays held for the owner
                        // to capture.
                        await paymentProvider.CancelAsync(payment.StudioId, payment.ProviderReferenceId!, ct);
                        payment.Status = PaymentStatus.Refunded;
                        payment.RefundedAmount = payment.Amount;
                        payment.UpdatedAt = now;
                        payment.Appointment.DepositStatus = DepositStatus.Refunded;
                        payment.Appointment.UpdatedAt = now;
                        logger.LogWarning(
                            "Held deposit {PaymentId} for studio {StudioId} was on a cancelled appointment; hold released.",
                            payment.Id, payment.StudioId);
                        break;
                    case PaymentProviderStatus.Authorized:
                        break; // still held
                    default:
                        logger.LogWarning(
                            "Held deposit {PaymentId} for studio {StudioId} has unexpected provider status {ProviderStatus}; left unchanged.",
                            payment.Id, payment.StudioId, status);
                        break;
                }

                // Save per payment, like ReconcilePendingAsync: a provider side effect (the release
                // above) is never left unrecorded because a later payment's save failed.
                await db.SaveChangesAsync(ct);

                // Only after the Failed status is saved, so the notification job finds it.
                if (tellOwnerHoldLost)
                {
                    try
                    {
                        jobScheduler.EnqueueDepositHoldLostNotification(payment.Id);
                    }
                    catch (Exception ex) when (ex is not OperationCanceledException)
                    {
                        // The status change is saved; only the email is missed. The payment page still shows Failed.
                        logger.LogError(ex, "Could not queue the hold-lost notification for payment {PaymentId}.", payment.Id);
                    }
                }
                if (tellClientPaid)
                    QueueDepositPaidNotification(payment);
            }
            catch (CardRefundWindowClosedException)
            {
                // POK refuses this refund for good (older than its 55-day window, CardRefundWindow). Nothing was saved,
                // so the row is tried again next run and stays in the owner's "Not settled yet" list. Its own message
                // at Warning, to tell it apart from an outage; never ex (no POK order id in logs).
                logger.LogWarning(
                    "POK refused to refund held payment {PaymentId} for studio {StudioId}: older than POK's refund window. Retried next run; the owner sees it as not settled.",
                    payment.Id, payment.StudioId);
                failed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // One studio's provider failure must not abort reconciliation for every other studio.
                logger.LogError(ex, "Failed to reconcile held payment {PaymentId} for studio {StudioId}.", payment.Id, payment.StudioId);
                failed++;
            }
        }
        return (held.Count, failed);
    }

    /// <summary>
    /// Pending card payments: ask the provider FIRST. Heal anything the client already authorised or
    /// paid on a live appointment (the widget's confirm call never ran — closed tab, dropped
    /// connection, 3DS redirect). Release anything authorised on a cancelled appointment. Only then
    /// cancel unpaid orders that are past HoldExpiresAt (legacy rows without one: on an appointment
    /// more than three days in the past) or whose appointment was cancelled. Replaces the former
    /// CancelStalePending/ReleaseExpiredHolds passes, which cancelled authorised holds without checking.
    /// </summary>
    private async Task<(int Checked, int Failed)> ReconcilePendingAsync(CancellationToken ct)
    {
        int failed = 0;
        List<Payment> pending = await db.Payments
            .IgnoreQueryFilters()
            .Include(p => p.Appointment)
            .Where(p => p.Status == PaymentStatus.Pending
                     && p.Method == ClientPaymentMethod.Card
                     && p.ProviderReferenceId != null
                     && p.DeletedAt == null)
            .ToListAsync(ct);

        DateTime now = DateTime.UtcNow;

        foreach (Payment payment in pending)
        {
            string providerReferenceId = payment.ProviderReferenceId!;
            bool appointmentCancelled = payment.Appointment.Status == AppointmentStatus.Cancelled;
            // HoldExpiresAt when set, else the legacy appointment-date rule: PaymentReleaseRule owns it,
            // so the owner's unsettled-payments view shows the same deadline this pass acts on.
            bool expiredOrStale = PaymentReleaseRule.DeadlineFor(payment.HoldExpiresAt, payment.Appointment.Date) < now;
            bool releasable = expiredOrStale || appointmentCancelled;
            bool tellClientPaid = false;
            try
            {
                PaymentProviderStatus? status = await paymentProvider.GetStatusAsync(
                    payment.StudioId, providerReferenceId, ct);

                // Provider side effects first. They target THIS order only, so they are right even if
                // B4 has meanwhile released it and minted a fresh order on the same row (B4 releases
                // the old order too).
                if ((status == PaymentProviderStatus.Pending && releasable)
                    || (status == PaymentProviderStatus.Authorized && appointmentCancelled))
                    await paymentProvider.CancelAsync(payment.StudioId, providerReferenceId, ct);
                // Paid after (or racing) the cancellation: card deposits are charged when the client
                // pays (C-4), so this is the charged twin of the authorised case above. Refund it in
                // full, exactly as that case releases the hold in full. The amount is explicit: POK
                // rejects a refund without one.
                if (status == PaymentProviderStatus.Captured && appointmentCancelled)
                    await paymentProvider.RefundAsync(payment.StudioId, providerReferenceId, payment.Amount, payment.Currency, ct);

                // Then re-read right before mutating: never apply this order's verdict to a newer order.
                string? currentReference = await db.Payments
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(p => p.Id == payment.Id)
                    .Select(p => p.ProviderReferenceId)
                    .SingleAsync(ct);
                if (currentReference != providerReferenceId)
                    continue;

                // Recorded only now: an answer about a replaced order says nothing about the row's new one.
                RecordProviderAnswer(payment, status, now);

                switch (status)
                {
                    case PaymentProviderStatus.Authorized when appointmentCancelled:
                        // Authorised after (or racing) the cancellation: the hold was released above;
                        // never heal it to held. Same outcome as cancelling a held deposit with a
                        // full refund (B3). Deliberate: the late-cancel policy is NOT applied here.
                        // The cancellation saw a Pending payment, so it applied no policy, and this
                        // job can't apply one retroactively. The client-favourable release is
                        // recorded in the go-live backlog doc.
                        payment.Status = PaymentStatus.Refunded;
                        payment.RefundedAmount = payment.Amount;
                        payment.UpdatedAt = now;
                        payment.Appointment.DepositStatus = DepositStatus.Refunded;
                        payment.Appointment.UpdatedAt = now;
                        logger.LogWarning(
                            "Pending payment {PaymentId} for studio {StudioId} was authorised on a cancelled appointment; hold released.",
                            payment.Id, payment.StudioId);
                        break;
                    case PaymentProviderStatus.Authorized:
                        payment.Status = PaymentStatus.Captured; // held — the owner captures it
                        payment.UpdatedAt = now;
                        logger.LogInformation(
                            "Pending payment {PaymentId} for studio {StudioId} was authorised at the provider; healed to held.",
                            payment.Id, payment.StudioId);
                        break;
                    case PaymentProviderStatus.Captured when appointmentCancelled:
                        // Refunded in full above. PaidAt is set because the card WAS charged: the client
                        // sees "Deposit refunded", not "Hold released", and revenue counts the kept 0.
                        payment.Status = PaymentStatus.Refunded;
                        payment.PaidAt = now;
                        payment.RefundedAmount = payment.Amount;
                        payment.UpdatedAt = now;
                        payment.Appointment.DepositStatus = DepositStatus.Refunded;
                        payment.Appointment.UpdatedAt = now;
                        logger.LogWarning(
                            "Payment {PaymentId} for studio {StudioId} was paid at the provider on a cancelled appointment; refunded in full.",
                            payment.Id, payment.StudioId);
                        break;
                    case PaymentProviderStatus.Captured:
                        MarkPaid(payment, now);
                        tellClientPaid = true;
                        break;
                    case PaymentProviderStatus.Pending when releasable:
                        payment.Status = PaymentStatus.Failed; // the unpaid order was cancelled above
                        payment.UpdatedAt = now;
                        break;
                    case PaymentProviderStatus.Canceled or PaymentProviderStatus.Failed:
                    case null when releasable:
                        payment.Status = PaymentStatus.Failed; // nothing left to cancel at the provider
                        payment.UpdatedAt = now;
                        break;
                    case PaymentProviderStatus.Refunded:
                        logger.LogWarning(
                            "Pending payment {PaymentId} for studio {StudioId} is refunded at the provider; left unchanged for manual review.",
                            payment.Id, payment.StudioId);
                        break;
                        // Pending or null, not yet releasable: leave for a later run.
                }

                // Save per payment: only DB work (no provider call) between the re-read and this write.
                await db.SaveChangesAsync(ct);

                // Only after Paid is saved, so the notification finds it.
                if (tellClientPaid)
                    QueueDepositPaidNotification(payment);
            }
            catch (CardRefundWindowClosedException)
            {
                // As in ReconcileHeldAsync: a permanent POK refusal, retried next run, logged on its own without ex.
                logger.LogWarning(
                    "POK refused to refund pending payment {PaymentId} for studio {StudioId}: older than POK's refund window. Retried next run; the owner sees it as not settled.",
                    payment.Id, payment.StudioId);
                failed++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogError(ex, "Failed to reconcile pending payment {PaymentId} for studio {StudioId}.", payment.Id, payment.StudioId);
                failed++;
            }
        }
        return (pending.Count, failed);
    }

    /// <summary>
    /// What the owner's unsettled-payments view (E05b-2) shows as "last checked with the provider". Pure
    /// observation, written by the same per-payment save as the pass's own changes; no decision reads it.
    /// </summary>
    private static void RecordProviderAnswer(Payment payment, PaymentProviderStatus? status, DateTime now)
    {
        payment.ProviderCheckedAt = now;
        payment.ProviderStatusAtCheck = status;
    }

    private void QueueDepositPaidNotification(Payment payment)
    {
        try
        {
            jobScheduler.EnqueueDepositPaidNotification(payment.Id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            // Paid is saved; only the client's "deposit received" email is missed.
            logger.LogError(ex, "Could not queue the deposit-paid notification for payment {PaymentId}.", payment.Id);
        }
    }

    private static void MarkPaid(Payment payment, DateTime now)
    {
        payment.Status = PaymentStatus.Paid;
        payment.PaidAt = now;
        payment.UpdatedAt = now;
        // A forfeited deposit that is captured later (after B3's failed forfeit capture) stays
        // Forfeited: that is the more informative state. This covers a capture made in the POK
        // dashboard; B3 adds the same guard to CaptureDepositCommand for the in-app button.
        if (payment.Appointment.DepositStatus != DepositStatus.Forfeited)
            payment.Appointment.DepositStatus = DepositStatus.Paid;
        payment.Appointment.UpdatedAt = now;
    }
}
