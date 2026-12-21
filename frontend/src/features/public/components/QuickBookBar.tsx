import { Link } from "react-router-dom";
import { Button } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";

const BAR = "inset-x-0 border-t bg-background/95 backdrop-blur-sm px-4 py-3 safe-area-inset-bottom page-lg:hidden";
const BUTTON = "w-full bg-primary hover:bg-primary-hover text-primary-foreground border-0 min-h-[44px] text-sm font-semibold";

/**
 * The public portfolio pages' booking button, kept on screen below page-lg (1100), where the page's own Book
 * button sits in a sidebar that stacks after the portfolio. One component for the artist and studio pages, so
 * the conversion control can't drift between two copies.
 *
 * It ends the page with an invisible, inert twin of itself in normal flow, so scrolled to the bottom the footer
 * sits above the bar rather than under it. The twin is the bar's own markup, so its height follows the bar's at
 * any text size, where a fixed padding (the artist page's old pb-20 on the content, above the footer) can't.
 *
 * While the cookie notice shows, the bar sits on top of it rather than over it (COOKIE-BAR-UNDER-BOOK-BAR, 21 Dec):
 * the notice publishes its measured height as --cookie-bar-h (CookieConsentBanner), the bar's `bottom` is that
 * height, and the twin adds it below itself so the page's end still scrolls clear of both. Before, the bar (z-[90])
 * covered the notice's last line, its Privacy Policy link and Got it on every phone, and a tap meant for Got it
 * opened booking. Once the notice is accepted the property is removed and both fall back to 0.
 */
export function QuickBookBar({ to, label }: { to: string; label: string }) {
  return (
    <>
      <div aria-hidden="true" inert className={cn(BAR, "invisible mb-[var(--cookie-bar-h,0px)]")} data-testid="quick-book-spacer">
        {/* The same Button, so the twin's height follows the bar's at any text size (Button sets its own height). */}
        <Button className={BUTTON} wrapLabel asChild tabIndex={-1}><span>{label}</span></Button>
      </div>
      <div className={cn(BAR, "fixed bottom-[var(--cookie-bar-h,0px)] z-[90]")} aria-label="Quick book bar">
        {/* wrapLabel (FU2): "Book with <a long first name>" wraps at 200% text instead of running off the screen. */}
        <Button className={BUTTON} wrapLabel asChild>
          <Link to={to}>{label}</Link>
        </Button>
      </div>
    </>
  );
}
