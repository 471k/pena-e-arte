import { useSyncExternalStore } from "react";

export type AdChoice = "allow" | "essential";

const COOKIE = "tattooos_ad_cookies";
const MAX_AGE_SECONDS = 180 * 24 * 60 * 60;
const SITE = "tattooos.co";

const listeners = new Set<() => void>();
/** The last answer couldn't be stored: it counts as "essential" until this page is loaded again. */
let couldNotStore = false;

/** The site's own domain, or null on any other host (a developer's machine, a test). */
export function siteDomain(host: string): string | null {
  return host === SITE || host.endsWith(`.${SITE}`) ? SITE : null;
}

/** What the cookie says. Anything but the two answers is no answer. */
export function readAdChoice(): AdChoice | null {
  try {
    const value = document.cookie.split("; ").find((c) => c.startsWith(`${COOKIE}=`))?.slice(COOKIE.length + 1);
    return value === "allow" || value === "essential" ? value : null;
  } catch {
    return null;
  }
}

/** The answer that counts now. Null: this visitor hasn't answered, which counts as no. */
export function adChoice(): AdChoice | null {
  return couldNotStore ? "essential" : readAdChoice();
}

/**
 * Keeps the answer for 180 days, a no as long as a yes. A cookie for the whole domain and not local storage: the site runs
 * on tattooos.co and app.tattooos.co, which don't share local storage, while Meta's own cookies cover both. Someone who
 * withdraws on one address must not stay "allowed" on the other.
 */
export function saveAdChoice(choice: AdChoice): void {
  try {
    const domain = siteDomain(window.location.hostname);
    document.cookie = [
      `${COOKIE}=${choice}`, "Path=/", `Max-Age=${MAX_AGE_SECONDS}`, "SameSite=Lax",
      ...(window.location.protocol === "https:" ? ["Secure"] : []),
      ...(domain ? [`Domain=${domain}`] : []),
    ].join("; ");
  } catch {
    // Read back below: what isn't there wasn't stored.
  }
  couldNotStore = readAdChoice() !== choice;
  listeners.forEach((listener) => listener());
}

/** Tells `listener` about an answer given here, and to look again when the visitor comes back to this window: the answer
 *  may have changed in another tab or on the other address. */
export function subscribeToAdChoice(listener: () => void): () => void {
  listeners.add(listener);
  window.addEventListener("focus", listener);
  return () => {
    listeners.delete(listener);
    window.removeEventListener("focus", listener);
  };
}

export function useAdChoice(): AdChoice | null {
  return useSyncExternalStore(subscribeToAdChoice, adChoice, () => null);
}
