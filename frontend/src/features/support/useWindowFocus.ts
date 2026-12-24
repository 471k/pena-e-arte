import { useEffect, useRef, type RefObject } from "react";
import { openerOf } from "@/shared/components/ui/useReturnFocus";
import { isAssistantOpen, takeFocusRequest, useAssistantWindow } from "./assistantWindow";
import { HELP_BUTTON_ATTR } from "./helpLayout";

/** How long a menu or a dialog that opened the window may take to close. Theirs is a 150 ms animation. */
const HAND_OVER_MS = 600;

/** The question's box, or the search. */
const FIRST_FIELD = '[data-first-focus], input[type="search"]';

const isLost = (): boolean => !document.activeElement || document.activeElement === document.body;

/** The open article's title, or the window's own. */
function focusHeading(box: HTMLElement): void {
  (box.querySelector<HTMLElement>("[data-article-title]") ?? box.querySelector<HTMLElement>("h2") ?? box).focus();
}

/**
 * The keyboard's way in and out of the help window.
 * - Opening moves the focus in. A menu or a dialog that opened the window may give it back to its own button while it
 *   closes, so for a moment it is fetched again, and that button is where it returns to later.
 * - When the focused thing goes (an article was picked, a request was sent), the focus goes to the new heading.
 * - Closing gives it back to where it was, or to the round button when that is gone.
 *
 * @param isSheet On a phone the window itself takes the focus, not its first field, so the keyboard doesn't cover the half of it.
 * @param isReady False while it isn't known yet what the window shows. The first field takes the focus when it comes.
 */
export function useWindowFocus(box: RefObject<HTMLElement | null>, isSheet: boolean, isReady: boolean): void {
  const { focusRequest } = useAssistantWindow();
  const cameFrom = useRef<HTMLElement | null>(null);

  useEffect(() => {
    const element = box.current;
    if (!element || !takeFocusRequest()) return;
    const enter = (): void => {
      if (!element.contains(document.activeElement)) cameFrom.current = openerOf(document.activeElement) ?? cameFrom.current;
      (isSheet ? element : element.querySelector<HTMLElement>(FIRST_FIELD) ?? element).focus();
    };
    enter();

    const fetchBack = (e: FocusEvent): void => {
      if (e.target instanceof Node && !element.contains(e.target)) enter();
    };
    const stop = (): void => {
      clearTimeout(timer);
      document.removeEventListener("focusin", fetchBack);
      document.removeEventListener("pointerdown", stop, true);
      document.removeEventListener("keydown", stop, true);
    };
    const timer = setTimeout(stop, HAND_OVER_MS);
    document.addEventListener("focusin", fetchBack);
    // The person has moved on: from here the focus is theirs.
    document.addEventListener("pointerdown", stop, true);
    document.addEventListener("keydown", stop, true);
    return stop;
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once for each request; turning the phone is none
  }, [focusRequest]);

  useEffect(() => {
    const element = box.current;
    if (isReady && !isSheet && element && document.activeElement === element) element.querySelector<HTMLElement>(FIRST_FIELD)?.focus();
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once, when it is known; turning the phone is no reason
  }, [isReady]);

  useEffect(() => {
    const element = box.current;
    if (!element) return;
    let isInside: boolean = element.contains(document.activeElement);
    const follow = (e: FocusEvent): void => { isInside = e.target instanceof Node && element.contains(e.target); };
    const leave = (e: PointerEvent): void => { if (e.target instanceof Node && !element.contains(e.target)) isInside = false; };
    const changes = new MutationObserver(() => { if (isInside && isLost()) focusHeading(element); });
    document.addEventListener("focusin", follow);
    document.addEventListener("pointerdown", leave, true);
    changes.observe(element, { childList: true, subtree: true });
    return () => {
      changes.disconnect();
      document.removeEventListener("focusin", follow);
      document.removeEventListener("pointerdown", leave, true);
      // Gone with the page, not closed: the next page has its own.
      if (isAssistantOpen() || !isLost()) return;
      const back = cameFrom.current;
      if (back?.isConnected) back.focus();
      if (isLost()) document.querySelector<HTMLElement>(`[${HELP_BUTTON_ATTR}]`)?.focus();
    };
  }, [box]);
}
