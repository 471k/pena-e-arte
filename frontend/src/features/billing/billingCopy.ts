// Owner-facing billing strings added by W1 S5a (the launch offer, 6 Dec 2026). Placeholders: marketing replaces them in
// a copy-only PR.

// TODO(marketing): placeholder. `lastDay` is offerLastDayShort(): the last day the offer is on, e.g. "15 February".
export function launchOfferLine(lastDay: string): string {
  return `Launch offer: last day ${lastDay}`;
}

// TODO(marketing): placeholder. Visually hidden before the struck-through standard price, so a screen reader says
// "Was 2,000 ALL" instead of reading two prices with no relation.
export const WAS_PRICE_LABEL: string = "Was";
