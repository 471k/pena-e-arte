import { useEffect, useId, useRef, useState, type KeyboardEvent, type ReactNode } from "react";
import { useNavigate } from "react-router-dom";
import { skipToken } from "@reduxjs/toolkit/query";
import * as DialogPrimitive from "@radix-ui/react-dialog";
import { ArrowRight, Loader2, Search } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { DialogOverlay, DialogPortal } from "@/shared/components/ui/dialog";
import { cn } from "@/shared/utils/cn";
import { useAppSelector } from "@/app/hooks";
import { useDebouncedValue } from "@/shared/hooks/useDebouncedValue";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import { useStudioZone } from "@/features/studios/useStudioZone";
import { useGetAdminStudioListQuery } from "@/features/platform/platformApi";
import { useHelpContent } from "@/features/help/loadHelpContent";
import { searchHelp } from "@/features/help/helpSearch";
import { openHelpArticle, openHelpSearch } from "@/features/help/openHelpArticle";
import type { HelpRole } from "@/features/help/help.types";
import type { NavSection } from "@/shared/types/navItem";
import { useQuickSearchQuery } from "../searchApi";
import { handOverSearch } from "../quickSearchHandoff";
import {
  QUICK_SEARCH_MAX_LENGTH, QUICK_SEARCH_MAX_PER_GROUP, QUICK_SEARCH_MIN_LENGTH,
  STUDIO_ACTION_PAGES, matchPages, pagesOf, rowsOf, seeAllRow, type QuickSearchGroup, type QuickSearchItem,
} from "../quickSearchItems";

/** Marks every control that opens the quick search, so focus can go back to one of them when it closes. */
export const QUICK_SEARCH_TRIGGER_ATTR = "data-quick-search-trigger";

const DEBOUNCE_MS = 200;

/** The list pages a "See all" row opens. Each has its own search box, which finds what the quick search found. */
const CLIENT_LIST = "/clients";
const STUDIO_LIST = "/platform/studios";

interface QuickSearchProps {
  open: boolean;
  onOpenChange: (open: boolean) => void;
  /** The role's navigation, exactly as its sidebar renders it: the "Pages" group is read from it. */
  sections: NavSection[];
  /** "studio": clients and upcoming appointments (owner, artist). "platform": studios (platform admin). */
  scope: "studio" | "platform";
}

/**
 * PB4: the staff quick search (Ctrl K / ⌘K). One box that finds a client, an upcoming appointment, a page or a
 * Help article, and opens it. An ARIA combobox over a grouped listbox: focus stays in the box, the arrow keys move
 * the highlighted result, Enter opens it, Esc closes.
 *
 * A group shows five results at most. Where more match and a full list exists, the group ends with a
 * "See all N ..." row, an option like the others: clients and studios open their list page with the text in its
 * search box (handed over in memory, never in the URL), Help articles open Help's own search. Upcoming
 * appointments and pages have no list that can be filtered by the text, so they have no such row.
 *
 * Its content mounts only while it is open, so every opening starts empty and a closed search asks the server
 * nothing.
 */
export function QuickSearch({ open, onOpenChange, sections, scope }: QuickSearchProps) {
  // Opening a Help article hands over to the help window, which takes focus itself.
  const skipFocusReturn = useRef(false);

  return (
    <DialogPrimitive.Root open={open} onOpenChange={onOpenChange}>
      <DialogPortal>
        <DialogOverlay />
        <DialogPrimitive.Content
          aria-describedby={undefined}
          onCloseAutoFocus={(e) => {
            e.preventDefault();
            if (skipFocusReturn.current) {
              skipFocusReturn.current = false;
              return;
            }
            returnFocus();
          }}
          className={cn(
            // Near the top, not centred: the list grows downwards and the box must not jump as it does.
            "fixed left-[50%] top-[8vh] z-50 flex max-h-[80vh] w-[calc(100%-1.5rem)] max-w-xl translate-x-[-50%] flex-col",
            "overflow-hidden rounded-lg border bg-background shadow-lg",
          )}
        >
          <DialogPrimitive.Title className="sr-only">Search</DialogPrimitive.Title>
          <QuickSearchPanel
            sections={sections}
            scope={scope}
            onClose={(handOver) => {
              skipFocusReturn.current = handOver === "help";
              onOpenChange(false);
            }}
          />
        </DialogPrimitive.Content>
      </DialogPortal>
    </DialogPrimitive.Root>
  );
}

/**
 * Focus goes back to a control that opens the search. The one that was used may be gone (the phone's navigation
 * drawer closes as the search opens), so: a visible trigger, else the button that opens the navigation.
 */
