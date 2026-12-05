// Every string on the public pricing page (`/pricing`), LP2 (2026-12-04). None of it is final copy:
// marketing supplies the real lines. No price, plan name or limit is typed here: those come from the API
// (GET /public/plans). The trial length comes from the API too (`trialDays`, since W2), with TRIAL_DAYS as the
// fallback; the one deliberate exception is the plan that gets the "best for most studios" chip (assumption A2,
// a single constant).

/** The trial length in days: fallback only; the API carries trialDays since W2 (`PublicPlanResponse.TrialDays`,
 *  14 on paid plans, null on Free). Used while plans are loading, or when the API sends no usable value
 *  (see trialDaysFrom in components/pricing/pricingPlans.ts). */
export const TRIAL_DAYS: number = 14;

/** Assumption A2: the plan named exactly this gets the chip. No such plan in the API, no chip. */
export const RECOMMENDED_PLAN_NAME: string = "Studio";

// TODO(marketing): placeholder
export const PRICING_HEADLINE: string = "Simple pricing for tattoo studios";
// TODO(marketing): placeholder
export const PRICING_SUBLINE: string =
  "Try everything free, then pick the plan that fits your studio. No commission on your bookings: clients pay the studio, not TattooOS.";

// TODO(marketing): placeholder
export const BILLING_SWITCH_LABEL: string = "Billing period";
// TODO(marketing): placeholder
export const BILLING_MONTHLY: string = "Monthly";
// TODO(marketing): placeholder
export const BILLING_ANNUAL: string = "Annual";
// TODO(marketing): placeholder
export function annualSavingChip(percent: number): string {
  return `Save up to ${percent}%`;
}
// TODO(marketing): placeholder (the badge on a plan's button on Annual)
export function planSavingBadge(percent: number): string {
  return `Save ${percent}%`;
}

// TODO(marketing): placeholder
export function trialTitle(days: number): string {
  return `Free for ${days} days, no card needed`;
}
// TODO(marketing): placeholder
export const TRIAL_TEXT: string =
  "Register your studio and use every feature for the whole trial. Nothing is charged, and no card is asked for.";
// TODO(marketing): placeholder
export const TRIAL_CTA: string = "Start free trial";
// TODO(marketing): placeholder
export const TRIAL_CHIPS_LABEL: string = "Included in the trial";
// TODO(marketing): placeholder (features the product has today, as on /features)
export const TRIAL_CHIPS: ReadonlyArray<string> = [
  "Online booking",
  "Deposits",
  "Consent forms",
  "Design approvals",
  "Reminders",
  "Client profiles",
];

// TODO(marketing): placeholder
export function freeLine(artists: string, appointments: string): string {
  return `Or stay on Free: ${artists}, ${appointments}`;
}

// TODO(marketing): placeholder
export const RECOMMENDED_CHIP: string = "Best for most studios";
// TODO(marketing): placeholder
export function choosePlan(name: string): string {
  return `Choose ${name}`;
}
// TODO(marketing): placeholder
export const PER_MONTH: string = "/ month";
// TODO(marketing): placeholder
export const PER_MONTH_BILLED_YEARLY: string = "/mo, billed yearly";
// TODO(marketing): placeholder
export function yearlyTotal(amount: string): string {
  return `${amount} a year`;
}
// TODO(marketing): placeholder (a paid plan with no yearly price, shown on Annual)
export const MONTHLY_ONLY: string = "Billed monthly only";

// TODO(marketing): placeholder
export const UNLIMITED: string = "Unlimited";
// TODO(marketing): placeholder
export function artistsLine(max: number | null): string {
  if (max === null) return "Unlimited artists";
  return max === 1 ? "1 artist" : `${max.toLocaleString("en")} artists`;
}
// TODO(marketing): placeholder. `sms` is false until the API sends maxSmsPerMonth (W3); the line then
// falls back to maxNotificationsPerMonth, labelled "reminders".
export function messagesLine(max: number | null, sms: boolean): string {
  const unit = sms ? "SMS reminders" : "reminders";
  return max === null ? `Unlimited ${unit}` : `${max.toLocaleString("en")} ${unit} a month`;
}
// TODO(marketing): placeholder
export function appointmentsLine(max: number | null): string {
  return max === null ? "Unlimited appointments" : `${max.toLocaleString("en")} appointments a month`;
}

