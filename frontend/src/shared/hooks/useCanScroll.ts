import { useLayoutEffect, useState, type RefObject } from "react";

/**
 * Whether a box is too small for what is in it right now (a small window, large text). The keyboard scrolls only what has
 * the focus, so such a box needs a tab stop, and only then: a stop where nothing scrolls is one key press for nothing.
 */
export function useCanScroll(ref: RefObject<HTMLElement | null>): boolean {
  const [canScroll, setCanScroll] = useState<boolean>(false);
  useLayoutEffect(() => {
    const box = ref.current;
    if (!box) return;
    const measure = () => { setCanScroll(box.scrollHeight > box.clientHeight + 1); };
    measure();
    if (typeof ResizeObserver === "undefined") return;
    // Two things decide it: the window (the box) and the size of the text (what is in the box).
    const observer = new ResizeObserver(measure);
    observer.observe(box);
    for (const child of box.children) observer.observe(child);
    return () => observer.disconnect();
  }, [ref]);
  return canScroll;
}
