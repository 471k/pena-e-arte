namespace Pena_e_Arte.Domain.Constants;

/// <summary>
/// Stable, human-readable audit action identifiers — never the raw C# command type
/// name, which is an implementation detail that could be renamed/refactored.
/// </summary>
public static class AuditActions
{
    public const string StudioSuspended = "Studio.Suspended";
    public const string StudioUnsuspended = "Studio.Unsuspended";
    public const string StudioTrialExtended = "Studio.TrialExtended";
    public const string StudioCurrencyChanged = "Studio.CurrencyChanged";
    public const string StudioDiscoverListingChanged = "Studio.DiscoverListingChanged";

    /// <summary>STUDIO-PAGE: the owner changed the public page's logo, cover photo or description. No metadata: neither the
    /// text nor a file's address belongs in the audit log.</summary>
    public const string StudioPublicPageChanged = "Studio.PublicPageChanged";
    public const string SubscriptionCancelledByAdmin = "Subscription.CancelledByAdmin";
    public const string SubscriptionCancelledByOwner = "Subscription.CancelledByOwner";
    public const string SubscriptionActivatedManually = "Subscription.ActivatedManually";
    public const string SubscriptionDunningExclusionChanged = "Subscription.DunningExclusionChanged";

    /// <summary>CASH-PLANS: a plan paid in cash or by bank transfer moved to Free seven days after the owner was told its
    /// month had ended. Written by the hourly sweep (actor Guid.Empty, role "billing-job"). Metadata: the plan it left and
    /// the end of the last paid month.</summary>
    public const string SubscriptionMovedToFreeUnpaid = "Subscription.MovedToFreeUnpaid";

    /// <summary>RUN17 (D1): the owner saved the studio's business details for the tax invoice. Metadata: the kind of buyer
    /// id only ("Nipt" or "PersonalNumber"), never the id, the name or the address.</summary>
    public const string StudioBillingDetailsUpdated = "Studio.BillingDetailsUpdated";

    /// <summary>RUN17 (D4): the platform admin recorded the NIVF of a fiscal invoice issued on SelfCare. Metadata: the item
    /// (kind, id), the NIVF and the issue date; never the buyer.</summary>
    public const string FiscalInvoiceRecorded = "FiscalInvoice.Recorded";

    /// <summary>RUN17 (D4): the platform admin corrected a recorded NIVF or issue date. Metadata: the item, the old and new
    /// NIVF and issue date.</summary>
    public const string FiscalInvoiceNivfEdited = "FiscalInvoice.NivfEdited";

    /// <summary>RUN17 (D6): the platform admin marked an item as not needing a fiscal invoice, or as needing one again.
    /// Metadata: the item and the choice; the reason stays on the record.</summary>
    public const string FiscalInvoiceNeededChanged = "FiscalInvoice.NeededChanged";

    /// <summary>W1 S3: the owner cancelled their POK card subscription on POK's own page (the link in POK's emails or
    /// POK's portal), not in TattooOS. Written by the POK event job (actor Guid.Empty, role "pok-webhook"); the plan
    /// stays until the period end. Deliberately not SubscriptionCancelledByOwner: MrrInputLoader reads that one as
    /// the moment a contract ended, and this cancellation only takes effect at the period end.</summary>
    public const string SubscriptionCancellationScheduledOnPok = "Subscription.CancellationScheduledOnPok";

    /// <summary>W1 S3: an admin re-read a studio's POK subscription and applied POK's state (POST
    /// /platform/subscriptions/{studioId}/pok-sync). Metadata: the outcome only.</summary>
    public const string SubscriptionPokResynced = "Subscription.PokResynced";

    /// <summary>W1 S4a: POK was told to cancel a suspended studio's card subscription by the retry job, after the
    /// suspension itself couldn't reach POK. Written by the job (actor Guid.Empty, role "system-job"); metadata: the sync
    /// outcome only.</summary>
    public const string SubscriptionCancelledOnPokAfterSuspension = "Subscription.CancelledOnPokAfterSuspension";

    /// <summary>W1 S4b: an admin marked a refund owed by bank transfer as paid. Metadata: amount and currency only (no
    /// reference, no bank details).</summary>
    public const string SubscriptionRefundMarkedPaid = "Subscription.RefundMarkedPaid";

    /// <summary>W1 S4c: the owner started an upgrade of a POK card plan (the new plan's checkout; nothing changes until
    /// it's paid).</summary>
    public const string SubscriptionUpgradeStartedOnPok = "Subscription.UpgradeStartedOnPok";

    /// <summary>W1 S4c: the owner scheduled a downgrade (or yearly → monthly) of a POK card plan for the period end.</summary>
    public const string SubscriptionDowngradeScheduledOnPok = "Subscription.DowngradeScheduledOnPok";

