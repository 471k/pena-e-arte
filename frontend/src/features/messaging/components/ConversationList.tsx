import { useState, type ReactNode, type RefObject } from "react";
import { RotateCw, Search } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Input } from "@/shared/components/ui/input";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { LiveAnnouncement } from "@/shared/components/LiveAnnouncement";
import { useDebouncedValue } from "@/shared/hooks/useDebouncedValue";
import { useResultCountAnnouncement } from "@/shared/hooks/useResultCountAnnouncement";
import { Role } from "@/shared/types/roles";
import { cn } from "@/shared/utils/cn";
import { fold, splitMatches } from "@/shared/utils/textMatch";
import { FILTERS, filtersFor, isUnread, type ConversationFilter } from "../conversationFilters";
import { rowDate } from "../messageDates";
import { resultId, rowId } from "../listIds";
import type { ConversationResponse, MessageSearchResult } from "../messaging.types";
import { useSearchMessagesQuery } from "../messagingApi";
import { ConversationRow } from "./ConversationRow";

/** A client sees the search field once their list is longer than this. */
const FEW = 5;
const MIN_SEARCH = 2;

interface ConversationListProps {
  listRef: RefObject<HTMLElement | null>;
  className?: string;
  /** Undefined until they have loaded. */
  conversations: ConversationResponse[] | undefined;
  loading: { isLoading: boolean; isError: boolean; isFetching: boolean; retry: () => void };
  role: Role | null;
  selectedId: string | null;
  now: Date;
  studioTimezone: string | undefined;
  /** The text of the newest message that wasn't sent, by conversation. */
  notSent: ReadonlyMap<string, string>;
  filter: ConversationFilter;
  onFilter: (filter: ConversationFilter) => void;
  onOpen: (conversationId: string) => void;
  onOpenMessage: (result: MessageSearchResult) => void;
  /** Shown instead of rows when this person has no conversation at all. */
  empty: ReactNode;
}

/** The person's conversations: a search over names and messages, filters for staff, and the rows. */
export function ConversationList({
  listRef, className, conversations, loading, role, selectedId, now, studioTimezone, notSent, filter, onFilter, onOpen, onOpenMessage, empty,
}: ConversationListProps) {
  const [search, setSearch] = useState("");
  const wanted = search.trim();
  const { isLoading, isError, isFetching, retry } = loading;
  const all = conversations ?? [];
  const isEmpty = !isLoading && !isError && all.length === 0;
  const hasSearch = role === Role.Client ? all.length > FEW || wanted !== "" : all.length > 0;
  const filters = filtersFor(role);

  // A search looks everywhere, closed conversations included, whatever the filter was. The open one stays in the list
  // under any filter: opening an unread conversation reads it, and the row would go from under the hand that opened it.
  const rows = wanted
    ? all.filter((c) => fold(c.otherDisplayName).includes(fold(wanted)))
    : all.filter((c) => FILTERS[filter].shows(c) || c.id === selectedId);

  const row = (c: ConversationResponse) => (
    <ConversationRow
      key={c.id}
      id={rowId(c.id)}
      conversation={c}
      selected={c.id === selectedId}
      now={now}
      studioTimezone={studioTimezone}
      notSent={notSent.get(c.id)}
      onOpen={() => onOpen(c.id)}
    />
  );

  return (
    <aside ref={listRef} tabIndex={-1} aria-label="Conversations" className={cn("min-h-0 flex-col focus:outline-hidden", className)}>
      {hasSearch && (
        <div className="space-y-2 border-b px-3 py-2">
          <div className="relative">
            <Search aria-hidden="true" className="absolute top-1/2 left-3 h-4 w-4 -translate-y-1/2 text-muted-foreground" />
            <Input
              type="search"
              value={search}
              onChange={(e) => setSearch(e.target.value)}
              maxLength={100}
              placeholder="Search names and messages"
              aria-label="Search names and messages"
              autoComplete="off"
              className="pl-9"
            />
          </div>
          {filters.length > 0 && !wanted && (
            <div role="group" aria-label="Show" className="-mx-3 flex gap-1 overflow-x-auto px-3 py-0.5 [scrollbar-width:none]">
              {filters.map((f) => {
                const unread = f === "unread" ? all.filter(isUnread).length : 0;
                return (
                  <button
                    key={f}
                    type="button"
                    aria-pressed={f === filter}
                    onClick={() => onFilter(f)}
                    className={cn(
                      "h-9 shrink-0 rounded-full border px-2.5 text-xs font-medium transition-colors pointer-coarse:h-11 pointer-coarse:px-3.5",
                      "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring",
                      f === filter
                        ? "border-foreground bg-foreground text-background focus-visible:ring-background"
                        : "border-border text-muted-foreground hover:border-foreground hover:text-foreground",
                    )}
                  >
                    {FILTERS[f].label}{unread > 0 && ` ${unread}`}
                  </button>
                );
              })}
            </div>
          )}
        </div>
      )}

      {/* `relative`: a row's hidden "2 unread" is absolute, and would make the page taller if it weren't clipped here. */}
      <div className="relative min-h-0 flex-1 overflow-y-auto overscroll-contain">
        {isLoading && (
          <div className="space-y-3 p-3">
            {Array.from({ length: 4 }).map((_, i) => <Skeleton key={i} className="h-14 w-full" />)}
          </div>
        )}

        {/* A failed load is never shown as an empty inbox (S07). With no list to fall back on, the
            error replaces it; after a failed refresh the last list stays, marked as possibly stale. */}
        {!isLoading && isError && !conversations && (
          <div className="space-y-3 px-4 py-12 text-center" role="alert">
            <p className="text-sm text-destructive-text">Couldn&apos;t load your conversations.</p>
            <Button type="button" variant="outline" size="sm" className="gap-1.5" disabled={isFetching} onClick={retry}>
              <RotateCw aria-hidden="true" className="h-3.5 w-3.5" />
              Try again
            </Button>
          </div>
        )}
        {!isLoading && isError && conversations && (
          <p role="alert" className="border-b px-4 py-2 text-xs text-destructive-text">
            Couldn&apos;t refresh your conversations — this list may be out of date.{" "}
            <button type="button" className="underline underline-offset-2" disabled={isFetching} onClick={retry}>
              Try again
            </button>
          </p>
        )}

        {isEmpty ? empty : wanted ? (
          <SearchResults
            wanted={wanted}
            names={rows}
            row={row}
            conversations={all}
            now={now}
            onOpenMessage={onOpenMessage}
            onClear={() => {
              setSearch("");
              listRef.current?.querySelector("input")?.focus();
            }}
          />
        ) : rows.length > 0 ? rows.map(row) : conversations && (
          <p className="px-4 py-12 text-center text-sm text-muted-foreground">{FILTERS[filter].none}</p>
        )}
      </div>
    </aside>
  );
}

