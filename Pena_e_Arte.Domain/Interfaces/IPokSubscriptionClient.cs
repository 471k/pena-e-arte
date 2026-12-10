namespace Pena_e_Arte.Domain.Interfaces;

/// <summary>What TattooOS asks POK to create when it needs a new subscription plan (W1).</summary>
public sealed record PokPlanSpec(
    string Name,
    string? Description,
    /// <summary>Per cycle, in the currency's main unit. POK minimum: 100 ALL, 1 EUR.</summary>
    decimal Amount,
    /// <summary>"ALL" or "EUR".</summary>
    string Currency,
    /// <summary>POK frequency: "monthly" or "annually" for TattooOS.</summary>
    string Frequency,
    int? TotalCycles,
    string? WebhookUrl,
    string? RedirectUrl,
    string? FailRedirectUrl);

/// <summary>A plan POK created. <see cref="WebhookSecret"/> is returned only by create, clone and rotate:
/// store it in the secrets store at once and never log it.</summary>
public sealed record PokCreatedPlan(string PokPlanId, string WebhookSecret);

/// <summary>A plan as POK lists it (DUP1). Carries no webhook secret: a GET never returns one.</summary>
public sealed record PokPlanInfo(
    string Id,
    string Name,
    decimal Amount,
    string Currency,
    string Frequency,
    int? TotalCycles,
    bool IsActive,
    bool HasSubscriptions,
    string? WebhookUrl,
    DateTime? CreatedAt);

public sealed record PokDunningPolicy(
    string Name,
    IReadOnlyList<int> RetryIntervalsDays,
    /// <summary>"canceled" or "unpaid".</summary>
    string TerminalState,
    bool IsDefault);

/// <summary>A POK subscription as TattooOS reads it. Status values: pending, trialing, active, past_due,
/// canceled, unpaid, expired.</summary>
public sealed record PokSubscriptionInfo(
    string Id,
    string PlanId,
    string Status,
    string? ExternalCustomerId,
    DateTime? CurrentPeriodStart,
    DateTime? CurrentPeriodEnd,
    DateTime? NextChargeAt,
    DateTime? TrialEndAt,
    int CyclesCompleted,
    bool CancelAtPeriodEnd,
    DateTime? CanceledAt,
    DateTime? EndedAt,
    /// <summary>POK's hosted checkout page for a pending subscription, or the card-update page.</summary>
    string? ConfirmUrl);

/// <summary>The answer to a manual retry of a past_due renewal: POK answers 200 whether or not the bank
/// accepted, so <see cref="Charged"/> is the outcome.</summary>
public sealed record PokRetryChargeResult(PokSubscriptionInfo Subscription, bool Charged, string? FailureReason);

/// <summary>What POK answered when asked to start a pending subscription on a saved card (S4-auto,
/// <c>confirm-with-card</c>). Only <see cref="Charged"/> means money was taken for certain.</summary>
public enum PokSavedCardOutcome
{
    /// <summary>HTTP 2xx, the subscription is <c>active</c> and its charge <c>succeeded</c>.</summary>
    Charged,

    /// <summary>POK refused and nothing was charged: the bank declined, the card can't be charged without the
    /// customer (it never passed 3-D Secure, or it expired), or the checkout expired.</summary>
    Declined,

    /// <summary>No saved card could be used and nothing was charged: the source subscription has no card, is not
    /// this customer's, could not be read, or POK doesn't know the card (or it belongs to another merchant).</summary>
    CardUnavailable,

    /// <summary>No clear answer: a timeout, a network error, a 5xx, "another confirmation is running", "no longer
    /// pending", or a 2xx that doesn't say active and succeeded. The charge may have happened: read the
    /// subscription before doing anything else, and never start another one meanwhile.</summary>
    Unknown,
}

/// <summary>The answer to <see cref="IPokSubscriptionClient.ConfirmWithSavedCardAsync"/>. <see cref="Subscription"/>
/// is the subscription as POK returned it (only on a 2xx); the codes are POK's, for the logs.</summary>
public sealed record PokSavedCardResult(
    PokSavedCardOutcome Outcome, PokSubscriptionInfo? Subscription, int? HttpStatus = null, long? ServerStatusCode = null);

/// <summary>One stored POK subscription event, read back from POK's event list (catch-up after missed webhooks).</summary>
public sealed record PokSubscriptionEventRecord(
    string EventId,
    string EventType,
    DateTime CreatedAt,
    string PokSubscriptionId,
    string? PokPlanId,
    string? SubscriptionStatus,
    /// <summary>The event's payload as POK returned it, re-serialised (not the signed webhook bytes).</summary>
    string PayloadJson);

public sealed record PokSubscriptionEventPage(IReadOnlyList<PokSubscriptionEventRecord> Events, int PageCount);