    /// <summary>S4-auto: the owner stopped the saved-card charge scheduled for the period end before it happened.</summary>
    public const string SubscriptionPokAutomaticChargeStopped = "Subscription.PokAutomaticChargeStopped";

    /// <summary>S4-auto: a saved-card charge scheduled for a period end was settled with nobody present (completed or
    /// failed). Actor: the scheduled job.</summary>
    public const string SubscriptionPokPeriodEndChargeSettled = "Subscription.PokPeriodEndChargeSettled";

    /// <summary>S5b: a launch-offer subscriber's move to the standard price was scheduled (one entry per move). Actor:
    /// the scheduled job.</summary>
    public const string SubscriptionLaunchOfferStepUpScheduled = "Subscription.LaunchOfferStepUpScheduled";

    /// <summary>Platform-wide bulk writes triggered by an admin (target: TargetType Platform, empty
    /// TargetId). Metadata carries counts only. Deliberately NOT under "Subscription." with
    /// TargetType Subscription — MrrInputLoader reads cancellation/suspension timestamps out of this
    /// table by action + target type, and a backfill must never be mistaken for one.</summary>
    public const string SubscriptionBilledAmountsBackfilled = "Platform.BilledAmountsBackfilled";
    public const string RevenueLedgerBackfilled = "Platform.RevenueLedgerBackfilled";

    /// <summary>RUN10: a run of the private-storage move (or its reverse). Counts only; a dry run isn't recorded.</summary>
    public const string FilesMovedToPrivateStorage = "Platform.FilesMovedToPrivateStorage";
    public const string OwnerMonthlyReportsRerun = "Platform.OwnerMonthlyReportsRerun";

    /// <summary>NOTICE-SEND-AGAIN: accounts whose tries were used up get the policy notice's email again. Metadata: the
    /// notice's key and how many accounts, never which.</summary>
    public const string PolicyNoticeSentAgain = "PolicyNotice.SentAgain";
    public const string PlanCreated = "Plan.Created";
    public const string PlanUpdated = "Plan.Updated";
    /// <summary>Metadata carries the deleted plan's name, since the row is gone afterwards.</summary>
    public const string PlanDeleted = "Plan.Deleted";
    public const string ReferralCodeDeactivated = "ReferralCode.Deactivated";
    public const string ReferralCodeReactivated = "ReferralCode.Reactivated";
    public const string ReferralCodeDeleted = "ReferralCode.Deleted";
    /// <summary>An admin generated a code for a studio (which also deactivates its active codes). Never the code itself.</summary>
    public const string ReferralCodeGeneratedByAdmin = "ReferralCode.GeneratedByAdmin";

    /// <summary>An admin queued the industry report now (target Platform, empty TargetId).</summary>
    public const string IndustryReportTriggered = "Platform.IndustryReportTriggered";
    /// <summary>W1 S2: a platform admin ran POK plan provisioning (creates live POK plans). Target Platform, empty id;
    /// the merchant appears in metadata by 8-character prefix only.</summary>
    public const string PokPlansProvisioned = "Platform.PokPlansProvisioned";

    /// <summary>An admin changed a feedback report's status or internal note. Metadata says WHETHER the
    /// note changed, never its text: that note is the field behind the AdminNote leak (#371), and its words
    /// must not be copied into a second, longer-lived place.</summary>
    public const string FeedbackStatusUpdated = "Feedback.StatusUpdated";

    /// <summary>SUPPORT-ASSISTANT 17.2: an admin gave a report to an admin, or to nobody again. Metadata: the account id.</summary>
    public const string FeedbackAssigned = "Feedback.Assigned";

    /// <summary>SUPPORT-ASSISTANT 17.2 (D11): an admin read the text of the chat behind a support request. No metadata: the
    /// reason is free text and stays on SupportAdminAccessLog.</summary>
    public const string SupportChatRead = "Support.ChatRead";
    public const string AppointmentCancelled = "Appointment.Cancelled";
    public const string AppointmentRescheduled = "Appointment.Rescheduled";
    public const string AppointmentArtistAssigned = "Appointment.ArtistAssigned";
    public const string SessionSplitsUpdated = "SessionSplits.Updated";
    public const string ClientProfileCrossTenantOptedIn = "ClientProfile.CrossTenantOptedIn";
    public const string ClientProfileCrossTenantOptedOut = "ClientProfile.CrossTenantOptedOut";

    /// <summary>Client-initiated (or support-initiated) right-to-erasure request. Distinct
    /// from the policy-driven automatic retention purge, which is not an audited command.</summary>
    public const string ClientDataErasureRequested = "Client.DataErasureRequested";

