/** On a control an article's `targets` name: "Show me" outlines it. */
export const TARGET_ATTR = "data-support-target";
const SHOWN_ATTR = "data-support-shown";
export const SHOWN_FOR_MS = 6_000;
/** How long the page may take to appear, its own code and data included. */
const WAIT_MS = 8_000;
const LOOK_EVERY_MS = 150;

let stop: () => void = () => undefined;

/**
 * Outlines a control of the page for a moment, once it is there. When it never comes nothing happens: the answer's own
 * words say where to look.
 *
 * @param isCovered Whether the help window lies over it.
 * @param uncover Takes the window away. The chat is still there when it opens again.
 */
export function showOnPage(target: string, isCovered: (control: DOMRect) => boolean, uncover: () => void): void {
  stop();
  const started: number = Date.now();
  let shown: Element | null = null;
  let hide: ReturnType<typeof setTimeout> | undefined;

  const look = setInterval(() => {
    // Still there: nothing to do. An empty list swaps its header's button for one in the middle once it has loaded.
    if (shown?.isConnected) return;
    const control = Array.from(document.querySelectorAll(`[${TARGET_ATTR}="${CSS.escape(target)}"]`))
      .find((element) => element.getClientRects().length > 0);
    if (!control) {
      if (Date.now() - started > WAIT_MS) clearInterval(look);
      return;
    }
    shown = control;
    control.setAttribute(SHOWN_ATTR, "");
    const calm: boolean = window.matchMedia("(prefers-reduced-motion: reduce)").matches;
    // At once, so the check below measures where it will be.
    control.scrollIntoView({ block: "center", behavior: "instant" });
    if (!calm) control.animate?.([{ outlineOffset: "16px" }, { outlineOffset: "4px" }], { duration: 300, easing: "ease-out" });
    if (isCovered(control.getBoundingClientRect())) uncover();
    clearTimeout(hide);
    hide = setTimeout(stop, SHOWN_FOR_MS);
  }, LOOK_EVERY_MS);

  stop = () => {
    clearInterval(look);
    clearTimeout(hide);
    shown?.removeAttribute(SHOWN_ATTR);
  };
}

/** Test-only: ends the looking and the outline, which would otherwise go on after the last test and its document. */
export function stopShowingForTests(): void {
  stop();
}
