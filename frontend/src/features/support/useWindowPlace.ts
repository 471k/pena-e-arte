import { useEffect, useLayoutEffect, type RefObject } from "react";

/**
 * Keeps the window below the page's header, whatever stands above that header (the staging bar, a suspension notice):
 * writes the header's lower edge into `--help-top` on the window.
 */
export function useBelowHeader(box: RefObject<HTMLElement | null>): void {
  useLayoutEffect(() => {
    const element = box.current;
    if (!element) return;
    let frame: number = 0;
    const measure = (): void => {
      frame = 0;
      const edge: number = document.querySelector("header")?.getBoundingClientRect().bottom ?? 0;
      element.style.setProperty("--help-top", `${Math.max(0, Math.round(edge))}px`);
    };
    const schedule = (): void => { frame ||= requestAnimationFrame(measure); };
    measure();
    window.addEventListener("scroll", schedule, { passive: true });
    window.addEventListener("resize", schedule);
    return () => {
      cancelAnimationFrame(frame);
      window.removeEventListener("scroll", schedule);
      window.removeEventListener("resize", schedule);
    };
  });
}

/**
 * While the window is a sheet over the whole screen, the app behind it is `inert`: no focus, no taps, nothing for a screen
 * reader, and no trap needed. Turning a phone on its side only takes the attribute away, so what was typed stays.
 */
export function usePageWaits(waits: boolean): void {
  useEffect(() => {
    const app = document.getElementById("root");
    if (!waits || !app) return;
    app.inert = true;
    document.documentElement.classList.add("overflow-hidden");
    return () => {
      app.inert = false;
      document.documentElement.classList.remove("overflow-hidden");
    };
  }, [waits]);
}
