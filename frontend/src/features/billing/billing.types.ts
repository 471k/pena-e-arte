// The admin's shape of a plan price (GET /platform/plans), with its Stripe price id for the plan editor.
export interface PlanPriceResponse {
  id:            string;
  interval:      "Monthly" | "Yearly";
  price:         number;
  stripePriceId: string | null;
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
  stripeSubscriptionId:   string | null;
  cancelAtPeriodEnd:      boolean;
}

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
  maxNotificationsPerMonth: number | null;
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

// An owner's plan price (GET /billing/plans): no Stripe price id. isPurchasable is true when the price is on
// sale and either free or linked to a Stripe price, so the subscribe page can offer it.
export interface OwnerPlanPriceResponse {
  id:            string;
  interval:      "Monthly" | "Yearly";
  price:         number;
  isActive:      boolean;
  isPurchasable: boolean;
}

// An owner's plan (GET /billing/plans): no subscriber count (a platform-wide number about other studios),
// no Stripe price ids, never a retired plan.
export interface OwnerPlanResponse extends Omit<PlanResponse, "subscriberCount" | "prices"> {
  prices: OwnerPlanPriceResponse[];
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
  notificationsPerMonth: PlanUsageDimension;
  storageGb:             PlanUsageDimension;
  locations:             PlanUsageDimension;
}

export interface BillingPortalResponse {
  url: string;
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

// Same as priceFor, but only a price the server marks purchasable: a paid price with no linked
// Stripe price isn't (checkout would fail with "This plan is not available for online checkout");
// free is, once active. The server decides (OwnerPlanPriceResponse.isPurchasable), so the owner
// never needs the Stripe id. Used by the subscribe flow only — BillingPage keeps priceFor so it
// can still display a current plan even if unlinked.
export function purchasablePriceFor(plan: OwnerPlanResponse, interval: "Monthly" | "Yearly"): OwnerPlanPriceResponse | undefined {
  const price = priceFor(plan, interval);
  return price?.isPurchasable ? price : undefined;
}
