import { useEffect, useRef, useState, type KeyboardEvent, type ReactElement } from "react";
import { Cookie } from "lucide-react";
import { saveAdChoice, useAdChoice, type AdChoice } from "@/shared/ads/adConsent";
import { adPixelId } from "@/shared/ads/adPixelId";
import { closeCookieSettings, useCookieSettingsOpener } from "@/shared/ads/cookieSettings";
import { Button } from "@/shared/components/ui/button";
import { useCanScroll } from "@/shared/hooks/useCanScroll";
import { usePublishedHeight } from "@/shared/hooks/usePublishedHeight";
import { acceptCookieNotice, COOKIE_BAR_HEIGHT_VAR, COOKIE_NOTICE_KEY } from "@/shared/utils/cookieNotice";

/** Whether to leave the bar away. What may only happen after a yes asks hasAcceptedCookieNotice (cookieNotice.ts) instead. */
function hasConsented(): boolean {
  try {
    return localStorage.getItem(COOKIE_NOTICE_KEY) === "accepted";
  } catch {
    return true; // localStorage unavailable — don't block rendering on a banner we can't persist
  }
}

/**
 * With Meta's pixel, the real choice between essential and ad cookies (AdCookieNotice). Without it, or on a studio's own
 * website (/embed, where our ads are no business of the visitor), the plain notice: then we set essential cookies only.
 */
export function CookieConsentBanner(): ReactElement {
  // Read once is enough: the embed page never leads anywhere inside the app.
  const isEmbed: boolean = /^\/embed(\/|$)/i.test(window.location.pathname);
  return adPixelId() && !isEmbed ? <AdCookieNotice /> : <EssentialCookieNotice />;
}

function EssentialCookieNotice(): ReactElement | null {
  const [visible, setVisible] = useState(() => !hasConsented());
  const barRef = useRef<HTMLDivElement>(null);
  const textRef = useRef<HTMLDivElement>(null);
  const canScroll: boolean = useCanScroll(textRef);

  // OWNER-DASHBOARD 2.9: while the bar shows it publishes its height as --cookie-bar-h on <html>, and each signed-in
  // layout's content area pads its bottom by it (MAIN_CONTENT_ID), so the end of every page scrolls clear of the bar.
  // The padding sits inside the layout's flex-1 area, not on <body>: a short page stays short (no scrollbar), and only
  // content that reaches the bar's height gets pushed.
  usePublishedHeight(barRef, COOKIE_BAR_HEIGHT_VAR, visible);

  function accept() {
    acceptCookieNotice();
    setVisible(false);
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
      // Never more than half the window (COOKIE-NOTICE-200: it was 82% of a small phone with text at 200%). Then the words
      // scroll in their own box, and the button stays outside it, always in view. In a very low window (a phone on its side)
      // half isn't enough for two lines and the button, 6.5rem, so there it takes those.
      className="fixed bottom-0 inset-x-0 z-50 max-h-[max(50dvh,calc(6.5rem+1px))] border-t bg-background/95 backdrop-blur px-4 py-3
                 flex flex-col sm:flex-row items-start sm:items-center justify-between gap-3"
    >
      <div
        ref={textRef}
        {...(canScroll ? { tabIndex: 0, role: "group", "aria-label": "About cookies" } : {})}
        className="flex min-h-0 max-h-[calc(max(50dvh,6.5rem+1px)-1.5rem-1px)] items-start gap-2 max-w-2xl overflow-y-auto rounded-sm focus:outline-hidden
                   focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring"
      >
        <Cookie className="h-4 w-4 shrink-0 mt-0.5 text-muted-foreground max-[359px]:hidden" />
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
          {/* Accurate because this notice shows only where the site sets no other cookies. Where it has Meta's,
              AdCookieNotice asks: that is the real opt-in this comment used to call for (META-PIXEL). */}
        </p>
      </div>
      {/* A quiet button (D3): the bar is a notice, not the page's main action. Words unchanged. */}
      <Button size="sm" variant="outline" onClick={accept} className="shrink-0 self-end sm:self-auto">
        Got it
      </Button>
    </div>
  );
}

/**
 * The cookie notice where the site has Meta's pixel (META-PIXEL): a real choice, asked until it is answered and again after
 * 180 days. The words are Legal's (24 Dec 2026), one for one. Both answers look the same and there is no ✕, because closing
 * it without an answer would be a third, unclear one. "Cookie settings" in the footer opens it again.
 */
function AdCookieNotice(): ReactElement | null {
  const choice = useAdChoice();
  const opener = useCookieSettingsOpener();
  const bar = useRef<HTMLDivElement>(null);
  const isShown: boolean = choice === null || opener !== null;
  usePublishedHeight(bar, COOKIE_BAR_HEIGHT_VAR, isShown);

  // Acceptable useEffect: focus, not data. Only when someone asked for it; on a first visit the page keeps the focus.
  useEffect(() => {
    if (opener) bar.current?.focus();
  }, [opener]);

  if (!isShown) return null;

  function choose(next: AdChoice): void {
    saveAdChoice(next);
    acceptCookieNotice(); // either answer accepts the essential cookies, which the help window's chat waits for
    closeCookieSettings();
  }

  function handleKeyDown(event: KeyboardEvent): void {
    if (event.key === "Escape") closeCookieSettings();
  }

  return (
    <div
      ref={bar}
      role="region"
      aria-label="Cookie consent"
      data-cookie-banner="" // index.css gives it the page's palette by this
      tabIndex={-1}
      onKeyDown={handleKeyDown}
      className="fixed bottom-0 inset-x-0 z-50 max-h-[85dvh] overflow-y-auto border-t bg-background/95 backdrop-blur px-4 py-3
                 flex flex-col gap-3 focus:outline-hidden focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring
                 md:flex-row md:items-center md:justify-between md:gap-6"
    >
      <div className="flex items-start gap-2 max-w-3xl text-xs text-muted-foreground">
        <Cookie className="h-4 w-4 shrink-0 mt-0.5" aria-hidden="true" />
        <div className="min-w-0 space-y-1">
          <p>
            We use essential cookies to keep you signed in and remember your preferences. If you agree, we also use Meta’s
            cookies to see whether our ads bring studios here. See our{" "}
            {/* A plain link: the notice stands outside the router. */}
            <a href="/privacy" className="underline underline-offset-2 hover:text-foreground">Privacy Policy</a>.
          </p>
          {opener && <p className="font-medium text-foreground">Ad cookies are {choice === "allow" ? "allowed" : "off"} now.</p>}
        </div>
      </div>
      {/* A grid, so both are the same size also where one label needs two lines (M7). */}
      <div className="grid auto-rows-fr grid-cols-[repeat(auto-fit,minmax(min(10rem,100%),1fr))] gap-2 md:shrink-0 md:grid-cols-2">
        {([["allow", "Allow ad cookies"], ["essential", "Essential only"]] as const).map(([answer, label]) => (
          <Button key={answer} variant="outline" wrapLabel className="h-full min-h-11" onClick={() => choose(answer)}>
            {label}
          </Button>
        ))}
      </div>
    </div>
  );
}
