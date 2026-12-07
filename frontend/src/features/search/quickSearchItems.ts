import { isNavGroup } from "@/shared/utils/navSections";
import type { NavSection } from "@/shared/types/navItem";

/** How many rows a group shows at most (the server caps its own groups at the same number). */
export const QUICK_SEARCH_MAX_PER_GROUP = 5;
export const QUICK_SEARCH_MIN_LENGTH = 2;
export const QUICK_SEARCH_MAX_LENGTH = 64;

export interface QuickSearchPage {
  label: string;
  href: string;
  /** The expandable group the link sits in ("Forms"), when it has one. */
  group?: string;
}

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

/** Pages whose name (or group) contains the text; names that start with it come first. */
export function matchPages(pages: QuickSearchPage[], query: string): QuickSearchPage[] {
  const q = query.trim().toLowerCase();
  if (q.length < QUICK_SEARCH_MIN_LENGTH) return [];
  const starts: QuickSearchPage[] = [];
  const contains: QuickSearchPage[] = [];
  for (const page of pages) {
    const label = page.label.toLowerCase();
    if (label.startsWith(q)) starts.push(page);
    else if (label.includes(q) || page.group?.toLowerCase().includes(q)) contains.push(page);
  }
  return [...starts, ...contains].slice(0, QUICK_SEARCH_MAX_PER_GROUP);
}

export type QuickSearchGroupId = "clients" | "appointments" | "studios" | "pages" | "help";

export interface QuickSearchItem {
  /** Unique across groups; also the option's DOM id suffix. */
  key: string;
  primary: string;
  secondary?: string;
  /** An appointment's start (UTC instant), shown in the studio's zone before the secondary text. */
  when?: string;
  action: { type: "navigate"; to: string } | { type: "help"; articleId: string };
}

export interface QuickSearchGroup {
  id: QuickSearchGroupId;
  label: string;
  items: QuickSearchItem[];
}

/** "Ctrl K" or, on Apple devices, "⌘K". */
export function quickSearchShortcut(): string {
  const platform = typeof navigator === "undefined" ? "" : navigator.platform;
  return /Mac|iPhone|iPad|iPod/.test(platform) ? "⌘K" : "Ctrl K";
}
