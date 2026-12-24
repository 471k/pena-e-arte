import { useRef } from "react";
import { Link } from "react-router-dom";
import { Button } from "@/shared/components/ui/button";
import { PAGE_BAR_HEIGHT_VAR, usePublishedHeight } from "@/shared/hooks/usePublishedHeight";
import { BOOK_BUTTON } from "./studio-page/linkStyles";

/**
 * The studio and artist pages' Book button on a phone or tablet: below page-lg (1100) the page's own card, with its Book
 * button, isn't beside the page. One component for both, so the conversion control can't drift between two copies.
 *
 * It is `sticky`, the last child of ClientPageLayout's root, not `fixed`: in some browsers a fixed element inside a size
 * container is placed in the container instead of the window. Sticky, it also takes its own place at the end of the
 * page, so the footer ends above it at any text size (it used to need an invisible twin for that).
 *
 * While the cookie notice shows, the bar stands on top of it rather than over it (COOKIE-BAR-UNDER-BOOK-BAR, 21 Dec):
 * the notice publishes its measured height as --cookie-bar-h (CookieConsentBanner), which is the bar's `bottom` and the
 * root's bottom padding. Before, the bar (z-[90]) covered the notice's last line, its Privacy Policy link and Got it on
 * every phone, and a tap meant for Got it opened booking. Once the notice is accepted both fall back to 0.
 *
 * It goes at the width where the header lets go (ClientPageHeader): at 200% text on a small phone the two left 6px of
 * the page. The box under the page's top then shows the same button (StudioPhoneBox, ArtistBookingCard), so there is
 * always exactly one.
 *
 * It publishes its own height as --page-bar-h, 0 while it isn't shown: the help button stands on top of it (index.css).
 */
export function QuickBookBar({ to, label }: { to: string; label: string }) {
  const bar = useRef<HTMLDivElement>(null);
  usePublishedHeight(bar, PAGE_BAR_HEIGHT_VAR, true);

  return (
    <div
      ref={bar}
      role="region"
      aria-label="Quick book bar"
      className="sticky bottom-[var(--cookie-bar-h,0px)] z-[90] border-t border-rule bg-background/95 px-5 py-3 backdrop-blur-sm
                 @max-[20rem]:hidden page-lg:hidden"
    >
      {/* wrapLabel (FU2): "Book with <a long first name>" wraps at large text instead of running off the screen. */}
      <Button wrapLabel className={BOOK_BUTTON} asChild><Link to={to}>{label}</Link></Button>
    </div>
  );
}
