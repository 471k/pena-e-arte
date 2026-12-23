/** A link that stands on its own line or beside a heading on a studio's or an artist's page: 44px high, underlined. Both
 *  of these may hold a name, and a name can be one word wider than a small phone at large text: it breaks then. */
export const STANDALONE_LINK: string =
  "inline-flex min-h-11 max-w-full items-center rounded-sm text-link [overflow-wrap:anywhere] underline underline-offset-4 transition-colors hover:text-foreground " +
  "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";

/** The one button these pages are about. */
export const BOOK_BUTTON: string = "min-h-12 w-full text-base font-semibold [overflow-wrap:anywhere]";
