// Owner-facing billing strings added by W1 S5a (the launch offer, 6 Dec 2026). Placeholders: marketing replaces them in
// a copy-only PR.

// TODO(marketing): placeholder. `lastDay` is offerLastDayShort(): the last day the offer is on, e.g. "15 February".
export function launchOfferLine(lastDay: string): string {
  return `Launch offer: last day ${lastDay}`;
}

// TODO(marketing): placeholder. Visually hidden before the struck-through standard price, so a screen reader says
// "Was 2,000 ALL" instead of reading two prices with no relation.
// RUN8 Phase 10: the struck amount is the standard price, never a former one (it was never charged).
// TODO(marketing): Phi asked marketing to check this wording (10 Dec).
export const WAS_PRICE_LABEL: string = "Standard price";

// W9 (9 Dec 2026): Billing:Provider = None (staging, local). The same sentence the server answers when a paid
// checkout is started there (code PAID_PLANS_UNAVAILABLE).
export const PAID_PLANS_UNAVAILABLE: string = "Paid plans can't be bought in this environment.";
