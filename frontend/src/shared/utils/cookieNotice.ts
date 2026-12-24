import { useSyncExternalStore } from "react";

export const COOKIE_NOTICE_KEY = "cookie-consent";
/** Fired on `window` when the notice is accepted in this tab. */
export const COOKIE_NOTICE_ACCEPTED_EVENT = "tattooos:cookie-notice-accepted";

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
