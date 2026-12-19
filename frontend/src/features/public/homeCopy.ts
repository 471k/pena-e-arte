// Every string on the public home page (`/`) that is new with LP1 (2026-12-04, clients first).
// H1, H2, H5, H6 and H8 are marketing's copy (engineering handoff, 2026-12-05). Every other string here is final since
// Marketing's answers of 19 Dec 2026 (REDESIGN-INK copy sheet): the placeholders were kept as written, or replaced.
// Kept in one file so the copy can be swapped without touching the layout.

// H1 (the page's only h1)
export const HOME_HEADLINE: string = "Find the right studio for your next tattoo";
// H2
export const HOME_SUBLINE: string =
  "Browse studio and artist portfolios near you, then send a booking request the studio confirms.";
// H4 (Marketing kept it, 2026-12-05 and 2026-12-19)
export const HOME_STUDIOS_HEADING: string = "For studios";
// H5
export const HOME_STUDIOS_SENTENCE: string =
  "Get bookings, deposits, consent forms and design approvals out of your DMs and into one place.";
// H6
export const HOME_STUDIOS_ACTION: string = "See how it works";
// H8 (the FAQ line at the end of /features)
export const FEATURES_FAQ_LINE: string = "Still have questions? Read the FAQ";

// ── LP3 (6 Dec 2026): the fuller home page. Marketing kept every line as written (19 Dec 2026). ──

// S1: the hero search
export const HOME_SEARCH_LABEL: string = "Search studios";
// The field's own words (label, placeholder, hint, chips) are in search/searchCopy.ts since REDESIGN-INK P2: Home and
// Discover share one field. The two P1 fields' labels and placeholders retired with them.
// The single main action (LP1 D1), now the search form's submit button.
export const HOME_SEARCH_SUBMIT: string = "Discover studios";

// S8: style links
export const HOME_STYLES_HEADING: string = "Browse by style";
// REDESIGN-INK (18 Dec 2026): the link beside the heading, to Discover with no style chosen. Engineering's wording (D9).
export const HOME_STYLES_ALL: string = "All styles";

// S2: studios near Tirana
export const HOME_NEARBY_HEADING: string = "Studios near Tirana";
export const HOME_NEARBY_SEE_ALL: string = "See all studios";
// Shown instead of the row while fewer than 3 studios are published near Tirana (D3).
export const HOME_FIRST_STUDIOS_SENTENCE: string = "Run a tattoo studio?";
export const HOME_FIRST_STUDIOS_LINK: string = "Be one of the first studios on TattooOS";

// S3: latest work
export const HOME_LATEST_HEADING: string = "Latest work";
export const HOME_LATEST_SEE_MORE: string = "See more work";

// S4: how booking works. Checked against Help's client articles (client-book-appointment, client-deposit-pay):
// the client picks an artist and a time; a deposit can be paid right after the request is sent, not only after the
// studio accepts; the studio replies within 24 hours. It can decline, so step 3 says "replies", not "confirms"
// (Marketing R1, 19 Dec 2026).
export const HOME_HOW_HEADING: string = "How booking works";
// REDESIGN-INK (18 Dec 2026): LP3's three one-line steps, split into a heading (h3, numbered on the page) and a line
// each, with the same meaning. Engineering's wording (D9), on Marketing's copy sheet.
export const HOME_HOW_STEP_TITLES: readonly string[] = [
  "Find a studio",
  "Send a booking request",
  "The studio replies within 24 hours",
];
export const HOME_HOW_STEP_LINES: readonly string[] = [
  "Browse portfolios and styles near you.",
  "Choose an artist and a time, and describe your idea.",
  "If it takes deposits, you can pay yours as soon as you send the request.",
];

// ── D3 (10 Dec 2026): the rest of the brand master's "Before the ink" composition. ──
// Hero: the eyebrow above the h1 (the composition's own eyebrow is studio-facing, so the clients-first hero gets
// its own line).
// Wording confirmed by Marketing (14 Dec 2026), as are the caption and the studios lines below.
export const HOME_EYEBROW: string = "From idea to appointment";
// The caption beside the cartridge from 900px (REDESIGN-INK D4). The framed plate's label strip
// (HOME_PLATE_LABEL "01 / Studio tools", HOME_PLATE_SERIES "After Hours") retired with the plate.
export const HOME_PLATE_CAPTION: string = "The drawing is yours.";
// The For studios band carries the composition's studio-facing words, for the audience they were written for:
// HOME_STUDIOS_HEADING becomes the band's eyebrow, then this display line, the accent rule and the tagline.
export const HOME_STUDIOS_DISPLAY: string = "Before the ink.";
export const HOME_STUDIOS_TAGLINE: string = "Software for tattoo artists & studios.";

// S6: the For studios band, additions
// Marketing's wording (14 Dec 2026)
export const HOME_STUDIOS_BULLETS: readonly string[] = [
  "Booking requests and deposits, out of the DMs",
  "Consent forms and design approvals, online",
  "Automatic reminders by SMS and email",
];
export const HOME_STUDIOS_PRICING_ACTION: string = "See pricing";
// REDESIGN-INK D6 (18 Dec 2026): the band's one main button; See how it works, See pricing and FAQ are plain links
// beside it, and the separate "Features · Pricing · FAQ" nav is gone. Marketing's wording (R2, 19 Dec 2026): the same
// words as the pricing page's trial button (pricingCopy.ts TRIAL_CTA), on purpose; /register starts that trial.
export const HOME_STUDIOS_REGISTER_ACTION: string = "Start your free trial";
export const HOME_STUDIOS_FAQ_ACTION: string = "FAQ";
