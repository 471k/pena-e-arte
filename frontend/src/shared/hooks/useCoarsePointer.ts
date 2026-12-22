import { useSyncExternalStore } from "react";

const COARSE = "(pointer: coarse)";

function subscribe(listener: () => void): () => void {
  if (typeof window.matchMedia !== "function") return () => {};
  const query = window.matchMedia(COARSE);
  query.addEventListener("change", listener);
  return () => query.removeEventListener("change", listener);
}

const isCoarse = (): boolean => typeof window.matchMedia === "function" && window.matchMedia(COARSE).matches;

/**
 * True when the main pointer is a finger (a phone or a tablet), live: the same test index.css uses for 16px text boxes.
 * For behaviour that depends on there being an on-screen keyboard, never for layout, which follows the width.
 */
export function useCoarsePointer(): boolean {
  return useSyncExternalStore(subscribe, isCoarse, () => false);
}
