import type { PublicPlanOfferResponse, PublicPlanPriceResponse, PublicPlanResponse } from "../../publicApi";
import {
  ROW_API,
  ROW_BRANDING,
  ROW_CAMPAIGNS,
  ROW_LOCATIONS,
  ROW_STORAGE,
  locationsValue,
  storageValue,
} from "../../pricingCopy";

// Pure helpers for the pricing page (LP2, 2026-12-04). Everything is derived from what the plans API returns;
// nothing here knows a plan name, a price or a limit.

export type BillingPeriod = "Monthly" | "Yearly";

export function priceFor(plan: PublicPlanResponse, interval: BillingPeriod): PublicPlanPriceResponse | undefined {
  return plan.prices.find((p) => p.interval === interval);
}

/** A paid plan has a non-zero monthly price. */
export function isPaidPlan(plan: PublicPlanResponse): boolean {
  const monthly = priceFor(plan, "Monthly");
  return monthly !== undefined && monthly.price > 0;
}

/** The Free plan: every price is 0 (and it has at least one). */
export function isFreePlan(plan: PublicPlanResponse): boolean {
  return plan.prices.length > 0 && plan.prices.every((p) => p.price === 0);
}

/**
 * The yearly saving as a whole percent, from the API's yearlyMonthsFree (yearly = (12 - monthsFree) x monthly).
 * Floored, so it never overstates: 2 months free is 16.67%, shown as 16%, the same as the in-app Subscribe page
 * (billing/utils/yearlySavingLabel.ts floors too). Null when there is no saving or the plan has no yearly price.
 */
export function yearlySavingPercent(plan: PublicPlanResponse): number | null {
  if (plan.yearlyMonthsFree === null || plan.yearlyMonthsFree <= 0) return null;
  if (!priceFor(plan, "Yearly")) return null;
  const percent = Math.floor((plan.yearlyMonthsFree / 12) * 100);
  return percent > 0 ? percent : null;
}

/** The best saving across the paid plans, for the switch's "Save up to N%". Null hides the chip. */
export function maxYearlySavingPercent(plans: ReadonlyArray<PublicPlanResponse>): number | null {
  const percents = plans.map(yearlySavingPercent).filter((p): p is number => p !== null);
  return percents.length > 0 ? Math.max(...percents) : null;
}

/** A yearly amount as a monthly figure, rounded down to a whole unit of the currency (LP2 §1). The yearly
 *  total is always shown beside it. */
export function monthlyEquivalent(yearly: number): number {
  return Math.floor(yearly / 12);
}

export interface IncludedRow {
  label: string;
  included: boolean;
  /** Shown after the label for the rows that carry a value (storage, locations). */
  value?: string;
}

/** The same rows, in the same order, on every card: ✓ or ✗ from the API's flags, values from its limits. */
export function includedRows(plan: PublicPlanResponse): ReadonlyArray<IncludedRow> {
  return [
    { label: ROW_BRANDING, included: plan.allowBrandingRemoval },
    { label: ROW_CAMPAIGNS, included: plan.allowMarketingCampaigns },
    { label: ROW_API, included: plan.allowApiAccess },
    { label: ROW_STORAGE, included: plan.maxStorageGb !== 0, value: storageValue(plan.maxStorageGb) },
    { label: ROW_LOCATIONS, included: plan.maxLocations !== 0, value: locationsValue(plan.maxLocations) },
  ];
}

// ── Launch offer (LP2 phase 3): dormant until the API sends `offer` ──

/** True while the offer's end is still ahead by the client clock. Read on every render, never cached. */
export function isOfferLive(offer: PublicPlanOfferResponse | null | undefined, now: number = Date.now()): offer is PublicPlanOfferResponse {
  if (!offer) return false;
  const ends = Date.parse(offer.endsAtUtc);
  return Number.isFinite(ends) && ends > now;
}

/**
 * The amount checkout really charges during the offer for this interval, or null for plain prices. Shown only if
 * the offer is present, its end is in the future, and `offer.prices` has the interval being shown. Never computed
 * from percentOff: the amounts come from `offer.prices` alone (LP2 §4).
 */
export function offerPriceFor(plan: PublicPlanResponse, interval: BillingPeriod, now: number = Date.now()): number | null {
  if (!isOfferLive(plan.offer, now)) return null;
  const price = plan.offer.prices.find((p) => p.interval === interval);
  return price ? price.price : null;
}

/** The offer strip's figures: the live offers across the paid plans, the largest percent and the earliest end. */
export function liveOfferSummary(
  plans: ReadonlyArray<PublicPlanResponse>,
  now: number = Date.now(),
): { percentOff: number; endsAtUtc: string; uniform: boolean } | null {
  const live = plans.map((p) => p.offer).filter((o): o is PublicPlanOfferResponse => isOfferLive(o, now));
  if (live.length === 0) return null;
  const percentOff = Math.max(...live.map((o) => o.percentOff));
  const endsAtUtc = live.map((o) => o.endsAtUtc).sort((a, b) => Date.parse(a) - Date.parse(b))[0];
  const uniform = live.every((o) => o.percentOff === percentOff);
  return { percentOff, endsAtUtc, uniform };
}

/** A plain date in Europe/Tirane (the platform's home time zone), e.g. "31 January 2027". */
export function formatOfferEnd(endsAtUtc: string): string {
  return new Intl.DateTimeFormat("en-GB", { timeZone: "Europe/Tirane", day: "numeric", month: "long", year: "numeric" })
    .format(new Date(endsAtUtc));
}
