// Every string on the public pricing page (`/pricing`), LP2 (2026-12-04). The lines marked "marketing" are
// marketing's copy (engineering handoff, 2026-12-05: P1, P2, P7, P8, P9, P16, P17, P19, P20, P23, P25, P38, P44, P46);
// those still marked TODO(marketing) are placeholders marketing kept. No price, plan name or limit is typed here: those come from the API
// (GET /public/plans). The trial length comes from the API too (`trialDays`, since W2), with TRIAL_DAYS as the
// fallback; the one deliberate exception is the plan that gets the "best for most studios" chip (assumption A2,
// a single constant).

/** The trial length in days: fallback only; the API carries trialDays since W2 (`PublicPlanResponse.TrialDays`,
 *  14 on paid plans, null on Free). Used while plans are loading, or when the API sends no usable value
 *  (see trialDaysFrom in components/pricing/pricingPlans.ts). */
export const TRIAL_DAYS: number = 14;

/** Assumption A2: the plan named exactly this gets the chip. No such plan in the API, no chip. */
export const RECOMMENDED_PLAN_NAME: string = "Studio";

// P1 (marketing)
export const PRICING_HEADLINE: string = "Start free. Pay when your studio grows.";
// P2 (marketing)
export const PRICING_SUBLINE: string =
  "Try every feature free, then choose what fits. We take no cut of your bookings: clients pay your studio directly.";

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

// P7 (marketing)
export function trialTitle(days: number): string {
  return `${days} days free. No card needed.`;
}
// P8 (marketing): the highlight line directly under the trial title.
export const TRIAL_HIGHLIGHT: string = "Get your bookings out of the DMs";
// P9 (marketing)
export const TRIAL_TEXT: string =
  "Set up your studio and use every feature for the whole trial. We don't ask for a card, and we don't charge you.";
// P16 (marketing): the price line in the trial card's right half, above the button (below the offer strip and its
// countdown while an offer runs). Never says "card" or "charge" (a test pins it). This is the POK-mode line: a lapsed
// trial moves to Free only once billing runs on POK (W1 step 4); until then the page shows TRIAL_PRICE_LINE_STRIPE.
export const TRIAL_PRICE_LINE: string =
  "Nothing to pay today. When the trial ends, you move to the Free plan until you choose a paid one.";
// TODO(marketing): Stripe-mode variant, shown until W1 step 4. Built from today's facts (a lapsed trial goes read-only
// for TrialPolicy.GraceDays = 7, then needs a plan). No "card" or "charge".
export const TRIAL_PRICE_LINE_STRIPE: string =
  "Nothing to pay today. When the trial ends, choose a plan to keep using everything.";
/** P16 for the active billing provider (trialEndsOnFreeFrom). */
export function trialPriceLine(endsOnFree: boolean): string {
  return endsOnFree ? TRIAL_PRICE_LINE : TRIAL_PRICE_LINE_STRIPE;
}
// P17 (marketing)
export const TRIAL_CTA: string = "Start your free trial";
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

// P44 (marketing)
export function freeLine(artists: string, appointments: string): string {
  return `Not ready? Stay on Free: ${artists}, ${appointments}`;
}

// P25 (marketing): the tagline under each paid plan's name, matched by the live plan name like
// RECOMMENDED_PLAN_NAME (W2's names). A plan with no entry shows no tagline.
export const PLAN_TAGLINES: Readonly<Record<string, string>> = {
  "Solo": "For artists working on their own",
  "Studio": "For a small team of artists",
  "Studio Plus": "For larger, busier studios",
};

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
// P38 (marketing)
export const ROW_BRANDING: string = "No TattooOS branding";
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

// ── D29 step 1: the cancel-and-export line under the plans ──
// Shown only while the API says so (`showCancelExportLine`, server setting Pricing:ShowCancelExportLine). The three
// parts read as one line: "No contract. Cancel in the app any time. Export your clients, appointments and payments."
// It names the three exports that exist, not "your data": a one-step full export is not built (D29 step 2).
// TODO(marketing): placeholder (the exact line is marketing's; "No contract" beside the yearly refund terms is Legal's)
export const CANCEL_EXPORT_BEFORE: string = "No contract. Cancel in the app any time. ";
// TODO(marketing): placeholder (the link's text; it must keep naming only what the exports hold)
export const CANCEL_EXPORT_LINK: string = "Export your clients, appointments and payments";
// TODO(marketing): placeholder
export const CANCEL_EXPORT_AFTER: string = ".";
/** Not copy: where the link goes. The standalone manual's section that lists the exports and what they leave out.
 *  The manual, not in-app Help, because this page is read signed out. A test checks the section exists. */
export const CANCEL_EXPORT_HELP_HREF: string = "/user-manual/index.html#owner-data-export";
/** Not marketing copy: read to screen-reader users only, after the link's text. */
export const OPENS_IN_NEW_TAB: string = " (opens in a new tab)";

// ── Phase 2: the trial card's pop-ups ──
// TODO(marketing): placeholder
export const TRIAL_INCLUDES_TRIGGER: string = "What's in the trial";
// TODO(marketing): placeholder
export const TRIAL_INCLUDES_TITLE: string = "What's in the trial";
// P19 (marketing)
export function trialIncludesIntro(days: number): string {
  return `For ${days} days, your studio gets all of it:`;
}
// P20 (marketing; features the product has today, as on /features)
export const TRIAL_INCLUDES_POINTS: ReadonlyArray<string> = [
  "Online booking, with deposits you set",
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
// P23 (marketing). D11 / D12. Says "no card" without the words card or charge, so nothing here can be read as a
// charge coming (a test pins that the dialog never says "card" or "charge"). The POK-mode points: point 2 is true
// only once billing runs on POK (W1 step 4); until then the dialog shows TRIAL_ENDS_POINTS_STRIPE.
export const TRIAL_ENDS_POINTS: ReadonlyArray<string> = [
  "You start without giving any payment details.",
  "When it ends, you move to the Free plan. Nothing is billed.",
  "Your clients, bookings and files stay put.",
  "Pick a paid plan any time from Billing in the app.",
];
// TODO(marketing): Stripe-mode variant, shown until W1 step 4. Point 2 only differs, built from today's facts
// (read-only for TrialPolicy.GraceDays = 7 days, then a plan is needed). No "card" or "charge".
export const TRIAL_ENDS_POINTS_STRIPE: ReadonlyArray<string> = [
  TRIAL_ENDS_POINTS[0],
  "When it ends, your studio becomes read-only for 7 days. Choose a plan in that time to keep going.",
  TRIAL_ENDS_POINTS[2],
  TRIAL_ENDS_POINTS[3],
];
/** P23 for the active billing provider (trialEndsOnFreeFrom). */
export function trialEndsPoints(endsOnFree: boolean): ReadonlyArray<string> {
  return endsOnFree ? TRIAL_ENDS_POINTS : TRIAL_ENDS_POINTS_STRIPE;
}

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
// P46 (marketing): the rule Phi set on 4 Dec 21:28 (F2, Q6): after the offer the standard price applies, with at
// least one month's notice to studios that subscribed during it. Shown only while the offer shows. `lastDay` is the
// same date as the strip's, so the two never disagree.
export function offerAfterEnd(lastDay: string): string {
  return `After ${lastDay}, the standard price applies. If you subscribed during the offer, you'll hear from us at least one month before your price changes.`;
}
// TODO(marketing): placeholder (visually hidden context for a struck price)
export const PRICE_WAS: string = "was";
// TODO(marketing): placeholder
export const PRICE_NOW: string = "now";
