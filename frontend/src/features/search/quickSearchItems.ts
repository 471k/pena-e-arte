import { isNavGroup } from "@/shared/utils/navSections";
import type { NavSection } from "@/shared/types/navItem";
import { STAFF_BOOKING_PATH } from "@/features/appointments/staffBookingLink";

/** How many rows a group shows at most (the server caps its own groups at the same number). */
export const QUICK_SEARCH_MAX_PER_GROUP = 5;
export const QUICK_SEARCH_MIN_LENGTH = 2;
export const QUICK_SEARCH_MAX_LENGTH = 64;

export interface QuickSearchPage {
  label: string;
  href: string;
  /** The expandable group the link sits in ("Forms"), when it has one. */
  group?: string;
  /** Other words people type for it. */
  keywords?: readonly string[];
}

/** Pages a studio's team starts something on. They have buttons where they are needed, not a line in the menu. */
export const STUDIO_ACTION_PAGES: readonly QuickSearchPage[] = [
  { label: "New appointment", href: STAFF_BOOKING_PATH, group: "Schedule", keywords: ["book", "add appointment", "walk-in", "phone"] },
];

/**
 * The pages a role can open, read from the same sections its sidebar renders, so the quick search can never list
 * a page the menu doesn't have (or miss one it does).
 */
export function pagesOf(sections: NavSection[]): QuickSearchPage[] {
  const pages: QuickSearchPage[] = [];
  const seen = new Set<string>();
  for (const section of sections) {
    for (const entry of section.entries) {
      const links = isNavGroup(entry)
        ? entry.children.map((child) => ({ label: child.label, href: child.href, group: entry.label }))
        : [{ label: entry.label, href: entry.href }];
      for (const link of links) {
        if (seen.has(link.href)) continue;
        seen.add(link.href);
        pages.push(link);
      }
    }
  }
  return pages;
}

/** Pages whose name (or group) contains the text, or that go by another word; names that start with it come first. */
export function matchPages(pages: QuickSearchPage[], query: string): QuickSearchPage[] {
  const q = query.trim().toLowerCase();
  if (q.length < QUICK_SEARCH_MIN_LENGTH) return [];
  const starts: QuickSearchPage[] = [];
  const contains: QuickSearchPage[] = [];
  for (const page of pages) {
    const label = page.label.toLowerCase();
    if (label.startsWith(q)) starts.push(page);
    else if (label.includes(q) || page.group?.toLowerCase().includes(q) || page.keywords?.some((k) => k.startsWith(q))) contains.push(page);
  }
  return [...starts, ...contains].slice(0, QUICK_SEARCH_MAX_PER_GROUP);
}

export type QuickSearchGroupId = "clients" | "appointments" | "studios" | "pages" | "help";

export type QuickSearchAction =
  | { type: "navigate"; to: string }
  | { type: "help"; articleId: string }
  /** "See all": the list page at `to`, with the searched text in its own search box. */
  | { type: "list"; to: string }
  /** "See all": the help window, searching for the same text. */
  | { type: "help-search" };

export interface QuickSearchItem {
  /** Unique across groups; also the option's DOM id suffix. */
  key: string;
  primary: string;
  secondary?: string;
  /** An appointment's start (UTC instant), shown in the studio's zone before the secondary text. */
  when?: string;
  action: QuickSearchAction;
}

/** The last row of a group that has more matches than it shows: "See all 12 clients". */
export interface QuickSearchSeeAll extends QuickSearchItem {
  /** Every match, of which the group shows the first few. */
  total: number;
  /** What is counted, in the plural: "clients". */
  noun: string;
}

export interface QuickSearchGroup {
  id: QuickSearchGroupId;
  label: string;
  items: QuickSearchItem[];
  seeAll?: QuickSearchSeeAll | null;
}

/** The groups that have a full list to open, and what each one counts. Appointments and pages have none. */
const SEE_ALL_NOUNS: Partial<Record<QuickSearchGroupId, string>> = {
  clients: "clients",
  studios: "studios",
  help: "help articles",
};

/**
 * The "See all N" row for a group, or null when the group already shows everything: N is every match, so the
 * row exists only above {@link QUICK_SEARCH_MAX_PER_GROUP}. An unknown total (an API from before the count
 * existed) gives no row rather than a guessed number.
 */
export function seeAllRow(
  groupId: QuickSearchGroupId,
  total: number | undefined,
  action: QuickSearchAction,
): QuickSearchSeeAll | null {
  const noun = SEE_ALL_NOUNS[groupId];
  if (!noun || total === undefined || total <= QUICK_SEARCH_MAX_PER_GROUP) return null;
  return { key: `see-all-${groupId}`, primary: `See all ${total} ${noun}`, action, total, noun };
}

/** A group's rows in keyboard order: its results, then its "See all" row when it has one. */
export function rowsOf(group: QuickSearchGroup): QuickSearchItem[] {
  return group.seeAll ? [...group.items, group.seeAll] : group.items;
}

/** "Ctrl K" or, on Apple devices, "⌘K". */
export function quickSearchShortcut(): string {
  const platform = typeof navigator === "undefined" ? "" : navigator.platform;
  return /Mac|iPhone|iPad|iPod/.test(platform) ? "⌘K" : "Ctrl K";
}
