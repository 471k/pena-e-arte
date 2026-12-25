import { useSyncExternalStore } from "react";

export const COOKIE_NOTICE_KEY = "cookie-consent";
/** Fired on `window` when the notice is accepted in this tab. */
export const COOKIE_NOTICE_ACCEPTED_EVENT = "tattooos:cookie-notice-accepted";
/** The notice's measured height while it shows. The layouts' content pads by it, and the bars fixed to the bottom (the
 *  public pages' QuickBookBar, the plan editor's mobile actions) sit on top of the notice by it. */
export const COOKIE_BAR_HEIGHT_VAR = "--cookie-bar-h";

export function acceptCookieNotice(): void {
  try {
    localStorage.setItem(COOKIE_NOTICE_KEY, "accepted");
  } catch {
    // The storage is blocked: the notice comes back on the next visit.
  }
  window.dispatchEvent(new Event(COOKIE_NOTICE_ACCEPTED_EVENT));
}

/** Whether the cookie notice was accepted. "No" when the browser's storage is blocked: then nothing may be kept either. */
export function hasAcceptedCookieNotice(): boolean {
  try {
    return localStorage.getItem(COOKIE_NOTICE_KEY) === "accepted";
  } catch {
    return false;
  }
}

function subscribe(listener: () => void): () => void {
  window.addEventListener(COOKIE_NOTICE_ACCEPTED_EVENT, listener);
  window.addEventListener("storage", listener); // accepted in another tab
  return () => {
    window.removeEventListener(COOKIE_NOTICE_ACCEPTED_EVENT, listener);
    window.removeEventListener("storage", listener);
  };
}

export function useCookieNoticeAccepted(): boolean {
  return useSyncExternalStore(subscribe, hasAcceptedCookieNotice, () => false);
}
