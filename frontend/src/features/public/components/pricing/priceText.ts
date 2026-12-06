// FU11 (6 Dec 2026): "ALL 2,000" in the big price font is wider than a plan card on a 320px phone at 200% text, and
// the formatter's no-break space made it one unbreakable word, so the card (and the page) grew sideways. The space
// between the currency and the amount becomes an ordinary one, so the currency may sit on the line above the amount.
// Only that one boundary is opened: a no-break space INSIDE the number (some locales' thousands separator) stays, so
// the number itself never breaks.
const CURRENCY_FIRST = /^(\D*?[^\d\s\u00a0])[\s\u00a0]+(\d[\s\S]*)$/;
const CURRENCY_LAST = /^([\s\S]*\d)[\s\u00a0]+([^\d\s\u00a0]\D*)$/;

export function breakableAtCurrency(text: string): string {
  const first = CURRENCY_FIRST.exec(text);
  if (first) return `${first[1]} ${first[2]}`;
  const last = CURRENCY_LAST.exec(text);
  if (last) return `${last[1]} ${last[2]}`;
  return text;
}
