namespace Pena_e_Arte.Contracts.Responses;

public record SubscriptionResponse(
    Guid Id,
    Guid StudioId,
    Guid? PlanId,
    string BillingInterval,
    Guid? PendingPlanId,
    string? PendingBillingInterval,
    string Status,
    DateTime? TrialExpiresAt,
    DateTime CurrentPeriodEnd,
    DateTime GracePeriodEnd,
    // W9-LEFT (RUN6, 10 Dec 2026): StripeSubscriptionId (always null since W9) is gone; a tab on an older bundle is
    // asked to reload by REL1/REL2.
    bool CancelAtPeriodEnd = false,
    // W1 S2, set only by GET /billing/subscription: who runs card checkout: "Pok", or "None" (W9: paid plans can't
    // be bought in this environment); the currency the studio pays in by card (ALL or EUR; null = its currency
    // doesn't qualify, ruling B) and its POK subscription state: null = none; "pending" = a checkout was started but hasn't activated the studio (paid and
    // confirming, or abandoned); "active" = paying by card through POK; W1 S3: "past_due" = a renewal failed and POK
    // is retrying (access kept); "cancelling" = cancelled on POK, the plan runs to CurrentPeriodEnd, then Free.
    string BillingProvider = "Pok",
    string? PokCurrency = null,
    string? PokSubscriptionState = null,
    // When the subscription became past due (null when it isn't); W1 S3.
    DateTime? PastDueSince = null,
    // W1 S3: true while the plan is billed by card through POK (Active or PastDue on its stored POK plan); the only
    // case where the owner's "Update card" and "Retry payment" apply. A cash studio with a card switch waiting reads
    // PokSubscriptionState "active" but false here.
    bool PokBilled = false,
    // W1 S5a: while PokBilled, what each renewal actually charges (the stored BilledUnitAmount and its currency,
    // upper case), so a launch-offer subscriber sees the offer price, not the list price. Null otherwise.
    decimal? PokBilledAmount = null,
    string? PokBilledCurrency = null,
    // W1 S4 (S4-8): while PokBilled and past due, when POK tries the card again (UTC); null when unknown.
    DateTime? PokNextRetryAt = null,
    // W1 S4b: a refund TattooOS owes the studio by bank transfer after a card plan was cancelled (summed in the currency
    // of the newest one; upper case). Null when nothing is owed. Billing says so; support contacts the owner.
    decimal? RefundOwedAmount = null,
    string? RefundOwedCurrency = null,
    // S4-auto: a new plan paid with the saved card at the period end ("downgrade" or "step_up"), its amount (the stored
    // plan price, upper-case currency) and when (UTC). Null when none is scheduled or the switch is off.
    // PokScheduledChargeStoppable: the owner can still stop it (POST .../pok-change/automatic-charge/stop).
    string? PokScheduledChargeKind = null,
    decimal? PokScheduledChargeAmount = null,
    string? PokScheduledChargeCurrency = null,
    DateTime? PokScheduledChargeAt = null,
    bool PokScheduledChargeStoppable = false,
    // S5b: after the launch offer, the standard price this offer subscriber moves to and the earliest moment (UTC) a
    // renewal costs it. Null unless the notice was sent and the switch is on.
    decimal? LaunchOfferStepUpAmount = null,
    string? LaunchOfferStepUpCurrency = null,
    DateTime? LaunchOfferStepUpFrom = null,
    // #596 (a)/(b): the period has ended and the studio keeps its plan while the saved card is charged ("charging") or
    // tried again on days 1, 3 and 7 ("retrying"); null otherwise or with the switch off. PokPlanKeptUntil: the latest
    // moment (UTC) it keeps the plan. PokChargeNextTryAt: when the card is tried again (null when it is not).
    string? PokChargeHold = null,
    DateTime? PokPlanKeptUntil = null,
    DateTime? PokChargeNextTryAt = null,
    // CASH-PLANS: set only by the admin's manual activation: true when it recorded the next month of the plan the studio
    // was already on, false when it started a new one. CurrentPeriodEnd is the day paid through either way.
    bool? Renewal = null,
    // CASH-PLANS: a month paid in cash or by bank transfer that ended with no payment recorded: when it ended, and the
    // day the studio moves to Free if none is (both UTC). Null on every other plan, and when the admin excluded this one
    // from dunning: then no email goes out and it stays on its plan.
    DateTime? CashUnpaidSince = null,
    DateTime? CashMovesToFreeOn = null);
