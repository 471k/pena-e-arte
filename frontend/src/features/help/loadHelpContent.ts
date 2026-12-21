import { useEffect, useSyncExternalStore } from "react";
import type { FaqItem, HelpArticle } from "./help.types";

/**
 * HELP-TEXT-ON-DEMAND (21 Dec 2026). Every Help article and FAQ (helpContent.ts, about 300 KB) used to ride in the
 * first script, though most visits never open Help. It now loads the first time Help is opened, an article is asked
 * for, or the quick search's box gets focus. Never import helpContent.ts statically from code that loads eagerly:
 * read it through useHelpContent, or loadHelpContent where no component is involved.
 */
export interface HelpContent {
  articles: HelpArticle[];
  faqs: FaqItem[];
}

export type HelpContentState =
  | { status: "loading" }
  | { status: "ready"; content: HelpContent }
  | { status: "error" };

type HelpContentModule = Pick<typeof import("./helpContent"), "HELP_ARTICLES" | "FAQ_ITEMS">;

const importHelpContent = (): Promise<HelpContentModule> => import("./helpContent");
let importer: () => Promise<HelpContentModule> = importHelpContent;
let pending: Promise<HelpContent> | null = null;
let snapshot: HelpContentState = { status: "loading" };
const listeners: Set<() => void> = new Set();

function publish(next: HelpContentState): void {
  snapshot = next;
  listeners.forEach((listener) => listener());
}

/** Loads the Help text once; every caller shares the same promise. A failed load may be asked for again. */
export function loadHelpContent(): Promise<HelpContent> {
  if (pending) return pending;
  if (snapshot.status === "error") publish({ status: "loading" });
  pending = importer().then(
    (module) => {
      const content: HelpContent = { articles: module.HELP_ARTICLES, faqs: module.FAQ_ITEMS };
      publish({ status: "ready", content });
      return content;
    },
    (error: unknown) => {
      pending = null;
      publish({ status: "error" });
      throw error;
    },
  );
  return pending;
}

function subscribe(listener: () => void): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/**
 * The Help text's state, shared by every component that shows it. `wanted` starts the load (a code load, not a data
 * fetch: RTK Query has nothing to do with it); until something wants it, nothing is fetched.
 */
export function useHelpContent(wanted: boolean): HelpContentState {
  const state: HelpContentState = useSyncExternalStore(subscribe, () => snapshot, () => snapshot);
  useEffect(() => {
    if (wanted) void loadHelpContent().catch(() => undefined);
  }, [wanted]);
  return state;
}

/**
 * Tests only: back to "never loaded", so each test sees the first load. `load` stands in for the import, to hold it
 * open or make it fail; omitted, the real file is imported.
 */
export function resetHelpContentForTests(load?: () => Promise<HelpContentModule>): void {
  importer = load ?? importHelpContent;
  pending = null;
  snapshot = { status: "loading" };
}