function SearchResults({ wanted, names, row, conversations, now, onOpenMessage, onClear }: {
  wanted: string;
  names: ConversationResponse[];
  row: (c: ConversationResponse) => ReactNode;
  conversations: ConversationResponse[];
  now: Date;
  onOpenMessage: (result: MessageSearchResult) => void;
  onClear: () => void;
}) {
  // Names answer at once; messages after a pause in the typing, and from two characters.
  const q = useDebouncedValue(wanted, 300);
  const long = wanted.length >= MIN_SEARCH;
  const { currentData, isError, isFetching, refetch } = useSearchMessagesQuery({ q }, { skip: !long || q.length < MIN_SEARCH });
  const settled = !long || (q === wanted && !isFetching);
  const messages = long && q === wanted ? currentData ?? [] : [];
  const failed = settled && long && isError;
  const nameOf = new Map(conversations.map((c) => [c.id, c.otherDisplayName]));
  const announcement = useResultCountAnnouncement({
    queryKey: wanted, count: names.length + messages.length, settled: settled && !failed, noun: { one: "result", many: "results" },
  });

  return (
    <>
      <LiveAnnouncement message={announcement} />
      {names.map(row)}
      {!settled && <p className="px-4 py-3 text-xs text-muted-foreground">Searching messages…</p>}
      {failed && (
        <p role="alert" className="px-4 py-3 text-xs text-destructive-text">
          Couldn&apos;t search your messages.{" "}
          <button type="button" className="underline underline-offset-2" onClick={() => void refetch()}>Try again</button>
        </p>
      )}
      {messages.length > 0 && (
        <>
          <h2 className="border-b px-4 pt-4 pb-1 text-xs font-medium text-muted-foreground">Messages</h2>
          {messages.map((m) => (
            <button
              key={m.messageId}
              id={resultId(m.messageId)}
              type="button"
              onClick={() => onOpenMessage(m)}
              className="block w-full border-b px-4 py-3 text-left transition-colors hover:bg-muted/50 focus-visible:outline-hidden
                         focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring"
            >
              <span className="flex items-baseline gap-1.5">
                <span className="truncate text-sm font-medium">{nameOf.get(m.conversationId) ?? "Conversation"}</span>{" "}
                <span className="ml-auto shrink-0 text-xs text-muted-foreground">{rowDate(m.createdAt, now)}</span>
              </span>{" "}
              <span className="line-clamp-2 text-xs wrap-anywhere text-muted-foreground">
                {m.fromMe && "You: "}
                {splitMatches(m.snippet, wanted).map((part, i) => (part.match
                  ? <strong key={i} className="font-semibold text-foreground">{part.text}</strong>
                  : part.text))}
              </span>
            </button>
          ))}
        </>
      )}
      {settled && !failed && names.length === 0 && messages.length === 0 && (
        <div className="space-y-3 px-4 py-12 text-center">
          <p className="text-sm wrap-anywhere text-muted-foreground">Nothing matches “{wanted}”.</p>
          <Button type="button" variant="outline" size="sm" className="pointer-coarse:h-11" onClick={onClear}>Clear search</Button>
        </div>
      )}
    </>
  );
}
