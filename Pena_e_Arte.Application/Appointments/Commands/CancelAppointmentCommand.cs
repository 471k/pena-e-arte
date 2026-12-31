using MediatR;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Pena_e_Arte.Application.Common;
using Pena_e_Arte.Application.Payments.Commands;
using Pena_e_Arte.Application.Persistence;
using Pena_e_Arte.Domain.Constants;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;
using Pena_e_Arte.Domain.Exceptions;
using Pena_e_Arte.Domain.Interfaces;
using Pena_e_Arte.Domain.Services;
using Pena_e_Arte.Application.Waitlists.Commands;
using Pena_e_Arte.Application.Waitlists.Common;

namespace Pena_e_Arte.Application.Appointments.Commands;

// AuditStudioId is left at its default (null) — AuditLogBehavior falls back to the caller's
// ICurrentTenant.StudioId, which is always set for this tenant-scoped command (both the
// client self-cancel and staff-cancel paths). The audit entry's ActorRole records which
// role actually performed the cancellation.
public record CancelAppointmentCommand(
    Guid AppointmentId,
    CancellationReason Reason = CancellationReason.StudioCancelled) : IRequest, IAuditableCommand
{
    public string AuditAction => AuditActions.AppointmentCancelled;
    public string AuditTargetType => AuditTargetTypes.Appointment;
    public Guid AuditTargetId => AppointmentId;
}

