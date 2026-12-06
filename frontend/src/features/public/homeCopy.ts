// Every string on the public home page (`/`) that is new with LP1 (2026-12-04, clients first).
// H1, H2, H5, H6 and H8 are marketing's copy (engineering handoff, 2026-12-05). H4 ("For studios") is still
// LP1's placeholder: marketing kept it. Kept in one file so the copy can be swapped without touching the layout.

// H1 (the page's only h1)
export const HOME_HEADLINE: string = "Find the right studio for your next tattoo";
// H2
export const HOME_SUBLINE: string =
  "Browse studio and artist portfolios near you, then send a booking request the studio confirms.";
// TODO(marketing): placeholder (H4; marketing kept it on 2026-12-05)
export const HOME_STUDIOS_HEADING: string = "For studios";
// H5
export const HOME_STUDIOS_SENTENCE: string =
  "Get bookings, deposits, consent forms and design approvals out of your DMs and into one place.";
// H6
export const HOME_STUDIOS_ACTION: string = "See how it works";
// H8 (the FAQ line at the end of /features)
export const FEATURES_FAQ_LINE: string = "Still have questions? Read the FAQ";

// ── LP3 (6 Dec 2026): the fuller home page. Placeholders until marketing's copy-only PR. ──

// S1: the hero search
// TODO(marketing): placeholder
export const HOME_SEARCH_LABEL: string = "Search studios";
// TODO(marketing): placeholder
export const HOME_SEARCH_WHAT_LABEL: string = "Style or artist";
// TODO(marketing): placeholder
export const HOME_SEARCH_WHAT_PLACEHOLDER: string = "e.g. fineline, Blackwork";
// TODO(marketing): placeholder
export const HOME_SEARCH_WHERE_LABEL: string = "City";
// TODO(marketing): placeholder
export const HOME_SEARCH_WHERE_PLACEHOLDER: string = "e.g. Tirana";
// The single main action (LP1 D1), now the search form's submit button.
export const HOME_SEARCH_SUBMIT: string = "Discover studios";

// S8: style links
// TODO(marketing): placeholder
export const HOME_STYLES_HEADING: string = "Browse by style";

// S2: studios near Tirana
// TODO(marketing): placeholder
export const HOME_NEARBY_HEADING: string = "Studios near Tirana";
// TODO(marketing): placeholder
export const HOME_NEARBY_SEE_ALL: string = "See all studios";
// Shown instead of the row while fewer than 3 studios are published near Tirana (D3).
// TODO(marketing): placeholder
export const HOME_FIRST_STUDIOS_SENTENCE: string = "Run a tattoo studio?";
// TODO(marketing): placeholder
export const HOME_FIRST_STUDIOS_LINK: string = "Be one of the first studios on TattooOS";

// S3: latest work
// TODO(marketing): placeholder
export const HOME_LATEST_HEADING: string = "Latest work";
// TODO(marketing): placeholder
export const HOME_LATEST_SEE_MORE: string = "See more work";

// S4: how booking works. Checked against Help's client articles (client-book-appointment, client-deposit-pay):
// the client picks an artist and a time; a deposit can be paid right after the request is sent, not only after
// the studio confirms; the studio replies within 24 hours.
// TODO(marketing): placeholder
export const HOME_HOW_HEADING: string = "How booking works";
// TODO(marketing): placeholder
export const HOME_HOW_STEPS: readonly string[] = [
  "Find a studio: browse portfolios and styles near you.",
  "Send a booking request: choose an artist and a time, and describe your idea.",
  "The studio confirms within 24 hours. If it takes deposits, you can pay yours as soon as you send the request.",
];

// S6: the For studios band, additions
// TODO(marketing): placeholder
export const HOME_STUDIOS_BULLETS: readonly string[] = [
  "Online booking and deposits",
  "Consent forms and design approvals",
  "Reminders by SMS and email",
];
// TODO(marketing): placeholder
export const HOME_STUDIOS_PRICING_ACTION: string = "See pricing";
