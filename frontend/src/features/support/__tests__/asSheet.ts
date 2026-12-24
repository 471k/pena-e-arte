import { vi, type MockInstance } from "vitest";
import { HELP_SHEET_QUERY } from "../helpLayout";

/** Whether the help window covers the screen (a phone) or stands beside the page. Undo it with `mockRestore()`. */
export function asSheet(isSheet: boolean): MockInstance<typeof window.matchMedia> {
  // jsdom has no matchMedia: there has to be something to spy on.
  if (typeof window.matchMedia !== "function") window.matchMedia = (() => undefined) as unknown as typeof window.matchMedia;
  return vi.spyOn(window, "matchMedia").mockImplementation((query: string) => ({
    matches: query === HELP_SHEET_QUERY && isSheet,
    media: query,
    onchange: null,
    addEventListener: () => undefined,
    removeEventListener: () => undefined,
    addListener: () => undefined,
    removeListener: () => undefined,
    dispatchEvent: () => false,
  }));
}
