import { useSyncExternalStore } from "react";

// "Cookie settings" in the footer opens the cookie notice again. The two sit in different React trees (main.tsx), so they
// meet here.

const listeners = new Set<() => void>();
/** What opened it, so the focus can go back. Null while it is closed. */
let opener: HTMLElement | null = null;

function set(next: HTMLElement | null): void {
  opener = next;
  listeners.forEach((listener) => listener());
}

export function openCookieSettings(from: HTMLElement): void {
  set(from);
}

/** Closes it, and gives the focus back to what opened it if that is still on the page. */
export function closeCookieSettings(): void {
  const from = opener;
  if (!from) return;
  set(null);
  if (from.isConnected) from.focus();
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => { listeners.delete(listener); };
}

/** The element that opened the settings, or null while they are closed. */
export function useCookieSettingsOpener(): HTMLElement | null {
  return useSyncExternalStore(subscribe, () => opener, () => null);
}