// TODO(marketing): placeholder
export const INCLUDED_HEADING: string = "Included in plan";
// TODO(marketing): placeholder
export const INCLUDED_YES: string = "Included";
// TODO(marketing): placeholder
export const INCLUDED_NO: string = "Not included";
// TODO(marketing): placeholder
export const ROW_BRANDING: string = "TattooOS branding removed";
// TODO(marketing): placeholder
export const ROW_CAMPAIGNS: string = "Email campaigns";
// TODO(marketing): placeholder
export const ROW_API: string = "API and webhooks";
// TODO(marketing): placeholder
export const ROW_STORAGE: string = "File storage";
// TODO(marketing): placeholder
export const ROW_LOCATIONS: string = "Locations";
// TODO(marketing): placeholder
export function storageValue(gb: number | null): string {
  return gb === null ? UNLIMITED : `${gb.toLocaleString("en")} GB`;
}
// TODO(marketing): placeholder
export function locationsValue(max: number | null): string {
  return max === null ? UNLIMITED : max.toLocaleString("en");
}

// TODO(marketing): placeholder
export function smallPrintTrial(days: number): string {
  return `The ${days}-day trial needs no card and charges nothing.`;
}
// TODO(marketing): placeholder (Legal's yearly refund wording is pending; this only points at the Terms)
export const SMALL_PRINT_REFUND_BEFORE: string = "A yearly plan cancelled early is refunded as the ";
// TODO(marketing): placeholder
export const SMALL_PRINT_REFUND_LINK: string = "Studio Terms";
// TODO(marketing): placeholder
export const SMALL_PRINT_REFUND_AFTER: string = " set out.";
/** F5 (Legal / Finance): VAT-inclusive, exclusive, or not charged is undecided, so no VAT sentence is shown.
 *  TODO(marketing): set the sentence once F5 is answered. */
export const SMALL_PRINT_VAT: string | null = null;

// ── Phase 2: the trial card's pop-ups ──
// TODO(marketing): placeholder
export const TRIAL_INCLUDES_TRIGGER: string = "What's in the trial";
// TODO(marketing): placeholder
export const TRIAL_INCLUDES_TITLE: string = "What's in the trial";
// TODO(marketing): placeholder
export function trialIncludesIntro(days: number): string {
  return `For ${days} days your studio can use everything TattooOS does today:`;
}
// TODO(marketing): placeholder (features the product has today, as on /features)
export const TRIAL_INCLUDES_POINTS: ReadonlyArray<string> = [
  "Online booking, with deposits set your way",
  "Digital consent and intake forms",
  "Design approvals with your clients",
  "Client profiles and tattoo history",
  "Automatic email and SMS reminders",
  "Studio and artist pages, plus a booking widget for your own site",
];
// TODO(marketing): placeholder
export const TRIAL_ENDS_TRIGGER: string = "What happens after the trial";
// TODO(marketing): placeholder
export const TRIAL_ENDS_TITLE: string = "What happens after the trial";
// TODO(marketing): placeholder
export function trialEndsIntro(days: number): string {
  return `The trial lasts ${days} days.`;
}
// TODO(marketing): placeholder. D11 / D12. Says "no card" without the words card or charge, so nothing here can be
// read as a charge coming (a test pins that the dialog never says "card" or "charge").
export const TRIAL_ENDS_POINTS: ReadonlyArray<string> = [
  "You start it without giving any payment details.",
  "When it ends, you move to the Free plan and nothing is billed.",
  "Your clients, bookings and files stay where they are.",
  "Choose a paid plan any time from Billing inside the app.",
];

// ── Phase 3: the launch offer (dormant until the API sends `offer`) ──
// TODO(marketing): placeholder. `lastDay` is offerLastDay(): the last day the offer is on (phase 5b).
export function offerStrip(percentOff: number, lastDay: string, uniform: boolean): string {
  return `Launch offer: ${uniform ? "" : "up to "}${percentOff}% off, last day ${lastDay}`;
}
// TODO(marketing): placeholder. LP2 phase 5 (Phi, 4 Dec 21:28: "add a countdown on the page to that date").
// The time left comes from the API's endsAtUtc (formatTimeLeft), e.g. "12 days 4 h", "5 h 20 min", "9 min".
export function offerCountdown(timeLeft: string): string {
  return `Ends in ${timeLeft}`;
}

// TODO(marketing): placeholder
export function offerBadge(percentOff: number): string {
  return `-${percentOff}%`;
}
// TODO(marketing): placeholder wording of the rule Phi set on 4 Dec 21:28 (F2, Q6): after the offer the standard
// price applies, with at least one month's notice to studios that subscribed during it. Marketing writes the final
// words; shown only while the offer shows. `lastDay` is the same date as the strip's, so the two never disagree.
export function offerAfterEnd(lastDay: string): string {
  return `After ${lastDay}, the standard price applies. Studios that subscribed during the offer are told at least one month before their price changes.`;
}
// TODO(marketing): placeholder (visually hidden context for a struck price)
export const PRICE_WAS: string = "was";
// TODO(marketing): placeholder
export const PRICE_NOW: string = "now";
