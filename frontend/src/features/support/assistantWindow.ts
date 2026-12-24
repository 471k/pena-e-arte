import { useSyncExternalStore } from "react";

/**
 * What the help window shows (SUPPORT-ASSISTANT 16.1). Kept here and not in a component, because the window stays open
 * while the person moves on: the signed-in pages, the booking page and the public pages each mount their own AssistantHost.
 * It is gone with the tab: nothing is stored.
 */
export interface AssistantWindowState {
  open: boolean;
  /** "home" is the chat when the assistant is on, and the articles when it isn't. "person" is the requests a person has,
   *  or the form when they have none; "new-request" is always the form, for whoever comes from the chat. */
  view: "home" | "articles" | "person" | "new-request";
  /** The article that is open. */
  articleId: string | null;
  query: string;
  /** Counts up whenever something asks for the window, so it takes the focus once for each time. */
  focusRequest: number;
}

type Place = Partial<Pick<AssistantWindowState, "view" | "articleId" | "query">>;

const HOME = { view: "home", articleId: null, query: "" } as const satisfies Place;

let state: AssistantWindowState = { open: false, focusRequest: 0, ...HOME };
let answeredFocusRequest: number = 0;
/** Searches the log has already seen, or must never see, until the window closes. */
const notedSearches: Set<string> = new Set();
const listeners: Set<() => void> = new Set();
let hosts: number = 0;

function publish(next: AssistantWindowState): void {
  state = next;
  listeners.forEach((listener) => listener());
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

export function useAssistantWindow(): AssistantWindowState {
  return useSyncExternalStore(subscribe, () => state, () => state);
}

export const isAssistantOpen = (): boolean => state.open;

/** Opens the window, at a given place or where it was. */
export function openAssistant(place?: Place): void {
  publish({ ...state, ...(place ? { ...HOME, ...place } : {}), open: true, focusRequest: state.focusRequest + 1 });
}

/**
 * Opens the window on its search, with a text from somewhere else. That text was typed into the staff search, where most
 * of what is typed is a client's name, an email or a phone number: it is searched here but never sent to the search log.
 */
export function openAssistantSearch(text: string): void {
  noteSearch(text);
  openAssistant({ view: "articles", query: text });
}

/** Moves within the window. */
export function showInAssistant(place: Place): void {
  publish({ ...state, ...place });
}

export function closeAssistant(): void {
  notedSearches.clear();
  publish({ ...state, ...HOME, open: false });
}

/** Whether this search is new since the window opened. From now on it isn't. */
export function noteSearch(query: string): boolean {
  const key: string = query.trim().toLowerCase();
  if (notedSearches.has(key)) return false;
  notedSearches.add(key);
  return true;
}

/** True once for each time something asked for the window, so a page change never takes the focus from the page. */
export function takeFocusRequest(): boolean {
  if (state.focusRequest === answeredFocusRequest) return false;
  answeredFocusRequest = state.focusRequest;
  return true;
}

/**
 * Called by each AssistantHost while it is on the page. A page without one (sign-in, a payment) closes the window, so it
 * doesn't open by itself on the page after that. Between two pages that both have one, the last goes and the next comes in
 * the same commit.
 */
export function registerAssistantHost(): () => void {
  hosts += 1;
  return () => {
    hosts -= 1;
    queueMicrotask(() => { if (hosts === 0 && state.open) closeAssistant(); });
  };
}
