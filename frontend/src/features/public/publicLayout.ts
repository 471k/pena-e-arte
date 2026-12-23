// The shape Home and the six pages for studios share (STUDIO-PAGES, 22 Dec 2026). Moved out of HomePage.tsx unchanged. The
// account pages (ACCOUNT-PAGES, 23 Dec 2026) use CONTAINER.

/** Each band's content width: 1440px at most, with the screen's side padding (20px below 900, up to 80px). */
export const CONTAINER: string = "mx-auto w-full max-w-[90rem] px-5 min-[900px]:px-[clamp(1.25rem,5.5vw,5rem)]";
export const SECTION_GAP: string = "pt-[clamp(4rem,8vw,7.5rem)]";
export const BIG_HEADING: string = "text-[clamp(2.125rem,4.2vw,3.75rem)] font-semibold leading-[1.02] tracking-[-0.04em]";
export const ROW_LINK: string =
  "inline-flex min-h-11 items-center text-[17px] font-medium text-link underline underline-offset-4 hover:text-foreground " +
  "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring rounded-sm";
// D4: the brand display face, for the display lines of Home and the h1 of the pages for studios (typography.test.tsx).
export const DISPLAY: string = "font-brand-display font-bold tracking-[-0.02em]";
/** The h1 of the six pages for studios. A word breaks only when it can't fit its line (a small phone at 200% text). */
export const STUDIO_H1: string = `${DISPLAY} text-[clamp(2.5rem,4.6vw,4rem)] leading-[1.04] text-balance wrap-break-word`;
/** A paragraph on the three /use/* pages. */
export const STUDIO_PARAGRAPH: string = "mt-5 max-w-[42rem] text-lg text-muted-foreground";