function returnFocus() {
  const triggers = Array.from(document.querySelectorAll<HTMLElement>(`[${QUICK_SEARCH_TRIGGER_ATTR}]`));
  const navButton = document.querySelector<HTMLElement>('button[aria-label="Open navigation menu"]');
  const candidates = navButton ? [...triggers, navButton] : triggers;
  const visible = candidates.find((el) => el.getClientRects().length > 0);
  // Where there is no layout (jsdom) nothing measures as visible: take the first trigger.
  (visible ?? candidates[0])?.focus();
}

function StudioTime({ iso }: { iso: string }) {
  const { zone } = useStudioZone();
  return <>{formatStudioTime(iso, { weekday: "short", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" }, zone)}</>;
}

interface PanelProps {
  sections: NavSection[];
  scope: "studio" | "platform";
  onClose: (handOver?: "help") => void;
}

function QuickSearchPanel({ sections, scope, onClose }: PanelProps) {
  const navigate = useNavigate();
  const role = useAppSelector((s) => s.auth.role) as HelpRole | null;
  const listId = useId();
  const [query, setQuery] = useState("");
  const [activeKey, setActiveKey] = useState<string | null>(null);
  // HELP-TEXT-ON-DEMAND: the Help text starts loading when the box first gets focus, so it is there by the first
  // keystroke. Until it is, a search waits for it (Searching…) rather than saying "No matches" too early.
  const [helpWanted, setHelpWanted] = useState(false);
  const help = useHelpContent(helpWanted);
  const helpFailed = helpWanted && help.status === "error";

  const term = query.trim();
  const ready = term.length >= QUICK_SEARCH_MIN_LENGTH;
  const debounced = useDebouncedValue(term, DEBOUNCE_MS);
  const serverTerm = debounced.length >= QUICK_SEARCH_MIN_LENGTH ? debounced : null;

  const studio = useQuickSearchQuery(scope === "studio" && serverTerm ? serverTerm : skipToken);
  const platform = useGetAdminStudioListQuery(
    scope === "platform" && serverTerm
      ? { search: serverTerm, sort: "name", page: 1, pageSize: QUICK_SEARCH_MAX_PER_GROUP }
      : skipToken,
  );
  const server = scope === "studio" ? studio : platform;
  // The server's answer counts only when it is the answer to what is in the box now.
  const caughtUp = ready && debounced === term && !server.isFetching;
  const failed = caughtUp && server.isError;
  const pending = ready && (!caughtUp || help.status === "loading");

  const pages = scope === "studio" ? [...pagesOf(sections), ...STUDIO_ACTION_PAGES] : pagesOf(sections);
  // A "See all" row never leads somewhere the role's own menu doesn't: the same rule as the Pages group.
  const inMenu = (href: string) => pages.some((p) => p.href === href);

  const groups: QuickSearchGroup[] = [];
  if (ready) {
    if (scope === "studio" && caughtUp && studio.currentData) {
      groups.push({
        id: "clients",
        label: "Clients",
        items: studio.currentData.clients.map((c) => ({
          key: `client-${c.id}`,
          primary: c.name,
          secondary: c.phoneLast4 ? `${c.maskedEmail} · phone ending ${c.phoneLast4}` : c.maskedEmail,
          action: { type: "navigate", to: `/clients/${c.id}` },
        })),
        seeAll: inMenu(CLIENT_LIST)
          ? seeAllRow("clients", studio.currentData.clientTotal, { type: "list", to: CLIENT_LIST })
          : null,
      });
      groups.push({
        id: "appointments",
        label: "Upcoming appointments",
        items: studio.currentData.appointments.map((a) => ({
          key: `appointment-${a.id}`,
          primary: a.clientName,
          secondary: a.serviceName ?? undefined,
          when: a.date,
          action: { type: "navigate", to: `/appointments/${a.id}` },
        })),
      });
    }
    if (scope === "platform" && caughtUp && platform.currentData) {
      groups.push({
        id: "studios",
        label: "Studios",
        items: platform.currentData.items.map((s) => ({
          key: `studio-${s.id}`,
          primary: s.name,
          secondary: [s.city, s.isActive ? s.subscriptionStatus : "Suspended"].filter(Boolean).join(" · "),
          action: { type: "navigate", to: `/platform/studios/${s.id}` },
        })),
        seeAll: inMenu(STUDIO_LIST)
          ? seeAllRow("studios", platform.currentData.totalCount, { type: "list", to: STUDIO_LIST })
          : null,
      });
    }
    groups.push({
      id: "pages",
      label: "Pages",
      items: matchPages(pages, term).map((p) => ({
        key: `page-${p.href}`,
        primary: p.label,
        secondary: p.group,
        action: { type: "navigate", to: p.href },
      })),
    });
  }
  if (ready && help.status === "ready") {
    const articles = role ? help.content.articles.filter((a) => a.roles.includes(role)) : [];
    const helpMatches = searchHelp(term, articles, []);
    groups.push({
      id: "help",
      label: "Help articles",
      items: helpMatches
        .slice(0, QUICK_SEARCH_MAX_PER_GROUP)
        .flatMap((r) => {
          const article = articles.find((a) => a.id === r.id);
          return article
            ? [{ key: `help-${article.id}`, primary: article.title, secondary: article.summary, action: { type: "help" as const, articleId: article.id } }]
            : [];
        }),
      seeAll: seeAllRow("help", helpMatches.length, { type: "help-search" }),
    });
  }
  const shown = groups.filter((g) => g.items.length > 0);
  // Every row the arrows reach, in order: each group's results, then its "See all" row.
  const flat = shown.flatMap(rowsOf);
  const resultCount = shown.reduce((sum, g) => sum + g.items.length, 0);
  // The highlighted result: the one the arrows or the pointer chose while it is still listed, else the first.
  const active = flat.find((i) => i.key === activeKey) ?? flat[0] ?? null;
  const optionId = (item: QuickSearchItem) => `${listId}-${flat.indexOf(item)}`;
  const activeId = active ? optionId(active) : undefined;

  useEffect(() => {
    if (activeId) document.getElementById(activeId)?.scrollIntoView?.({ block: "nearest" });
  }, [activeId]);

  function activate(item: QuickSearchItem) {
    const { action } = item;
    if (action.type === "help") {
      onClose("help");
      openHelpArticle(action.articleId);
      return;
    }
    if (action.type === "help-search") {
      onClose("help");
      openHelpSearch(term);
      return;
    }
    onClose();
    // "See all": the list opens with the text in its search box. Only a ticket travels with the navigation.
    if (action.type === "list") navigate(action.to, { state: handOverSearch(action.to, term) });
    else navigate(action.to);
  }

  function move(to: number) {
    if (flat.length === 0) return;
    setActiveKey(flat[(to + flat.length) % flat.length].key);
  }

  function onKeyDown(e: KeyboardEvent<HTMLInputElement>) {
    const index = active ? flat.indexOf(active) : -1;
    if (e.key === "ArrowDown") { e.preventDefault(); move(index + 1); }
    else if (e.key === "ArrowUp") { e.preventDefault(); move(index - 1); }
    else if (e.key === "Home" && flat.length > 0) { e.preventDefault(); move(0); }
    else if (e.key === "End" && flat.length > 0) { e.preventDefault(); move(flat.length - 1); }
    else if (e.key === "Enter" && active) { e.preventDefault(); activate(active); }
  }

  const finds = scope === "studio"
    ? "clients, upcoming appointments, pages and help articles"
    : "studios, pages and help articles";
  const serverNoun = scope === "studio" ? "Clients and appointments" : "Studios";

  // What a screen reader hears once the list has settled. Nothing while typing or loading.
  let announcement = "";
  if (ready && !pending) {
    // The count is of results. A "See all" row is not one: it is named here instead, so a listener knows a group
    // holds more than was read out before they reach its last row.
    const count = resultCount === 0 ? `No matches for "${term}".` : `${resultCount} ${resultCount === 1 ? "result" : "results"}.`;
    const more = shown.flatMap((g) => (g.seeAll ? [`Showing ${g.items.length} of ${g.seeAll.total} ${g.seeAll.noun}.`] : []));
    announcement = [
      count,
      ...more,
      ...(failed ? [`${serverNoun} couldn't be searched.`] : []),
      ...(helpFailed ? ["Help articles couldn't be searched."] : []),
    ].join(" ");
  }

  return (
    <>
      <div className="flex items-center gap-2 border-b px-3">
        <Search className="h-4 w-4 shrink-0 text-muted-foreground" aria-hidden="true" />
        <input
          type="text"
          role="combobox"
          aria-label={`Search ${finds}`}
          aria-expanded={flat.length > 0}
          aria-controls={listId}
          aria-activedescendant={activeId}
          aria-autocomplete="list"
          autoComplete="off"
          autoCorrect="off"
          spellCheck={false}
          maxLength={QUICK_SEARCH_MAX_LENGTH}
          placeholder={scope === "studio" ? "Find a client, appointment or page" : "Find a studio or page"}
          value={query}
          onChange={(e) => { setQuery(e.target.value); setActiveKey(null); setHelpWanted(true); }}
          onKeyDown={onKeyDown}
          onFocus={() => setHelpWanted(true)}
          className="h-12 min-w-0 flex-1 bg-transparent text-base outline-hidden placeholder:text-muted-foreground"
        />
        {pending && <Loader2 className="h-4 w-4 shrink-0 animate-spin text-muted-foreground" aria-hidden="true" />}
        <kbd className="hidden shrink-0 rounded border px-1.5 py-0.5 text-[11px] text-muted-foreground sm:block">Esc</kbd>
      </div>

      {failed && (
        <div role="alert" className="flex flex-wrap items-center justify-between gap-2 border-b px-4 py-2 text-sm text-destructive-text">
          <span>{serverNoun} couldn&apos;t be searched. Check your connection and try again.</span>
          <Button type="button" variant="outline" size="sm" onClick={() => void server.refetch()}>Try again</Button>
        </div>
      )}

      {helpFailed && ready && (
        <div role="alert" className="flex flex-wrap items-center justify-between gap-2 border-b px-4 py-2 text-sm text-destructive-text">
          <span>
            {navigator.onLine ? "A new version of TattooOS is out." : "You're offline."} Reload to search help articles.
          </span>
          <Button type="button" variant="outline" size="sm" onClick={() => window.location.reload()}>Reload</Button>
        </div>
      )}

      <div id={listId} role="listbox" aria-label="Search results" className="min-h-0 flex-1 overflow-y-auto overscroll-contain p-2 empty:hidden">
        {shown.map((group) => (
          <div key={group.id} role="group" aria-labelledby={`${listId}-${group.id}`} className="pb-1">
            <div id={`${listId}-${group.id}`} role="presentation" className="px-2 pb-1 pt-2 text-xs font-medium text-muted-foreground">
              {group.label}
            </div>
            {rowsOf(group).map((item) => (
              <Option
                key={item.key}
                id={optionId(item)}
                item={item}
                seeAll={item === group.seeAll}
                active={item === active}
                onPoint={() => setActiveKey(item.key)}
                onChoose={() => activate(item)}
              />
            ))}
          </div>
        ))}
      </div>

      {!ready && (
        <p className="px-4 py-6 text-sm text-muted-foreground">
          Type at least {QUICK_SEARCH_MIN_LENGTH} characters to find {finds}.
        </p>
      )}
      {ready && flat.length === 0 && pending && (
        <p className="px-4 py-6 text-sm text-muted-foreground">Searching…</p>
      )}
      {ready && flat.length === 0 && !pending && (
        // Hidden from assistive technology: the status below says the same words, and says them when they
        // become true. Without this a screen reader meets the sentence twice.
        <p className="px-4 py-6 text-sm text-muted-foreground" aria-hidden="true">No matches for &quot;{term}&quot;.</p>
      )}

      <p role="status" aria-live="polite" className="sr-only">{announcement}</p>

      <p className="hidden border-t px-4 py-2 text-xs text-muted-foreground sm:block" aria-hidden="true">
        ↑ ↓ to move · Enter to open · Esc to close
      </p>
    </>
  );
}

interface OptionProps {
  id: string;
  item: QuickSearchItem;
  /** The group's "See all N ..." row: one line, set apart from the results by its colour and an arrow. */
  seeAll?: boolean;
  active: boolean;
  onPoint: () => void;
  onChoose: () => void;
}

function Option({ id, item, seeAll = false, active, onPoint, onChoose }: OptionProps) {
  let secondary: ReactNode = item.secondary;
  if (item.when) {
    secondary = <><StudioTime iso={item.when} />{item.secondary ? ` · ${item.secondary}` : ""}</>;
  }
  return (
    <div
      id={id}
      role="option"
      aria-selected={active}
      // The pointer highlights; it must not take focus from the box (mousedown would).
      onMouseDown={(e) => e.preventDefault()}
      onMouseMove={onPoint}
      onClick={onChoose}
      className={cn(
        "flex min-h-[44px] cursor-pointer rounded-md px-3 py-1.5 text-sm",
        seeAll ? "items-center gap-1.5 text-link" : "flex-col justify-center text-foreground",
        // The transparent outline is what Windows high-contrast mode draws: a background alone disappears there.
        active && "bg-primary/10 outline outline-2 -outline-offset-2 outline-transparent",
      )}
    >
      {seeAll ? (
        <>
          {/* The whole name is the text: "See all 12 clients". The arrow is decoration. */}
          <span className="truncate font-medium underline underline-offset-2">{item.primary}</span>
          <ArrowRight className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
        </>
      ) : (
        <>
          <span className="truncate font-medium">{item.primary}</span>
          {secondary && <span className="truncate text-xs text-muted-foreground">{secondary}</span>}
        </>
      )}
    </div>
  );
}
