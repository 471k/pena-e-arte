// The admin's shape of a plan price (GET /platform/plans).
export interface PlanPriceResponse {
  id:            string;
  interval:      "Monthly" | "Yearly";
  price:         number;
  isActive:      boolean;
}

export interface SubscriptionResponse {
  id:                     string;
  studioId:               string;
  planId:                 string | null;
  billingInterval:        "Monthly" | "Yearly";
  pendingPlanId:          string | null;
  pendingBillingInterval: "Monthly" | "Yearly" | null;
  status:                 "Trialing" | "Active" | "PastDue" | "Cancelled" | "GracePeriod";
  trialExpiresAt:         string | null;
  currentPeriodEnd:       string;
  gracePeriodEnd:         string;
  cancelAtPeriodEnd:      boolean;
  // CASH-PLANS: only in the answer to the admin's manual activation: it recorded the next month of the same plan.
  renewal?:               boolean | null;
  // W1 S2: who runs card checkout: "Pok", or "None" where paid plans can't be bought (W9). The currency the studio
  // pays in by card (null = its currency isn't ALL or EUR) and its POK subscription state (null = none, "pending" =
  // started but not active yet).
  billingProvider:        BillingProvider;
  pokCurrency:            PokCurrency | null;
  pokSubscriptionState:   PokSubscriptionState | null;
  // W1 S3: when the subscription became past due (null when it isn't), and whether the plan is billed by card through
  // POK right now (the only case where "Update card" and "Retry payment" apply).
  pastDueSince:           string | null;
  pokBilled:              boolean;
  // W1 S5a: while pokBilled, what each renewal actually charges (an offer subscriber's offer price, not the list
  // price), and its currency. Null otherwise; optional so older responses still type-check.
  pokBilledAmount?:       number | null;
  pokBilledCurrency?:     PokCurrency | null;
  /** W1 S4 (S4-8): while POK-billed and past due, when POK tries the card again (UTC ISO); null when unknown. */
  pokNextRetryAt?:        string | null;
  /** W1 S4b: a refund owed by bank transfer after a card plan was cancelled (upper-case currency); null when none. */
  refundOwedAmount?:      number | null;
  refundOwedCurrency?:    string | null;
  /**
   * S4-auto: a new plan paid with the saved card at the period end ("downgrade", or the S5b "step_up"), its amount
   * (upper-case currency) and when (UTC ISO). Null when none is scheduled or the server's switch is off.
   */
  pokScheduledChargeKind?:      "downgrade" | "step_up" | null;
  pokScheduledChargeAmount?:    number | null;
  pokScheduledChargeCurrency?:  string | null;
  pokScheduledChargeAt?:        string | null;
  /** S4-auto: the owner can still stop that charge. */
  pokScheduledChargeStoppable?: boolean;
  /** S5b: after the launch offer, the standard price this studio moves to and the earliest renewal it applies to. */
  launchOfferStepUpAmount?:     number | null;
  launchOfferStepUpCurrency?:   string | null;
  launchOfferStepUpFrom?:       string | null;
  /**
   * #596: the period has ended and the studio keeps its plan while the saved card is charged ("charging") or tried
   * again on days 1, 3 and 7 ("retrying"). The latest moment it keeps the plan, and the next try (UTC ISO).
   */
  pokChargeHold?:               "charging" | "retrying" | null;
  pokPlanKeptUntil?:            string | null;
  pokChargeNextTryAt?:          string | null;
  /**
   * CASH-PLANS: a month paid in cash or by bank transfer that ended with no payment recorded: when it ended, and the day
   * the studio moves to Free if none is (UTC ISO). Both null otherwise. See unpaidCashMonth.
   */
  cashUnpaidSince?:             string | null;
  cashMovesToFreeOn?:           string | null;
}

// W1 S3: "past_due" = a renewal failed and POK is retrying (the studio keeps working); "cancelling" = cancelled on
// POK, the plan runs to the end of the paid period, then Free.
export type PokSubscriptionState = "pending" | "active" | "past_due" | "cancelling";

// W9 (9 Dec 2026): Stripe billing was removed. "None" = this environment has no paid checkout (staging, local).
export type BillingProvider = "Pok" | "None";
export type PokCurrency = "ALL" | "EUR";