/// <summary>
/// POK's Subscriptions API for TattooOS's own billing (W1, Flow B: studio pays the platform). Unlike
/// <see cref="IPaymentProvider"/> (Flow A, each studio's own POK merchant), every call here runs as a
/// PLATFORM merchant: the caller names which one (a subscription keeps the merchant it was created
/// under). Credentials come from the secrets store, never from configuration or the database.
///
/// Every method throws ServiceUnavailableException when POK or the secrets store can't be used, and
/// <see cref="Exceptions.PokSubscriptionRequestRejectedException"/> when POK refuses the request itself
/// (with POK's serverStatusCode, never its message, which can carry customer details).
/// </summary>
public interface IPokSubscriptionClient
{
    /// <summary>The merchant new POK subscriptions are created under (configuration
    /// PokSubscriptions:ActiveMerchantId). Null when POK subscriptions are not set up in this environment.</summary>
    string? ActiveMerchantId { get; }

    /// <summary>"staging" or "production", from the configured POK host.</summary>
    string Environment { get; }

    Task<PokCreatedPlan> CreatePlanAsync(string merchantId, PokPlanSpec spec, CancellationToken ct);

    /// <summary>Every active plan of the merchant, all pages read (DUP1: provisioning asks before it creates, so a plan
    /// that already exists on POK is reused rather than created twice).</summary>
    Task<IReadOnlyList<PokPlanInfo>> ListActivePlansAsync(string merchantId, CancellationToken ct);

    /// <summary>Stops new subscriptions on the plan; existing ones keep renewing. POK deletes a plan that
    /// never had a subscription instead.</summary>
    Task ArchivePlanAsync(string merchantId, string pokPlanId, CancellationToken ct);

    /// <summary>Issues the plan a new webhook secret and returns it (the old one stops working at once). The
    /// recovery path when a freshly created plan's secret could not be saved (W1 S2 provisioning).</summary>
    Task<string> RotatePlanWebhookSecretAsync(string merchantId, string pokPlanId, CancellationToken ct);

    Task<PokDunningPolicy> GetDunningPolicyAsync(string merchantId, CancellationToken ct);

    Task<PokDunningPolicy> SetDunningPolicyAsync(
        string merchantId, string name, IReadOnlyList<int> retryIntervalsDays, string terminalState, CancellationToken ct);

    /// <summary>Creates a pending subscription and returns it with its checkout page. POK starts the first
    /// billing period (and any trial) at this moment, not at checkout: call it only when the owner is about
    /// to pay, with a short <paramref name="expiresAfterMinutes"/>.</summary>
    Task<PokSubscriptionInfo> CreateSubscriptionAsync(
        string merchantId, string pokPlanId, string externalCustomerId, int expiresAfterMinutes, CancellationToken ct);

    /// <summary>Null when POK doesn't know the subscription (404).</summary>
    Task<PokSubscriptionInfo?> GetSubscriptionAsync(string merchantId, string pokSubscriptionId, CancellationToken ct);

    /// <summary>atPeriodEnd true: no further charge, ends at the period (or trial) end. False: ends now,
    /// nothing is refunded by POK.</summary>
    Task<PokSubscriptionInfo> CancelSubscriptionAsync(
        string merchantId, string pokSubscriptionId, bool atPeriodEnd, CancellationToken ct);

    /// <summary>
    /// S4-auto: starts the pending subscription <paramref name="pokSubscriptionId"/> on the card POK saved for
    /// <paramref name="cardSourceSubscriptionId"/>, with no customer present (POK charges at once). The card id is
    /// read here, from the source subscription at the moment of use, and never leaves the client: no caller can
    /// pass, keep or log one. POK does not tie a saved card to a customer, so this refuses
    /// (<see cref="PokSavedCardOutcome.CardUnavailable"/>, POK is not asked to charge) unless the source
    /// subscription's own <c>externalCustomerId</c> equals <paramref name="externalCustomerId"/> (the studio id every
    /// TattooOS subscription is created with).
    /// <para>Unlike the other methods it does not throw when POK refuses or doesn't answer: every such case is an
    /// outcome, because after the charge call a thrown error would hide whether money was taken. POK charges a
    /// subscription once however often this is called (docs, 25 Nov 2026).</para>
    /// </summary>
    Task<PokSavedCardResult> ConfirmWithSavedCardAsync(
        string merchantId, string pokSubscriptionId, string cardSourceSubscriptionId, string externalCustomerId,
        CancellationToken ct);

    /// <summary>Starts a card change; the result's ConfirmUrl is POK's page for the new card.</summary>
    Task<PokSubscriptionInfo> StartCardUpdateAsync(
        string merchantId, string pokSubscriptionId, int expiresAfterMinutes, CancellationToken ct);

    /// <summary>Charges a past_due subscription now. Uses up one of POK's scheduled retries.</summary>
    Task<PokRetryChargeResult> RetryChargeAsync(string merchantId, string pokSubscriptionId, CancellationToken ct);

    /// <summary>All subscription events of the merchant since <paramref name="dateFrom"/>, one page
    /// (1-based) at a time: the catch-up source when webhooks were missed (POK retries a failed delivery
    /// only twice, within minutes).</summary>
    Task<PokSubscriptionEventPage> ListEventsAsync(
        string merchantId, DateTime dateFrom, int page, int pageSize, CancellationToken ct);
}
