import type { Page } from "@playwright/test";

/** The traffic beacon (useTrafficBeacon.ts): one per page load, `public-write`, 30 a minute per IP. Running the live
 *  suite on both hosts back to back can hit that limit; its 429 is the only console error this collector ignores. */
export const BEACON_PATH: string = "/api/v1/public/traffic/beacon";

const FAILED_RESOURCE: string = "Failed to load resource";
/** Chrome's wording for the status in that line ("…the server responded with a status of 429 ()"). Checked as well as
 *  the response, never instead of it, so a beacon's 500 line can't be taken out by a later 429 for the same URL. */
const STATUS_429: string = "status of 429";

function pathOf(url: string): string {
  try {
    return new URL(url).pathname;
  } catch {
    return "";
  }
}

/**
 * Console errors and uncaught page errors while the page is open, except a 429 from the beacon (INK-FOLLOWUPS F3).
 * The exception is matched on the response, not the message: the console line must be the browser's "Failed to load
 * resource" line, its resource URL must be the beacon, and the page must have had a 429 response for that URL. Any
 * other status from the beacon (500 included), any other URL's 429, and every page error still count.
 *
 * Chrome's console line and Playwright's response event can arrive in either order, so a beacon line waits in
 * `pendingBeaconLines` until its response decides it: a 429 takes it back out of the list, anything else leaves it in.
 * The returned array is the one the test reads, so it is always settled by the time the test's assertion runs.
 */
export function collectErrors(page: Page): string[] {
  const errors: string[] = [];
  const rateLimitedBeacons: Set<string> = new Set<string>();
  const pendingBeaconLines: Map<string, string[]> = new Map<string, string[]>();

  page.on("response", (response) => {
    if (response.status() !== 429 || pathOf(response.url()) !== BEACON_PATH) return;
    rateLimitedBeacons.add(response.url());
    // A line that arrived first is taken back out now that its response is known to be a 429.
    for (const line of (pendingBeaconLines.get(response.url()) ?? []).filter((l) => l.includes(STATUS_429))) {
      const at: number = errors.indexOf(line);
      if (at !== -1) errors.splice(at, 1);
    }
    pendingBeaconLines.set(response.url(), (pendingBeaconLines.get(response.url()) ?? []).filter((l) => !l.includes(STATUS_429)));
  });

  page.on("console", (msg) => {
    if (msg.type() !== "error") return;
    const line: string = `console: ${msg.text()}`;
    const source: string = msg.location().url;
    const isBeaconLine: boolean = msg.text().startsWith(FAILED_RESOURCE) && pathOf(source) === BEACON_PATH;
    if (isBeaconLine && msg.text().includes(STATUS_429) && rateLimitedBeacons.has(source)) return;
    errors.push(line);
    if (isBeaconLine) pendingBeaconLines.set(source, [...(pendingBeaconLines.get(source) ?? []), line]);
  });

  page.on("pageerror", (e) => errors.push(`pageerror: ${e.message}`));
  return errors;
}
