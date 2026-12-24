namespace Pena_e_Arte.Domain.Interfaces;

public interface IJobScheduler
{
    string ScheduleAppointmentReminder(Guid appointmentId, string type, DateTimeOffset enqueueAt);
    void CancelAppointmentJobs(string? jobId48h, string? jobId24h);

    void ScheduleTrialExpiryWarning(Guid studioId, DateTimeOffset enqueueAt);
    void ScheduleTrialExpiry(Guid studioId, DateTimeOffset enqueueAt);
    void ScheduleGracePeriodEnd(Guid studioId, DateTimeOffset enqueueAt);
    void ScheduleDesignRevisionTimeout(Guid revisionId, DateTimeOffset enqueueAt);
    void TriggerIndustryReportNow();

    /// <summary>
    /// isRejoiningArtist: true when this reuses an existing Identity account that already has
    /// working login credentials (a previously-removed artist being added to a new studio) —
    /// the email copy differs from a brand-new account's "set your password" invite since the
    /// recipient does not need to set anything to already be able to sign in.
    /// Ids only, never typed text: the hangfire_ tables are 3-byte utf8, so a name with an emoji
    /// cannot be stored as a job argument. The job reads the name, address and studio itself.
    /// </summary>
    void EnqueueArtistInvite(Guid artistId, bool isRejoiningArtist = false);

    string ScheduleManualReminder(Guid manualReminderId, DateTimeOffset sendAt);
    void CancelJob(string jobId);
    void EnqueueNewMessageEmail(Guid chatMessageId);
    void EnqueueCampaignSend(Guid campaignId);

    /// <summary>
    /// Imports one artist's Instagram posts in the background right after they connect,
    /// instead of waiting for the nightly sync (RUN9 IG-NOW).
    /// </summary>
    void EnqueueInstagramSync(Guid artistId);

    void EnqueueWebhookDelivery(Guid studioId, string eventType, Guid resourceId);

    /// <summary>E9 gap 1: a client or guest upload URL was issued over the studio's storage limit. The job emails the
    /// owner at most once per UTC day per studio (it checks for itself), so this may be called for every such upload.</summary>
    void EnqueueStorageCapNotice(Guid studioId);

    /// <summary>
    /// Runs PaymentReconciliationJob within ~10 s rather than waiting for its normal schedule; a burst
    /// of triggers inside that window becomes one run (C-5 — POK sends each webhook 3 times in ~3 s).
    /// The POK inbound webhook calls this — POK's webhook payload is undocumented and unsigned
    /// (ADR-0001), so the handler never tries to parse it into "which payment changed"; it only
    /// treats the POST as a hint to re-check sooner, and the job itself re-fetches every
    /// in-flight payment's real state from POK rather than trusting anything from the request.
    /// </summary>
    void TriggerPaymentReconciliationNow();

    /// <summary>Emails the studio owner (and adds a bell entry) that a held card deposit can no longer be
    /// charged because POK ended the hold (C-15). Its own job, so a mail failure never touches reconciliation.</summary>
    void EnqueueDepositHoldLostNotification(Guid paymentId);

    /// <summary>Sends the client the "deposit received" email/SMS once a card deposit turns Paid without
    /// the owner pressing "Capture deposit" — card deposits are charged when the client pays (C-4).
    /// Call it once, on the transition to Paid.</summary>
    void EnqueueDepositPaidNotification(Guid paymentId);

    /// <summary>Processes one stored POK subscription event (W1 S2: activation only; S3 adds the rest). Enqueued by
    /// the webhook right after the verified event is saved; safe to run more than once.</summary>
    void EnqueuePokSubscriptionEvent(Guid pokSubscriptionEventId);

    /// <summary>W1 S4a: keeps telling POK to cancel a suspended studio's card subscription until POK accepts (Hangfire
    /// retries, capped); enqueued when the suspension couldn't reach POK.</summary>
    void EnqueuePokCancelOnSuspension(Guid studioId);

    /// <summary>W1 S4c: retry the cancel of the POK subscription an upgrade replaced (POK didn't answer at the switch).
    /// The upgrade's id only: the job reads the POK ids from its row.</summary>
    void EnqueuePokCancelReplacedSubscription(Guid upgradeId);

    /// <summary>SIG1: the "New sign-in to your TattooOS account" email for one new session (owners and platform admins).
    /// The session id only; the job decides whether the device is new and never runs twice for one session.</summary>
    void EnqueueNewSignInEmail(Guid sessionId);

    /// <summary>Emails the other side of a support request that a reply is waiting. The message id only; the job decides
    /// who that is and keeps to one email for each request and direction in 10 minutes.</summary>
    void EnqueueSupportReplyEmail(Guid feedbackMessageId);

    /// <summary>The same job, later: for a reply written inside those 10 minutes.</summary>
    void ScheduleSupportReplyEmail(Guid feedbackMessageId, DateTimeOffset enqueueAt);
}