    public const string ClientArtistReassigned = "Client.ArtistReassigned";
    /// <summary>A client edited their own name/phone. Metadata carries only the affected row count —
    /// never the values (PII).</summary>
    public const string ClientSelfProfileUpdated = "Client.SelfProfileUpdated";
    public const string ClientArchived = "Client.Archived";
    public const string ClientRestored = "Client.Restored";
    public const string ClientDataErasureCancelled = "Client.DataErasureCancelled";
    /// <summary>A team note about a client was deleted. Metadata carries the note's id, never its text.</summary>
    public const string ClientNoteDeleted = "Client.NoteDeleted";

    public const string ManualReminderSent = "ManualReminder.Sent";
    public const string ManualReminderCancelled = "ManualReminder.Cancelled";

    public const string ConductReportStatusUpdated = "ConductReport.StatusUpdated";

    public const string PaymentRefunded = "Payment.Refunded";
    public const string CashDepositConfirmed = "Payment.CashDepositConfirmed";
    public const string PokAccountConnected = "Studio.PokAccountConnected";
    public const string PokAccountDisconnected = "Studio.PokAccountDisconnected";

    public const string WaitlistEntryCancelled = "WaitlistEntry.Cancelled";

    public const string GiftCardRedeemed = "GiftCard.Redeemed";
    public const string GiftCardVoided = "GiftCard.Voided";

    /// <summary>One-time creation of the platform's first admin account by AdminBootstrapper,
    /// never a MediatR command — see AdminBootstrapper.RunAsync.</summary>
    public const string AdminAccountBootstrapped = "Admin.AccountBootstrapped";

    /// <summary>STAGING-TEST-ADMIN (18 Dec 2026): the staging-only test admin's lifecycle, written by
    /// StagingTestAdminSeeder at startup (actor "system"), never by a MediatR command. Metadata is "{}".</summary>
    public const string StagingTestAdminSeeded = "Admin.StagingTestAdminSeeded";
    public const string StagingTestAdminRotated = "Admin.StagingTestAdminRotated";
    public const string StagingTestAdminLocked = "Admin.StagingTestAdminLocked";
    public const string StagingTestAdminUnlocked = "Admin.StagingTestAdminUnlocked";

    /// <summary>AUTH-SECOND-STEP. Metadata: how many recovery codes are left after one was used, and nothing else.</summary>
    public const string TwoStepTurnedOn = "TwoStep.TurnedOn";
    public const string TwoStepMoved = "TwoStep.MovedToAnotherApp";
    public const string TwoStepTurnedOff = "TwoStep.TurnedOff";
    public const string TwoStepNewRecoveryCodes = "TwoStep.NewRecoveryCodes";
    public const string TwoStepRecoveryCodeUsed = "TwoStep.RecoveryCodeUsed";
    public const string TwoStepWrongCodes = "TwoStep.FiveWrongCodes";

    /// <summary>Metadata: the reason the admin typed. The next one is written by the command on the server and has no actor.</summary>
    public const string TwoStepDisabledByAdmin = "TwoStep.DisabledByAdmin";
    public const string TwoStepDisabledOnServer = "TwoStep.DisabledOnServer";

    public const string CampaignSent = "Campaign.Sent";
    public const string ImpersonationSessionStarted = "ImpersonationSession.Started";
    public const string ImpersonationSessionEnded = "ImpersonationSession.Ended";

    /// <summary>Social/Instagram link changes on an artist or studio. Metadata carries only the
    /// platform — never the handle (PII). Verification is "Attempted" because the audit pipeline
    /// logs any non-throwing run, including a bio-code check that didn't find the code.</summary>
    public const string SocialHandleUpdated = "SocialLink.HandleUpdated";
    public const string SocialVerificationRequested = "SocialLink.VerificationRequested";
    public const string SocialVerificationAttempted = "SocialLink.VerificationAttempted";
    public const string SocialDisconnected = "SocialLink.Disconnected";
    public const string SocialConnectedViaOAuth = "SocialLink.ConnectedViaOAuth";
}

/// <summary>Entity kind the audited action targets — paired with AuditLogEntry.TargetId.</summary>
public static class AuditTargetTypes
{
    public const string Studio = "Studio";
    public const string Subscription = "Subscription";
    public const string Plan = "Plan";
    public const string ReferralCode = "ReferralCode";
    public const string Appointment = "Appointment";
    public const string Payment = "Payment";
    public const string ClientProfile = "ClientProfile";
    public const string Client = "Client";
    public const string ManualReminder = "ManualReminder";
    public const string ConductReport = "ConductReport";
    public const string User = "User";
    public const string WaitlistEntry = "WaitlistEntry";
    public const string GiftCard = "GiftCard";
    public const string Campaign = "Campaign";
    public const string ImpersonationSession = "ImpersonationSession";
    public const string Artist = "Artist";
    public const string FeedbackReport = "FeedbackReport";

    /// <summary>Actions with no single studio/entity target — TargetId is Guid.Empty.</summary>
    public const string Platform = "Platform";
}
