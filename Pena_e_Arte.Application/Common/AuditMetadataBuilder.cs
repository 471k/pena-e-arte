using System.Text.Json;
using Pena_e_Arte.Application.Appointments.Commands;
using Pena_e_Arte.Application.Billing.Commands;
using Pena_e_Arte.Application.Clients.Commands;
using Pena_e_Arte.Application.Feedback.Commands;
using Pena_e_Arte.Application.GiftCards.Commands;
using Pena_e_Arte.Application.Instagram.Commands;
using Pena_e_Arte.Application.Payments.Commands;
using Pena_e_Arte.Application.Plans.Commands;
using Pena_e_Arte.Application.Platform.Commands;
using Pena_e_Arte.Application.Social.Commands;
using Pena_e_Arte.Application.Support.Commands;
using Pena_e_Arte.Application.Waitlists.Commands;

namespace Pena_e_Arte.Application.Common;

/// <summary>
/// Builds the PII-scrubbed Metadata JSON for an audited command. Whitelists fields per
/// concrete command type — deliberately does NOT serialize the command wholesale, since
/// that is exactly how a name/email/note field could leak into the audit log by accident.
/// Only IDs, enum values, and structural before/after values belong here (CLAUDE.md rule #3).
/// </summary>
public static class AuditMetadataBuilder
{
    public static string Build(object command) => Serialize(command switch
    {
        ExtendTrialCommand c => new Dictionary<string, object?>
        {
            ["additionalDays"] = c.Request.AdditionalDays,
        },
        ActivateSubscriptionManuallyCommand c => new Dictionary<string, object?>
        {
            ["planId"] = c.PlanId,
            // RUN17: whether the admin entered invoice details, never the details themselves.
            ["billingDetailsEntered"] = c.BillingDetails is not null,
            // CASH-PLANS: the next month of the same plan, or a new start; and through when the studio has paid.
            ["renewal"] = c.RecordedRenewal,
            ["paidThrough"] = c.RecordedPeriodEnd,
        },
        // RUN17: the kind of buyer id only, never the id, name or address (rule #3).
        Billing.BillingDetails.UpdateMyBillingDetailsCommand c => new Dictionary<string, object?>
        {
            ["idKind"] = c.Request.IdKind,
        },
        // Yearly-cancellation-refund amounts/counts only — never names, never card data (rule #3).
        CancelSubscriptionCommand c => new Dictionary<string, object?>
        {
            ["rule"] = c.ComputedRule,
            ["amount"] = c.ComputedRefundAmount,
            ["monthsUsed"] = c.ComputedMonthsUsed,
            ["reason"] = c.OverrideReason,
        },
        CancelMySubscriptionCommand c => new Dictionary<string, object?>
        {
            ["amount"] = c.ComputedRefundAmount,
            ["monthsUsed"] = c.ComputedMonthsUsed,
        },
        // Backfill run counts only — no studio ids, no amounts (rule #3).
        BackfillSubscriptionBilledAmountsCommand c => new Dictionary<string, object?>
        {
            ["cashBilledSnapshotted"] = c.CashBilledSnapshotted,
        },
        // W1 S4b: amount and currency only; the transfer reference stays out of the audit log.
        // RUN17 (D4, D6): the item and the NIVF (a public invoice id), never the buyer.
        Platform.Invoices.RecordFiscalInvoiceCommand c => new Dictionary<string, object?>
        {
            ["kind"] = c.Kind,
            ["sourceId"] = c.SourceId,
            ["nivf"] = c.Nivf.Trim(),
            ["issuedOn"] = c.IssuedOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        },
        Platform.Invoices.EditFiscalInvoiceCommand c => new Dictionary<string, object?>
        {
            ["kind"] = c.Kind,
            ["sourceId"] = c.SourceId,
            ["oldNivf"] = c.OldNivf,
            ["newNivf"] = c.Nivf.Trim(),
            ["oldIssuedOn"] = c.OldIssuedOn?.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
            ["newIssuedOn"] = c.IssuedOn.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture),
        },
        Platform.Invoices.SetFiscalInvoiceNeededCommand c => new Dictionary<string, object?>
        {
            ["kind"] = c.Kind,
            ["sourceId"] = c.SourceId,
            ["needed"] = c.Needed,
        },
        Platform.Commands.MarkRefundPaidCommand c => new Dictionary<string, object?>
        {
            ["amount"] = c.PaidAmount,
            ["currency"] = c.PaidCurrency,
        },
        // W1 S4c: the change confirmed (plan, interval, price, refund), never a POK id.
        Billing.PokSubscriptions.ChangePokPlanCommand c => PokPlanChange(c),
        // W1 S3: the outcome only (an enum name), never a POK id.
        Billing.PokSubscriptions.ResyncPokSubscriptionCommand c => new Dictionary<string, object?> { ["outcome"] = c.Outcome },
        RerunOwnerMonthlyReportsCommand c => new Dictionary<string, object?>
        {
            ["month"] = c.Month,
            ["created"] = c.Created,
            ["overwritten"] = c.Overwritten,
        },
        Legal.Commands.SendPolicyNoticeAgainCommand c => new Dictionary<string, object?>
        {
            ["notice"] = Legal.PolicyNotices.Key,
            ["accounts"] = c.Accounts,
        },
        BackfillRevenueLedgerCommand c => new Dictionary<string, object?>
        {
            ["created"] = c.Created,
            ["skippedAlreadyInLedger"] = c.SkippedAlreadyInLedger,
            ["skippedNotBilling"] = c.SkippedNotBilling,
        },
        Platform.Storage.MoveFilesToPrivateStorageCommand c => new Dictionary<string, object?>
        {
            ["step"] = c.Request.Step,
            ["mode"] = c.Request.Mode,
            ["files"] = c.Result?.Files,
            ["copied"] = c.Result?.Copied,
            ["missing"] = c.Result?.Missing,
            ["rowsUpdated"] = c.Result?.RowsUpdated,
            ["publicCopiesDeleted"] = c.Result?.PublicCopiesDeleted,
            ["stopped"] = c.Result?.StoppedBecause is not null,
        },
        UpdatePlanCommand c => new Dictionary<string, object?>
        {
            // Plan name is a studio-facing product label, not PII.
            ["planName"] = c.Request.Name,
        },
        CreatePlanCommand c => new Dictionary<string, object?> { ["planName"] = c.Request.Name },
        DeletePlanCommand c => new Dictionary<string, object?> { ["planName"] = c.DeletedPlanName },
        // Never the code itself: a live single-use code is worth a free month to whoever reads it.
        AdminGenerateReferralCodeCommand c => new Dictionary<string, object?>
        {
            ["expiresAt"] = c.ExpiresAt,
            ["deactivatedCount"] = c.DeactivatedCount,
        },
        // Status and the FACT of a note change only. The note's text never goes here (see the command).
        UpdateFeedbackStatusCommand c => new Dictionary<string, object?>
        {
            ["status"] = c.Request.Status,
            ["adminNoteChanged"] = c.AdminNoteChanged,
        },
        UpdateStudioSupportRequestStatusCommand c => new Dictionary<string, object?> { ["status"] = c.Status },
        // An account id, never a name. Null: nobody again. (ReadSupportChatCommand has none: its reason is free text.)
        AssignFeedbackCommand c => new Dictionary<string, object?> { ["assignedTo"] = c.UserId },
        RescheduleAppointmentCommand c => new Dictionary<string, object?>
        {
            // Scheduling facts only, no client/artist names or notes — matches D24's
            // "who changed what" intent without risking a PII leak into the audit log.
            ["newDate"] = c.Request.NewDate,
            ["newDurationMinutes"] = c.Request.NewDurationMinutes,
        },
        CancelWaitlistEntryCommand c => new Dictionary<string, object?>
        {
            ["waitlistEntryId"] = c.WaitlistEntryId,
        },
        RedeemGiftCardCommand c => new Dictionary<string, object?>
        {
            // Amount and appointment id only — no purchaser/recipient email.
            ["appointmentId"] = c.Request.AppointmentId,
            ["amount"] = c.Request.Amount,
        },
        VoidGiftCardCommand c => new Dictionary<string, object?>
        {
            ["giftCardId"] = c.Id,
        },
        // The admin's own words, as below; the form asks for no names or numbers.
        Auth.TwoStep.TurnOffOwnerTwoStepCommand c => new Dictionary<string, object?>
        {
            ["reason"] = c.Request.Reason.Trim(),
        },
        StartImpersonationCommand c => new Dictionary<string, object?>
        {
            // Free-text reason code — a support-entered justification, not PII about the
            // studio/client, so it's fine in the audit log same as ActivateSubscriptionManuallyCommand's note.
            ["reasonCode"] = c.Request.ReasonCode,
        },
        EndImpersonationSessionCommand c => new Dictionary<string, object?>
        {
            ["sessionId"] = c.SessionId,
        },
        RequestDataErasureCommand c => new Dictionary<string, object?>
        {
            // How many studios' Client rows were fanned out to — never the ids, never PII.
            ["affectedClientCount"] = c.AffectedClientCount,
        },
        RequestMyDataErasureCommand c => new Dictionary<string, object?>
        {
            ["affectedClientCount"] = c.AffectedClientCount,
        },
        ClientNotes.Commands.DeleteClientNoteCommand c => new Dictionary<string, object?> { ["noteId"] = c.NoteId },
        UpdateMyClientCommand c => new Dictionary<string, object?>
        {
            // Row count only — the new name/phone are PII and never go in the audit log.
            ["affectedClientCount"] = c.AffectedClientCount,
        },
        // Social link changes: the platform only. The handle is a person's public identity and never
        // goes in the audit log, nor does any verification code.
        UpdateSocialHandleCommand c => new Dictionary<string, object?> { ["platform"] = c.Platform.ToString() },
        RequestSocialVerificationCodeCommand c => new Dictionary<string, object?> { ["platform"] = c.Platform.ToString() },
        VerifySocialBioCodeCommand c => new Dictionary<string, object?> { ["platform"] = c.Platform.ToString() },
        DisconnectSocialAccountCommand c => new Dictionary<string, object?> { ["platform"] = c.Platform.ToString() },
        DisconnectInstagramCommand => new Dictionary<string, object?> { ["platform"] = "Instagram" },
        // Counts only: never a merchant id, a key or a client's card (rule #3).
        DisconnectPokAccountCommand c => new Dictionary<string, object?>
        {
            ["refundableCardPayments"] = c.RefundableCount,
            ["savedCardsRemoved"] = c.SavedCardsRemoved,
        },
        _ => new Dictionary<string, object?>(),
    });

    private static Dictionary<string, object?> PokPlanChange(Billing.PokSubscriptions.ChangePokPlanCommand c)
    {
        Dictionary<string, object?> data = new()
        {
            ["kind"] = c.Request.Kind,
            ["planId"] = c.Request.PlanId,
            ["interval"] = c.Request.BillingInterval,
            ["newPrice"] = c.Request.NewPrice,
            ["refundAmount"] = c.Request.RefundAmount,
        };
        // S4-auto: "charged" or "failed", only when the saved card was asked for (the entry is unchanged otherwise).
        if (c.SavedCardResult is { } savedCard)
            data["savedCard"] = savedCard;
        return data;
    }

    private static string Serialize(Dictionary<string, object?> data) => JsonSerializer.Serialize(data);
}