// The admin's shape of a plan (GET /platform/plans): retired plans included, with the platform-wide
// subscriber count. Owners get OwnerPlanResponse instead (W7, 2 Dec 2026).
export interface PlanResponse {
  id:                       string;
  name:                     string;
  yearlyDiscountPercent:    number;
  allowBrandingRemoval:     boolean;
  subscriberCount:          number;
  maxArtists:               number | null;
  maxAppointmentsPerMonth:  number | null;
  /** Retired in W3: not enforced (core tiers send null). */
  maxNotificationsPerMonth: number | null;
  /** W3 (D7): SMS per calendar month; null = unlimited, 0 = none (Free). */
  maxSmsPerMonth?:          number | null;
  /** CMP1: campaign emails per calendar month (UTC); null = unlimited, 0 = none. */
  maxCampaignEmailsPerMonth?: number | null;
  maxStorageGb:             number | null;
  maxLocations:             number | null;
  allowApiAccess:           boolean;
  prioritySupport:          boolean;
  allowMarketingCampaigns:  boolean;
  prices:                   PlanPriceResponse[];
  // Computed server-side from the active Monthly/Yearly prices (D7) — null when either
  // is missing/inactive, Monthly is 0, or the computed saving isn't positive. Never read
  // yearlyDiscountPercent for owner-facing copy; it's admin-input-only.
  yearlySavingAmount:       number | null;
  yearlyMonthsFree:         number | null;
  // The platform's one billing currency (MrrRules.PlatformCurrency, uppercased) — read this
  // instead of hardcoding a currency per component. See shared/utils/formatCurrency.ts.
  currency:                 string;
}

// An owner's plan price (GET /billing/plans). isPurchasable is true only for an active free price (the Free plan,
// activated without a checkout). A paid plan is bought at its POK price (OwnerPlanResponse.pokPrices).
export interface OwnerPlanPriceResponse {
  id:            string;
  interval:      "Monthly" | "Yearly";
  price:         number;
  isActive:      boolean;
  isPurchasable: boolean;
}

// An owner's plan (GET /billing/plans): no subscriber count (a platform-wide number about other studios),
// never a retired plan.
export interface OwnerPlanResponse extends Omit<PlanResponse, "subscriberCount" | "prices"> {
  prices: OwnerPlanPriceResponse[];
  // W1 S2: POK prices in the studio's own currency (founding never listed). In "None" mode: the list prices.
  pokPrices?: OwnerPokPriceResponse[] | null;
  // W1 S5a: the launch offer in the studio's currency, null unless checkout charges it right now.
  pokOffer?:  OwnerPokOfferResponse | null;
}

// W1 S5a: `prices` are the offer plans' own amounts (what checkout charges); `endsAtUtc` is ISO 8601 UTC.
export interface OwnerPokOfferResponse {
  percentOff: number;
  endsAtUtc:  string;
  prices:     OwnerPokPriceResponse[];
}

export interface OwnerPokPriceResponse {
  interval: "Monthly" | "Yearly";
  amount:   number;
  currency: PokCurrency;
}

// ── POK checkout (W1 S2) ──────────────────────────────────────────────────────────────────────────────────────

export interface PokCheckoutResponse {
  confirmUrl: string;
}

// W1 S4c: changing a card plan paid through POK. An upgrade is paid in full on a new POK checkout (the refund for the
// unused part of the current plan is owed by bank transfer); a downgrade, or yearly → monthly, waits for the period end.
export type PokPlanChangeKind = "Upgrade" | "Downgrade";

export interface PokPlanChangeQuoteResponse {
  kind:            PokPlanChangeKind;
  planId:          string;
  planName:        string;
  billingInterval: "Monthly" | "Yearly";
  newPrice:        number;
  currency:        PokCurrency;
  isLaunchOffer:   boolean;
  // ISO 8601 UTC: now for an upgrade, the current period end for a downgrade.
  effectiveAt:     string;
  refundAmount:    number;
  refundRule:      "UpgradeUnusedDays" | "YearlyFormula" | null;
  refundChargeId:  string | null;
  unusedDays:      number | null;
  daysInPeriod:    number | null;
  monthsUsed:      number | null;
  // S4-auto: true when confirming this upgrade charges newPrice to the card saved for the current plan, at once and
  // with no POK page. Absent or false (the server's switch is off): POK's checkout page, as before.
  savedCardCharge?: boolean;
}

