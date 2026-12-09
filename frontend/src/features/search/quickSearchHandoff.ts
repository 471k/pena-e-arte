// The quick search's "See all N" row opens a list page with the searched text already in that page's search box.
//
// The text never goes in the URL and never into browser storage: on a clients list it is a person's name, an
// email or a phone number (the C08 rule; conventions.md, "no list URLs in browser storage"). It is kept here, in
// memory, and the navigation carries only an opaque ticket in the router's state. A page reload therefore opens
// the plain, unfiltered list: the same thing the admin studio list's own search box has always done.

let pending: { ticket: string; list: string; text: string } | null = null;
let issued = 0;

/** What the navigation to the list carries: a ticket, never the text. */
export interface SearchHandoffState {
  searchHandoff: string;
}

/** A search text handed to a list page. `ticket` changes with every handover, so it can key a remount. */
export interface SearchHandoff {
  ticket: string;
  text: string;
}

/** Keeps `text` for the list at `list` (its path) and returns the router state to navigate there with. */
export function handOverSearch(list: string, text: string): SearchHandoffState {
  issued += 1;
  pending = { ticket: `search-${issued}`, list, text };
  return { searchHandoff: pending.ticket };
}

/**
 * The text handed to the list at `list` by the navigation whose router state is `state`, or null: no handover,
 * one meant for another list, an older one, or a ticket from before a reload. A plain read, safe during render;
 * going back to the list finds the same text again.
 */
export function readSearchHandoff(list: string, state: unknown): SearchHandoff | null {
  if (pending === null || pending.list !== list) return null;
  if (typeof state !== "object" || state === null) return null;
  const ticket = (state as Partial<SearchHandoffState>).searchHandoff;
  return ticket === pending.ticket ? { ticket: pending.ticket, text: pending.text } : null;
}

/** Test-only: forget the handed-over text between tests. */
export function resetSearchHandoff(): void {
  pending = null;
}
