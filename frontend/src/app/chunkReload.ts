// PAGES-ON-DEMAND (20 Dec 2026). A deploy replaces the hashed files under /assets/ (nginx answers 404 for the old ones),
// so a tab opened before it can't fetch the next page's code. Vite then fires `vite:preloadError`, and main.tsx hands it
// to reloadForNewBuild: one fresh load fetches the new build. The browser keeps a failed module failed, so importing it
// again would not help.

const RELOADED_AT_KEY = "tattooos:chunk-reload";
/** A second failure this soon after a reload isn't cured by another one: the page's error screen shows instead. */
const ONCE_PER_MS = 60_000;

let prefetching: number = 0;
let reloading: boolean = false;

/** Whether a fresh load is already on its way, so nothing needs to say that a page couldn't load. */
export function isReloading(): boolean {
  return reloading;
}

/**
 * Loads the app afresh, at most once a minute per tab.
 * `pendingPath`: the page that was being opened. The router hasn't moved the address yet, so a plain reload would bring
 * the visitor back to the page they were leaving.
 */
export function reloadForNewBuild(pendingPath: string | null): void {
  // A page fetched ahead of time is nobody's click; offline, a reload would only lose the page that is open.
  if (reloading || prefetching > 0 || !navigator.onLine) return;
  try {
    if (Date.now() - Number(sessionStorage.getItem(RELOADED_AT_KEY) ?? 0) < ONCE_PER_MS) return;
    sessionStorage.setItem(RELOADED_AT_KEY, String(Date.now()));
  } catch {
    return; // No storage, no guard against a loop: leave it to the error screen's button.
  }
  reloading = true;
  const here: string = window.location.pathname + window.location.search;
  if (pendingPath !== null && pendingPath.split("#")[0] !== here) window.location.assign(pendingPath);
  else window.location.reload();
}

/** Fetches a page's code before it is asked for. Nothing depends on it, so a failure is ignored. */
export function prefetchPage(load: () => Promise<unknown>): void {
  prefetching += 1;
  void load().catch(() => undefined).finally(() => { prefetching -= 1; });
}
