import type { OwnerPlanResponse } from "../billing.types";

/** The launch offer for one plan card: what it charges, the standard price it replaces, and when it ends. */
export interface CardOffer {
  amount:         number;
  standardAmount: number;
  endsAtUtc:      string;
}

/**
 * W1 S5a: the offer to show on a plan card at `cycle`, or null. Shown only while the offer is still running at `nowMs`
 * (an ended offer stays hidden even if a cached response still carries it) and only for an interval the offer has,
 * next to a standard price to strike through. The amount comes from the offer plan (what checkout charges), never
 * from percentOff.
 */
export function cardOffer(plan: OwnerPlanResponse, cycle: "Monthly" | "Yearly", nowMs: number): CardOffer | null {
  const offer = plan.pokOffer;
  if (!offer || !(Date.parse(offer.endsAtUtc) > nowMs)) return null;
  const offerPrice = offer.prices.find((p) => p.interval === cycle);
  const standard = plan.pokPrices?.find((p) => p.interval === cycle);
  if (!offerPrice || !standard) return null;
  return { amount: offerPrice.amount, standardAmount: standard.amount, endsAtUtc: offer.endsAtUtc };
}

/**
 * The offer's last day in Europe/Tirane as "15 February" (no year: the end is always a few weeks away). Same rule as the
 * public pricing page's offerLastDay: the offer ends at an instant (16 Feb 00:00 Tirane), so its last day is the Tirane
 * date of the instant one millisecond before.
 */
export function offerLastDayShort(endsAtUtc: string): string {
  return new Intl.DateTimeFormat("en-GB", { timeZone: "Europe/Tirane", day: "numeric", month: "long" })
    .format(new Date(Date.parse(endsAtUtc) - 1));
}