// Echoes the quote the owner confirmed; the server refuses (409) if it no longer matches.
export interface ChangePokPlanRequest {
  planId:          string;
  billingInterval: "Monthly" | "Yearly";
  kind:            PokPlanChangeKind;
  newPrice:        number;
  refundAmount:    number;
  refundChargeId:  string | null;
  effectiveAt:     string;
  // S4-auto: sent as true only when the owner confirmed the quote's saved-card wording. Never names a card.
  savedCardCharge?: boolean;
}

export interface PokPlanChangeResponse {
  kind:         PokPlanChangeKind;
  // Upgrade: POK's own page to pay the new plan. Null for a downgrade, and when the saved card paid.
  confirmUrl:   string | null;
  subscription: SubscriptionResponse | null;
  // S4-auto: absent or null unless the saved card was asked for. "charged": paid, the plan has changed, no page.
  // "failed": the card was not charged and nothing changed; confirmUrl is POK's page for the same change.
  savedCard?:   "charged" | "failed" | null;
}

// W1 S3: the owner's card change (POK's own page) and payment retry.
export interface PokCardUpdateResponse {
  confirmUrl: string;
}

export interface PokRetryPaymentResponse {
  charged: boolean;
  status:  SubscriptionResponse["status"];
  // A fixed sentence when the bank declined (never the bank's own reason); null when charged.
  message: string | null;
}

export interface PokCheckoutStatusResponse {
  // "current" (W1 S3): not a checkout any more: the studio already pays on this subscription and it is past due.
  status:       "active" | "pending" | "failed" | "current";
  subscription: SubscriptionResponse | null;
}

// ── Admin: POK plans (W1 S2) ──────────────────────────────────────────────────────────────────────────────────

export interface PokPlanStatusResponse {
  name:            string;
  tier:            string;
  planId:          string;
  interval:        "Monthly" | "Yearly";
  currency:        PokCurrency;
  amount:          number;
  isFounding:      boolean;
  // W1 S5a: a launch-offer plan (badged in the admin panel).
  isLaunchOffer?:  boolean;
  totalCycles:     number | null;
  // "Retired" (W2): a live row no longer in the catalogue (the founding plans made before W2), kept for history.
  state:           "Provisioned" | "Missing" | "Retired";
  pokPlanIdPrefix: string | null;
}

export interface PokPlansOverviewResponse {
  billingProvider: BillingProvider;
  merchantPrefix:  string | null;
  isConfigured:    boolean;
  plans:           PokPlanStatusResponse[];
}

export interface PokProvisionItemResponse {
  name:            string;
  currency:        PokCurrency;
  interval:        "Monthly" | "Yearly";
  isFounding:      boolean;
  isLaunchOffer?:  boolean;
  outcome:         "created" | "already_there" | "failed" | "not_attempted" | "retired_kept";
  pokPlanIdPrefix: string | null;
  error:           string | null;
}

export interface PokProvisionResultResponse {
  merchantPrefix: string;
  dunning:        { ok: boolean; retryIntervalsDays: number[]; terminalState: string; mismatch: string | null };
  items:          PokProvisionItemResponse[];
  created:        number;
  alreadyThere:   number;
  failed:         number;
  stopped:        boolean;
}

// HLP (RUN6): what "Provision missing plans" would do now. "create": a new live plan on POK; "link": POK already has
// it, so it is recorded here and gets a new webhook secret.
export interface PokProvisionPreviewItemResponse {
  name:            string;
  currency:        PokCurrency;
  interval:        "Monthly" | "Yearly";
  isLaunchOffer:   boolean;
  action:          "create" | "link";
  pokPlanIdPrefix: string | null;
}

export interface PokProvisionPreviewResponse {
  toCreate: number;
  toLink:   number;
  items:    PokProvisionPreviewItemResponse[];
}

export interface CreateSubscriptionRequest {
  planId:          string;
  billingInterval: "Monthly" | "Yearly";
}

export interface PlanUsageDimension {
  current: number;
  max:     number | null;
}

export interface PlanUsageResponse {
  planName:              string;
  artists:               PlanUsageDimension;
  appointmentsPerMonth:  PlanUsageDimension;
  storageGb:             PlanUsageDimension;
  locations:             PlanUsageDimension;
  /** W3: SMS sent this calendar month against the plan's allowance (max null = unlimited, 0 = none).
   *  Optional only so a page served by an API from before W3 still renders. The API's retired
   *  notificationsPerMonth field is ignored. */
  smsPerMonth?:          PlanUsageDimension;
  /** FU10: true while the studio has no plan yet (its trial). SMS is capped at the trial allowance
   *  (smsPerMonth.max); every other dimension is unlimited. Optional for an API from before FU10. */
  isTrial?:              boolean;
  /** E9 gap 1: the stored bytes have reached the plan's storage limit (the same whole-byte check that refuses staff
   *  uploads; storageGb is rounded for display). Clients can still upload booking photos. Optional for an older API. */
  storageOverCap?:       boolean;
}

