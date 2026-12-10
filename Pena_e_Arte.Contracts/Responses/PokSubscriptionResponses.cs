namespace Pena_e_Arte.Contracts.Responses;

// W1 S2: POK Subscriptions. POK ids and merchant ids appear only as 8-character prefixes ("1a2b3c4d…"): the admin
// panel needs to recognise them, nothing needs the full value, and full ids stay out of logs and screenshots.

/// <summary>GET /api/v1/platform/pok/plans: the switch, the active merchant, each of the 24 catalogue plans' state (12 standard,
/// 12 launch offer since W1 S5a), then any retired rows (W2: founding plans created earlier).</summary>
public record PokPlansOverviewResponse(
    string BillingProvider,
    string? MerchantPrefix,
    bool IsConfigured,
    List<PokPlanStatusResponse> Plans);

/// <summary>One plan. <see cref="State"/> is "Provisioned" or "Missing" for a catalogue plan, or "Retired" for a live row
/// no longer in the catalogue (kept for history, never counted as missing).</summary>
public record PokPlanStatusResponse(
    string Name,
    string Tier,
    Guid PlanId,
    string Interval,
    string Currency,
    decimal Amount,
    bool IsFounding,
    int? TotalCycles,
    string State,
    string? PokPlanIdPrefix,
    // W1 S5a: a launch-offer plan (the admin panel badges it). Last, with a default, so existing callers are unchanged.
    bool IsLaunchOffer = false);

/// <summary>POST /api/v1/platform/pok/plans/provision. <see cref="Stopped"/> = it stopped early (dunning or a failure).</summary>
public record PokProvisionResultResponse(
    string MerchantPrefix,
    PokDunningResultResponse Dunning,
    List<PokProvisionItemResponse> Items,
    int Created,
    int AlreadyThere,
    int Failed,
    bool Stopped);

/// <summary><see cref="Outcome"/>: "created", "already_there", "failed", "not_attempted", or "retired_kept" for a stored row
/// no longer in the catalogue (W2: founding), left untouched.</summary>
public record PokProvisionItemResponse(
    string Name,
    string Currency,
    string Interval,
    bool IsFounding,
    string Outcome,
    string? PokPlanIdPrefix,
    string? Error,
    // W1 S5a: a launch-offer plan. Last, with a default, so existing callers are unchanged.
    bool IsLaunchOffer = false);

/// <summary>GET /api/v1/platform/pok/plans/provision-preview (HLP, RUN6): what Provision would do now. <see cref="ToCreate"/>
/// plans would be created on POK; <see cref="ToLink"/> already exist there and would be linked (each gets a new webhook
/// secret). <see cref="Items"/> lists each missing catalogue plan with its action.</summary>
public record PokProvisionPreviewResponse(
    int ToCreate,
    int ToLink,
    List<PokProvisionPreviewItemResponse> Items);

/// <summary><see cref="Action"/>: "create" or "link". <see cref="PokPlanIdPrefix"/>: the POK plan it would link (8
/// characters), null for "create".</summary>
public record PokProvisionPreviewItemResponse(
    string Name,
    string Currency,
    string Interval,
    bool IsLaunchOffer,
    string Action,
    string? PokPlanIdPrefix);

/// <summary>The dunning policy read back from POK after setting it; <see cref="Mismatch"/> explains a difference.</summary>
public record PokDunningResultResponse(
    bool Ok,
    IReadOnlyList<int> RetryIntervalsDays,
    string TerminalState,
    string? Mismatch);

/// <summary>POST /api/v1/billing/subscription/pok-checkout: where to send the owner (POK's own checkout page).</summary>
public record PokCheckoutResponse(string ConfirmUrl);

/// <summary>
/// POST /api/v1/billing/subscription/pok-checkout/finalize. <see cref="Status"/>: "active" (with the subscription),
/// "pending" (POK hasn't confirmed yet: ask again), "failed" (expired or canceled: start again) or "current" (W1 S3:
/// not a checkout any more, the studio already pays on it and it is past due: see Billing).
/// </summary>
public record PokCheckoutStatusResponse(string Status, SubscriptionResponse? Subscription);

/// <summary>A POK price shown to an owner (Pok mode only): the active plan row for the studio's currency.</summary>
public record OwnerPokPriceResponse(string Interval, decimal Amount, string Currency);

// W1 S3: POK subscription lifecycle.

/// <summary>POST /api/v1/billing/subscription/pok-card: POK's page where the owner enters the new card.</summary>
public record PokCardUpdateResponse(string ConfirmUrl);

/// <summary>
/// POST /api/v1/billing/subscription/pok-retry. <see cref="Charged"/>: the bank accepted. <see cref="Status"/>: the
/// studio's subscription status afterwards ("Active" or "PastDue"). <see cref="Message"/>: a fixed sentence for a
/// decline (never the bank's reason text).
/// </summary>
public record PokRetryPaymentResponse(bool Charged, string Status, string? Message);

/// <summary>POST /api/v1/platform/subscriptions/{studioId}/pok-sync: what applying POK's state did.</summary>
public record PokResyncResponse(string Outcome, string? PokStatus, string? PokSubscriptionPrefix, string SubscriptionStatus);

/// <summary>
/// W1 S4c: what changing a POK card plan to another plan or interval does. Upgrade (a higher plan, or monthly → yearly):
/// the new plan is paid in full now at POK's checkout (<paramref name="NewPrice"/>), the current plan ends when that
/// payment goes through, and <paramref name="RefundAmount"/> for its unused part is owed by bank transfer
/// (<paramref name="RefundRule"/> "UpgradeUnusedDays": amount paid × unused days ÷ days in the period, rounded down;
/// "YearlyFormula" for a yearly current plan). Downgrade (a lower plan, or yearly → monthly): the current plan ends at
/// <paramref name="EffectiveAt"/> (its period end), then the new plan is confirmed with a card; no refund.
/// </summary>
public record PokPlanChangeQuoteResponse(
    string Kind,
    Guid PlanId,
    string PlanName,
    string BillingInterval,
    decimal NewPrice,
    string Currency,
    bool IsLaunchOffer,
    DateTime EffectiveAt,
    decimal RefundAmount,
    string? RefundRule,
    Guid? RefundChargeId,
    int? UnusedDays,
    int? DaysInPeriod,
    int? MonthsUsed,
    // S4-auto: true when confirming this upgrade charges NewPrice to the card saved for the current plan, at once and
    // without POK's page (the switch PokSubscriptions:SavedCardPlanChangeEnabled is on). Last, with a default, so
    // existing callers are unchanged; false = POK's checkout page, as before.
    bool SavedCardCharge = false);

/// <summary>W1 S4c: an upgrade answers with POK's checkout page (<paramref name="ConfirmUrl"/>; nothing changes until it's
/// paid); a downgrade answers with the subscription, now ending at the period end with the new plan pending.
/// <para>S4-auto: <paramref name="SavedCard"/> is null unless the owner confirmed a saved-card charge. "charged": the
/// saved card paid, the studio is on the new plan (<paramref name="Subscription"/>) and there is no page to go to.
/// "failed": the saved card was not charged and nothing changed; <paramref name="ConfirmUrl"/> is POK's checkout page
/// for the same change.</para></summary>
public record PokPlanChangeResponse(
    string Kind, string? ConfirmUrl, SubscriptionResponse? Subscription, string? SavedCard = null);
