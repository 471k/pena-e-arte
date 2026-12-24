import { useRef, useState } from "react";
import { Cookie } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { usePublishedHeight } from "@/shared/hooks/usePublishedHeight";
import { COOKIE_NOTICE_ACCEPTED_EVENT, COOKIE_NOTICE_KEY } from "@/shared/utils/cookieNotice";

/** Whether to leave the bar away. What may only happen after a yes asks hasAcceptedCookieNotice (cookieNotice.ts) instead. */
function hasConsented(): boolean {
  try {
    return localStorage.getItem(COOKIE_NOTICE_KEY) === "accepted";
  } catch {
    return true; // localStorage unavailable — don't block rendering on a banner we can't persist
  }
}

/** The bar's measured height while it shows. The signed-in layouts' content areas pad by it, and the bars fixed to
 *  the bottom (the public pages' QuickBookBar, the plan editor's mobile actions) sit on top of the notice by it. */
export const COOKIE_BAR_HEIGHT_VAR = "--cookie-bar-h";

export function CookieConsentBanner() {
  const [visible, setVisible] = useState(() => !hasConsented());
  const barRef = useRef<HTMLDivElement>(null);

  // OWNER-DASHBOARD 2.9: while the bar shows it publishes its height as --cookie-bar-h on <html>, and each signed-in
  // layout's content area pads its bottom by it (MAIN_CONTENT_ID), so the end of every page scrolls clear of the bar.
  // The padding sits inside the layout's flex-1 area, not on <body>: a short page stays short (no scrollbar), and only
  // content that reaches the bar's height gets pushed.
  usePublishedHeight(barRef, COOKIE_BAR_HEIGHT_VAR, visible);

  function accept() {
    try {
      localStorage.setItem(COOKIE_NOTICE_KEY, "accepted");
    } catch {
      // ignore — banner will simply reappear next visit
    }
    setVisible(false);
    window.dispatchEvent(new Event(COOKIE_NOTICE_ACCEPTED_EVENT));
  }

  if (!visible) return null;

  return (
    <div
      ref={barRef}
      role="region"
      aria-label="Cookie consent"
      // A stable hook for index.css: on the ink pages (Home, Discover) the banner takes the ink palette, and in the
      // signed-in shell After Hours' (OWNER-DASHBOARD D3). main.tsx renders it beside the router, outside every page's
      // theme wrapper, so it can't inherit one.
      data-cookie-banner=""
      className="fixed bottom-0 inset-x-0 z-50 border-t bg-background/95 backdrop-blur px-4 py-3
                 flex flex-col sm:flex-row items-start sm:items-center justify-between gap-3"
    >
      <div className="flex items-start gap-2 max-w-2xl">
        <Cookie className="h-4 w-4 shrink-0 mt-0.5 text-muted-foreground" />
        <p className="text-xs text-muted-foreground">
          We use essential cookies to keep you signed in and remember your preferences.
          By continuing to use TattooOS, you agree to this. See our{" "}
          {/* Plain anchor (not react-router <Link>) so this banner renders correctly even
              when mounted outside a Router context, as its unit test does. */}
          <a
            href="/privacy"
            className="underline underline-offset-2 hover:text-foreground"
          >
            Privacy Policy
          </a>{" "}
          for details.
          {/* NOTE: TattooOS currently sets NO non-essential (analytics/marketing) cookies,
              so an accept-all banner is accurate today. If any analytics or marketing cookie
              is ever added, this banner MUST gain a real category-level opt-in (essential vs.
              analytics vs. marketing) at that point — do not add categories before then. */}
        </p>
      </div>
      {/* A quiet button (D3): the bar is a notice, not the page's main action. Words unchanged. */}
      <Button size="sm" variant="outline" onClick={accept} className="shrink-0 self-end sm:self-auto">
        Got it
      </Button>
    </div>
  );
}