// Camelcase mirror of Pena_e_Arte.Contracts.Responses.CancellationQuoteResponse — what the
// owner sees before confirming a cancellation, computed by the same YearlyRefundCalculator
// the backend uses to actually issue the refund.
export interface CancellationQuoteResponse {
  billingInterval:       "Monthly" | "Yearly";
  refundAmount:          number;
  monthsUsed:            number | null;
  accessEndDate:         string;
  amountPaid:            number | null;
  monthlyReferencePrice: number | null;
  // The invoice a yearly refund was computed from; sent back on confirm (E05b-2).
  invoiceId:             string | null;
  // W1 S4d: "FirstMonth" when the first paid period comes back in full and the plan ends now (dormant until switched on).
  rule?:                 "FirstMonth" | null;
}

// Camelcase mirror of Pena_e_Arte.Contracts.Requests.CancelMySubscriptionRequest: the quote the owner is
// confirming, exactly as shown. The server cancels only if it still matches, else 409
// CANCELLATION_QUOTE_CHANGED and nothing is cancelled (E05b-2, O07).
export interface ConfirmCancellationRequest {
  billingInterval: CancellationQuoteResponse["billingInterval"];
  refundAmount:    number;
  monthsUsed:      number | null;
  amountPaid:      number | null;
  invoiceId:       string | null;
}

export function toConfirmation(quote: CancellationQuoteResponse): ConfirmCancellationRequest {
  return {
    billingInterval: quote.billingInterval,
    refundAmount:    quote.refundAmount,
    monthsUsed:      quote.monthsUsed,
    amountPaid:      quote.amountPaid,
    invoiceId:       quote.invoiceId,
  };
}

// Returns the active price for the given plan at the given billing interval, or
// undefined when the tier doesn't offer that interval (or it's currently disabled).
export function priceFor<P extends { interval: "Monthly" | "Yearly"; isActive: boolean }>(
  plan: { prices: P[] },
  interval: "Monthly" | "Yearly",
): P | undefined {
  return plan.prices.find((p) => p.interval === interval && p.isActive);
}

// Same as priceFor, but only a price the server marks purchasable: the active free price. A paid
// price never is (it is bought at its POK price). The server decides
// (OwnerPlanPriceResponse.isPurchasable). Used by the subscribe flow only; BillingPage keeps
// priceFor so it can still display the current plan's list price.
export function purchasablePriceFor(plan: OwnerPlanResponse, interval: "Monthly" | "Yearly"): OwnerPlanPriceResponse | undefined {
  const price = priceFor(plan, interval);
  return price?.isPurchasable ? price : undefined;
}

// ── RUN17: business details for the tax invoice ─────────────────────────────────────────────────────────────

/** "Nipt" or "PersonalNumber"; "None" only in a response (nothing saved yet). */
export type BillingIdKind = "Nipt" | "PersonalNumber";

/** GET/PUT /billing/details (and the admin's read for the activation form). Never the full personal number: its last
 *  three characters only. `prefill` is set only while nothing is saved: the studio's own name, address and NIPT. */
export interface BillingDetailsResponse {
  isComplete:          boolean;
  billingName:         string | null;
  addressLine:         string | null;
  city:                string | null;
  countryCode:         string | null;
  idKind:              BillingIdKind | "None";
  nipt:                string | null;
  personalNumberLast3: string | null;
  updatedAt:           string | null;
  prefill:             BillingDetailsPrefill | null;
}

export interface BillingDetailsPrefill {
  billingName: string | null;
  addressLine: string | null;
  city:        string | null;
  countryCode: string | null;
  nipt:        string | null;
}

/** An empty personalNumber with idKind "PersonalNumber" keeps the number already saved. */
export interface UpdateBillingDetailsRequest {
  billingName:    string;
  addressLine:    string;
  city:           string;
  countryCode:    string;
  idKind:         BillingIdKind;
  nipt:           string | null;
  personalNumber: string | null;
}
