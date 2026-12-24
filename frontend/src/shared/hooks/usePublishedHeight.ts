import { useLayoutEffect, type RefObject } from "react";

/** The height of a page's own bar at the bottom of the window (Book, the plan editor's Save). The help button stands on it. */
export const PAGE_BAR_HEIGHT_VAR = "--page-bar-h";

/**
 * While `shown`, keeps an element's height in a CSS variable on <html>, so that other parts of the page can leave room for
 * it, and removes the variable afterwards. Measured, because text wraps on a phone or at 200% text.
 */
export function usePublishedHeight(ref: RefObject<HTMLElement | null>, variable: `--${string}`, shown: boolean) {
  useLayoutEffect(() => {
    const element = ref.current;
    if (!shown || !element) return;
    const root = document.documentElement;
    const apply = () => { root.style.setProperty(variable, `${element.offsetHeight}px`); };
    apply();
    const observer = typeof ResizeObserver === "undefined" ? null : new ResizeObserver(apply);
    observer?.observe(element);
    return () => {
      observer?.disconnect();
      root.style.removeProperty(variable);
    };
  }, [ref, variable, shown]);
}