public class CancelAppointmentHandler(
    IAppDbContext db,
    ICurrentTenant tenant,
    ICurrentUser currentUser,
    IRealtimeNotifier realtime,
    ISender sender,
    IJobScheduler jobs,
    IPaymentProvider paymentProvider,
    ILogger<CancelAppointmentHandler> logger,
    TimeProvider time)
    : IRequestHandler<CancelAppointmentCommand>
{
    public async Task Handle(CancelAppointmentCommand command, CancellationToken ct)
    {
        Domain.Entities.Appointment appointment = await db.Appointments
            .FirstOrDefaultAsync(a => a.Id == command.AppointmentId, ct)
            ?? throw new NotFoundException(nameof(Domain.Entities.Appointment), command.AppointmentId);

        bool isClient = currentUser.Role == "client";

        // A client may only cancel their own appointment. 404 (not 403) on mismatch — matches
        // ReviewDesignHandler's scope-violation convention so a guessed appointment id doesn't
        // confirm a valid-but-not-theirs resource exists.
        if (isClient)
        {
            Client? me = await db.FindClientForUserAsync(currentUser, ct);
            if (me is null || me.Id != appointment.ClientId)
                throw new NotFoundException(nameof(Domain.Entities.Appointment), command.AppointmentId);
        }

        if (appointment.Status == AppointmentStatus.Cancelled)
            return;

        if (isClient)
        {
            // Self-cancel is only offered for Pending/Confirmed bookings — matches the
            // "manage your booking" affordance shown on MyBookingsSection.
            if (appointment.Status is not (AppointmentStatus.Pending or AppointmentStatus.Confirmed))
                throw new BusinessRuleViolationException(
                    $"A {appointment.Status} appointment can no longer be self-cancelled.");

            // Nor once it has started (25 Dec 2026): a late cancel keeps or refunds the deposit, and a session that has
            // begun, or was missed, is the studio's to settle.
            if (ClientCancellationPolicy.HasStarted(appointment.Date, time.GetUtcNow().UtcDateTime))
                throw new BusinessRuleViolationException(ClientCancellationPolicy.AlreadyStartedMessage);
        }
        else if (appointment.Status == AppointmentStatus.Completed)
        {
            throw new BusinessRuleViolationException("Completed appointments cannot be cancelled.");
        }
        else if (command.Reason == CancellationReason.StudioDeclined
                 && appointment.Status != AppointmentStatus.Pending)
        {
            // Declining answers a request; a booking the studio already confirmed is cancelled.
            throw new BusinessRuleViolationException(
                "Only a booking request can be declined; cancel a confirmed appointment instead.");
        }

        appointment.Status = AppointmentStatus.Cancelled;
        appointment.CancellationReason = isClient ? CancellationReason.ClientCancelled : command.Reason;
        appointment.UpdatedAt = DateTime.UtcNow;

        // Auto-FIFO waitlist match: notify only the first still-Waiting entry that covers this
        // now-freed slot (ArtistId null-or-matching, PreferredDateFrom/To covering the
        // appointment's date). The entity mutation is included in this same SaveChangesAsync
        // below; the actual notification dispatch happens after the existing
        // SendAppointmentCancellationCommand send, matching this handler's own "notify after
        // save" convention.
        // The cancellation isn't saved yet, so the row still holds the slot: exclude it from the match's
        // availability check (C09: a cascade only offers a slot it has confirmed is free).
        Guid? waitlistMatchId = await db.ClaimNextMatchAsync(
            appointment.StudioId, appointment.ArtistId, appointment.Date, appointment.DurationMinutes,
            freedAppointmentId: appointment.Id, ct);

        // Refund deposit. Studio-initiated cancellation always refunds 100% (unchanged).
        // Client self-cancellation refunds per ClientCancellationPolicy — full refund with
        // enough notice, otherwise the studio's configured late-cancel percentage (0% by
        // default, i.e. the deposit is forfeited). DepositStatus is only ever set to Refunded
        // when a refund actually happened — a Pending/Failed card intent never took the
        // client's money, so there's nothing to refund.
        Domain.Entities.Payment? payment = await db.Payments
            .FirstOrDefaultAsync(p => p.AppointmentId == appointment.Id, ct);

        // What this cancellation did with the client's money, for the client's messages below.
        decimal? refundedNow = null;
        bool depositForfeited = false;

        if (payment is not null)
        {
            int refundPercent = isClient
                ? await ResolveClientRefundPercentAsync(appointment, ct)
                : 100;

            // The money decision — which provider action, on what base amount, rounded how, and the
            // resulting statuses — is made by CancellationOutcome, the same function the
            // cancellation preview (GetCancellationPreviewQuery) calls, so what the client is shown
            // before confirming and what happens here cannot drift apart. This handler performs the
            // provider I/O the decision implies, exactly as before the extraction.
            CancellationDecision decision = CancellationOutcome.Decide(payment, refundPercent);

            // A card refund POK would refuse (older than its 55-day window, CardRefundWindow) refuses the
            // cancellation with a clear message instead of POK's error, in the caller's own words. The preview asks
            // the same question, so it shows this before the caller confirms. Mostly data from before the 50-day
            // booking limit, or POK counting differently from us.
            if (CardRefundWindow.BlocksRefund(decision, payment, time.GetUtcNow().UtcDateTime))
                throw new CardRefundWindowClosedException(RefundWindowClosedMessage(isClient));

            switch (decision.ProviderAction)
            {
                case CancellationProviderAction.ReleaseHold:
                case CancellationProviderAction.CaptureWhole:
                case CancellationProviderAction.CaptureKeptShare:
                    // A held deposit (Captured, card, provider reference present).
                    await SettleHeldDepositAsync(payment, appointment, decision, ct);
                    break;

                case CancellationProviderAction.Refund:
                    // An already-charged card deposit (Paid), full or partial refund.
                    // Explicit amount even for a full refund: POK rejects a refund without one.
                    try
                    {
                        await paymentProvider.RefundAsync(payment.StudioId, payment.ProviderReferenceId!, decision.RefundAmount, payment.Currency, ct);
                    }
                    catch (CardRefundWindowClosedException)
                    {
                        // POK refused for its refund age limit although our own check passed (POK counts from
                        // something else). Same refusal, in the caller's words; never the provider's text.
                        throw new CardRefundWindowClosedException(RefundWindowClosedMessage(isClient));
                    }
                    ApplyStatuses(payment, appointment, decision);
                    payment.RefundedAmount = decision.RefundAmount;
                    refundedNow = decision.RefundAmount;
                    break;

                case CancellationProviderAction.None:
                    // Late cancellation, 0% refund, of an already-charged (Paid) card deposit: the
                    // studio keeps it with no provider call (Forfeited; payment row left as Paid).
                    //
                    // CashPending: deliberately NOT subject to ClientCancellationPolicy, for both
                    // staff and client cancellations — the client only declared an intent to pay
                    // cash (DeclareCashDepositCommand); no money has actually changed hands yet (that
                    // only happens via ConfirmCashDepositCommand, which moves the payment to Paid).
                    // There is nothing to forfeit or partially refund from an amount that was never
                    // collected, regardless of how much notice was given — mirrors the no-op behavior
                    // for an unauthorized/never-captured card payment. Closed as Refunded.
                    //
                    // Anything else (no money taken, or money the platform can't move) is untouched:
                    // the decision carries no resulting statuses.
                    ApplyStatuses(payment, appointment, decision);
                    depositForfeited = decision.ResultingDepositStatus == DepositStatus.Forfeited;
                    break;
            }

            if (decision.ResultingDepositStatus is not null)
                payment.UpdatedAt = DateTime.UtcNow;
        }

        await db.SaveChangesAsync(ct);

        // Cancel scheduled reminder jobs only once the cancellation is saved: a provider failure
        // above (e.g. POK refusing a partial capture) refuses the cancellation, and the appointment
        // must keep its reminders.
        jobs.CancelAppointmentJobs(appointment.ReminderJobId48h, appointment.ReminderJobId24h);

        await realtime.NotifyStudioAsync(
            tenant.StudioId, "AppointmentCancelled", new { command.AppointmentId }, ct);

        await sender.Send(new SendAppointmentCancellationCommand(appointment.Id, refundedNow, depositForfeited), ct);

        // Same "Refund processed" email + SMS an owner-issued refund sends, so a cancel-refund is
        // never silent about the money (C-11 production test, 28 Oct 2026).
        if (refundedNow is decimal refunded && payment is not null)
            await sender.Send(new SendPaymentRefundedNotificationCommand(payment.Id, refunded), ct);
        jobs.EnqueueWebhookDelivery(tenant.StudioId, "appointment.cancelled", appointment.Id);

        if (waitlistMatchId is Guid matchId)
            await sender.Send(new SendWaitlistSlotAvailableNotificationCommand(matchId), ct);
    }

    /// <summary>
    /// A held deposit (PaymentStatus.Captured = authorised, never captured) has nothing to refund:
    /// releasing the hold IS the refund, and keeping part of it means capturing only that part
    /// (POK: one capture per order, capped at the authorised amount; the release gate's T5b
    /// verifies that the remainder is released). Amounts are based on payment.Amount, the
    /// authorised amount. The refund share is rounded first, exactly like the Paid branch, so both
    /// paths round the same way — both computed by CancellationOutcome, which this method follows.
    /// </summary>
    private async Task SettleHeldDepositAsync(
        Domain.Entities.Payment payment, Domain.Entities.Appointment appointment, CancellationDecision decision, CancellationToken ct)
    {
        string providerReferenceId = payment.ProviderReferenceId!;

        if (decision.ProviderAction == CancellationProviderAction.ReleaseHold)
        {
            // Full refund: release the hold.
            try
            {
                await paymentProvider.CancelAsync(payment.StudioId, providerReferenceId, ct);
            }
            catch (ServiceUnavailableException)
            {
                // POK answered, but refused the release. If it reports the hold already gone (lapsed,
                // cancelled, never paid or not found), there is nothing to release, so the
                // cancellation goes ahead. If the hold is still there or was already charged (e.g.
                // captured in the POK dashboard), rethrow: the cancellation is refused and retried,
                // never marked released on a guess. A failed status read also propagates.
                PaymentProviderStatus? status = await paymentProvider.GetStatusAsync(
                    payment.StudioId, providerReferenceId, ct);
                if (status is PaymentProviderStatus.Authorized or PaymentProviderStatus.Captured
                    or PaymentProviderStatus.Refunded)
                    throw;
                logger.LogWarning(
                    "POK refused to release the hold for payment {PaymentId} in studio {StudioId}, but reports it gone ({ProviderStatus}); cancelling anyway.",
                    payment.Id, payment.StudioId, status);
            }
            // Any other failure (studio not connected, POK unreachable or timed out) propagates:
            // 422/500, the cancellation is refused and the caller retries. The refund path for an
            // already-charged deposit behaves the same way.
            ApplyStatuses(payment, appointment, decision);   // Refunded / Refunded
            payment.RefundedAmount = decision.RefundAmount;  // the whole authorised amount
            return;
        }

        if (decision.ProviderAction == CancellationProviderAction.CaptureWhole)
        {
            // Forfeit (0%): the studio keeps the whole deposit, which for a held deposit means
            // capturing it — the old code made no provider call, so the hold lapsed and nothing was
            // collected. If the capture fails for ANY provider reason (POK error, order gone, POK
            // unreachable or timed out, studio not connected), never block the cancellation: the
            // deposit stays on hold ("Capture deposit" still works), and PaymentReconciliationJob
            // promotes it if POK did capture, or marks it Failed if the hold is gone. Only the
            // caller's own cancellation propagates. The try holds nothing but the provider call and
            // two property sets, so the broad catch hides nothing else.
            try
            {
                await paymentProvider.CaptureAsync(payment.StudioId, providerReferenceId, ct);
                payment.Status = decision.ResultingPaymentStatus!.Value;   // Paid
                payment.PaidAt = DateTime.UtcNow;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                // Never pass ex: NotFoundException's message carries the full POK order id.
                logger.LogWarning(
                    "Forfeit capture failed ({ErrorType}) for payment {PaymentId} in studio {StudioId}; the deposit stays on hold for the owner to capture.",
                    ex.GetType().Name, payment.Id, payment.StudioId);
            }
            appointment.DepositStatus = decision.ResultingDepositStatus!.Value;   // Forfeited
            return;
        }

        // Partial: capture the share the studio keeps; POK releases the rest. A failure propagates
        // (503, or 422/500 when the studio isn't connected or POK is unreachable), so the
        // cancellation is refused and the client retries — the outcome Phi confirmed at the
        // release gate's C0 (D2). Never fall back to a full capture: that would charge the client
        // more than the policy allows. If the hold is already gone, the client stays blocked until
        // PaymentReconciliationJob marks the payment Failed.
        await paymentProvider.CaptureAsync(payment.StudioId, providerReferenceId, decision.KeptAmount, payment.Currency, ct);
        ApplyStatuses(payment, appointment, decision);    // Refunded (partial "refund" = the released remainder) / Refunded
        payment.PaidAt = DateTime.UtcNow;                  // revenue counts the kept share (PaidAt != null)
        payment.RefundedAmount = decision.RefundAmount;
    }

    // A client is never shown the studio's instructions (pay the client back another way).
    internal static string RefundWindowClosedMessage(bool isClient) => isClient
        ? CardRefundWindowClosedException.ClientMessage
        : CardRefundWindowClosedException.StaffCancelMessage;

    // Writes the statuses the decision settled on; a null status means "leave it as it is".
    private static void ApplyStatuses(
        Domain.Entities.Payment payment, Domain.Entities.Appointment appointment, CancellationDecision decision)
    {
        if (decision.ResultingPaymentStatus is PaymentStatus paymentStatus)
            payment.Status = paymentStatus;
        if (decision.ResultingDepositStatus is DepositStatus depositStatus)
            appointment.DepositStatus = depositStatus;
    }

    private async Task<int> ResolveClientRefundPercentAsync(
        Domain.Entities.Appointment appointment, CancellationToken ct)
    {
        DepositRule? rule = await db.DepositRules
            .Where(r => r.IsActive)
            .OrderByDescending(r => r.UpdatedAt)
            .FirstOrDefaultAsync(ct);

        return ClientCancellationPolicy.ResolveRefundPercent(rule, appointment.Date, time.GetUtcNow().UtcDateTime);
    }
}
