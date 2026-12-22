import { useCallback, useSyncExternalStore } from "react";

/**
 * Light / dark choice (OWNER-DASHBOARD D6, 3.1). Remembered per browser under `tattooos.colorScheme`: "light" or "dark";
 * no value means Device (follow `prefers-color-scheme`). `apply` puts the choice on <html> as `data-color-scheme`, which
 * index.css reads: a dark set applies under the dark media query unless the attribute says light, or whenever it says
 * dark. The same attribute sets `color-scheme: dark` on <html> whenever the dark set applies (COLOR-SCHEME-NATIVE,
 * index.css), so scroll bars and the browser's own controls follow the choice too; frames that must stay light
 * (Google's sign-in button, the email preview) set `color-scheme: light` on themselves.
 * Values never change, only which set applies.
 */

export type ColorSchemeChoice = "device" | "light" | "dark";
export type EffectiveScheme = "light" | "dark";

export const COLOR_SCHEME_KEY = "tattooos.colorScheme";
const DARK_QUERY = "(prefers-color-scheme: dark)";

/** The stored choice; Device when nothing is stored, the value is unknown, or storage can't be read. */
export function read(): ColorSchemeChoice {
  try {
    const value = localStorage.getItem(COLOR_SCHEME_KEY);
    return value === "light" || value === "dark" ? value : "device";
  } catch {
    return "device";
  }
}

/** Remembers the choice (Device removes the key). Returns false when storage refused it. */
export function write(choice: ColorSchemeChoice): boolean {
  try {
    if (choice === "device") localStorage.removeItem(COLOR_SCHEME_KEY);
    else localStorage.setItem(COLOR_SCHEME_KEY, choice);
    return true;
  } catch {
    return false;
  }
}

/** Puts the choice on <html> as the attribute index.css reads (removed for Device). */
export function apply(choice: ColorSchemeChoice, root: HTMLElement = document.documentElement): void {
  if (choice === "device") root.removeAttribute("data-color-scheme");
  else root.setAttribute("data-color-scheme", choice);
}

function deviceIsDark(): boolean {
  return typeof window !== "undefined" && typeof window.matchMedia === "function" && window.matchMedia(DARK_QUERY).matches;
}

// One small store, so every component reading the choice (the menu, the logo) moves together when it changes.
const listeners = new Set<() => void>();
let current: ColorSchemeChoice | null = null;

function getChoice(): ColorSchemeChoice {
  if (current === null) current = read();
  return current;
}

function subscribeChoice(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** Sets, remembers and applies a choice, and tells every reader. */
export function setColorScheme(choice: ColorSchemeChoice): void {
  write(choice);
  apply(choice);
  current = choice;
  for (const l of listeners) l();
}

function subscribeDevice(listener: () => void): () => void {
  if (typeof window === "undefined" || typeof window.matchMedia !== "function") return () => {};
  const mql = window.matchMedia(DARK_QUERY);
  mql.addEventListener("change", listener);
  return () => mql.removeEventListener("change", listener);
}

/** The choice and what it means now: Device follows the device's setting, live. */
export function useColorScheme(): { choice: ColorSchemeChoice; effective: EffectiveScheme; setChoice: (c: ColorSchemeChoice) => void } {
  const choice = useSyncExternalStore(subscribeChoice, getChoice, () => "device" as const);
  const dark = useSyncExternalStore(subscribeDevice, deviceIsDark, () => false);
  const setChoice = useCallback((c: ColorSchemeChoice) => setColorScheme(c), []);
  const effective: EffectiveScheme = choice === "device" ? (dark ? "dark" : "light") : choice;
  return { choice, effective, setChoice };
}

/** For tests: forget the cached choice so the next read goes to storage. */
export function resetColorSchemeForTests(): void {
  current = null;
}
