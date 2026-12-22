import { useMediaQuery } from "./useMediaQuery";

/**
 * True when the main pointer is a finger (a phone or a tablet), live: the same test index.css uses for 16px text boxes.
 * For behaviour that depends on there being an on-screen keyboard, never for layout, which follows the width.
 */
export function useCoarsePointer(): boolean {
  return useMediaQuery("(pointer: coarse)");
}
