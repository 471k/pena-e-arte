import { useEffect, useRef, useState } from "react";
import { useLocation, useNavigate, useSearchParams } from "react-router-dom";
import { MessageCircle, Pencil, RotateCw } from "lucide-react";
import { useAppSelector } from "@/app/hooks";
import { Button } from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { useMinuteClock } from "@/shared/hooks/useMinuteClock";
import { Role } from "@/shared/types/roles";
import { cn } from "@/shared/utils/cn";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import { useGetConversationsQuery } from "../messagingApi";
import { ConversationGone } from "./ConversationGone";
import { ConversationRow } from "./ConversationRow";
import { ConversationThread } from "./ConversationThread";
import { NewConversationDialog } from "./NewConversationDialog";

const WHO_TO_WRITE_TO: Partial<Record<Role, string>> = {
  [Role.Client]: "Message your artist or the studio. Replies arrive here.",
  [Role.Artist]: "Message a client or the studio owner. Replies arrive here.",
  [Role.Owner]:  "Message a client or an artist in your studio. Replies arrive here.",
};

const PARAM = "conversation";
const rowId = (conversationId: string): string => `conversation-${conversationId}`;

/** Left by a press on a row: the arrow back can then be the browser's own Back, and leave no second list behind it. */
interface FromList { fromList?: boolean }

export function MessagesInboxPage() {
  useDocumentMeta({ title: "Messages — TattooOS", canonical: "/messages" });

  const role = useAppSelector((s) => s.auth.role);
  const location = useLocation();
  const navigate = useNavigate();
  // The address is the only place that knows which conversation is open, so a link, a reload and Back all agree.
  const [searchParams, setSearchParams] = useSearchParams();
  const selectedId = searchParams.get(PARAM);
  const { data: conversations, isLoading, isError, isFetching, refetch } = useGetConversationsQuery();
  const [newMessageOpen, setNewMessageOpen] = useState(false);
  const [picked, setPicked] = useState<{ id: string; times: number } | null>(null);
  const now = useMinuteClock();
  // A row's appointment label renders in the studio's timezone, so it waits for it.
  const hasAppointmentLabels = conversations?.some((c) => c.lastMessageAppointment) ?? false;
  const { data: studio } = useGetMyStudioQuery(undefined, { skip: !hasAppointmentLabels });

  const selected = conversations?.find((c) => c.id === selectedId) ?? null;
  // Picking a name creates the conversation on the server before anything is written, and the server lists it for both
  // people. It shows once it has a message (M4); the open one always does.
  const rows = conversations?.filter((c) => c.lastMessageAt || c.id === selectedId) ?? [];
  // In the address but not in the list: the client deleted their account, or the link is old. Not said before the list
  // has loaded or when that failed, because then nobody knows. A new conversation is put into the list as it is created.
  const isGone = selectedId !== null && !selected && conversations !== undefined && !isError;
  const inConversation = selected !== null || isGone;
  const isEmpty = !isLoading && !isError && rows.length === 0 && !isGone;

  function openConversation(id: string) {
    setPicked(null);
    showConversation(id);
  }

  function openPicked(id: string) {
    setPicked((last) => ({ id, times: (last?.times ?? 0) + 1 }));
    showConversation(id);
  }

  function showConversation(id: string) {
    // From the list: a new entry, so a phone's Back returns to it. From one conversation to another: the same entry.
    const state: FromList = selected ? (location.state as FromList | null) ?? {} : { fromList: true };
    setSearchParams({ [PARAM]: id }, { replace: selected !== null, state });
  }

  function backToList() {
    if ((location.state as FromList | null)?.fromList) void navigate(-1);
    else setSearchParams({}, { replace: true });
  }

  // Leaving a conversation puts the keyboard back on its row; a conversation nobody wrote in has none.
  const newMessageRef = useRef<HTMLButtonElement>(null);
  const openId = inConversation ? selectedId : null;
  const lastOpenId = useRef<string | null>(null);
  useEffect(() => {
    const left = lastOpenId.current;
    lastOpenId.current = openId;
    if (left && !openId) (document.getElementById(rowId(left)) ?? newMessageRef.current)?.focus();
  }, [openId]);

  const newMessageButton = (
    <Button type="button" variant="outline" size="sm" className="gap-1.5" onClick={() => setNewMessageOpen(true)}>
      <Pencil aria-hidden="true" className="h-3.5 w-3.5" />
      New message
    </Button>
  );

  return (
    // Fills what the window leaves; only the list and the conversation scroll (index.css, data-fill-viewport).
    <div data-fill-viewport className="min-h-page bg-background flex flex-col">
      {/* With a conversation open, a narrow window keeps only the heading, for screen readers: the conversation has its
          own row, and two rows of titles would cost a phone a seventh of its height. */}
      <header
        className={cn(
          "flex items-center gap-2 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10",
          inConversation && "max-page-md:sr-only",
        )}
      >
        <MessageCircle aria-hidden="true" className="h-5 w-5" />
        <h1 className="font-semibold tracking-tight">Messages</h1>
        <Button
          ref={newMessageRef}
          type="button"
          variant="outline"
          size="sm"
          className={cn("ml-auto gap-1.5", inConversation && "max-page-md:hidden")}
          onClick={() => setNewMessageOpen(true)}
        >
          <Pencil aria-hidden="true" className="h-3.5 w-3.5" />
          New message
        </Button>
      </header>

      <main className="flex min-h-0 flex-1">
        <aside
          aria-label="Conversations"
          className={cn(
            // `relative`: a row's hidden "2 unread" is absolute, and would make the page taller if it weren't clipped here.
            "relative w-full shrink-0 overflow-y-auto overscroll-contain",
            !isEmpty && "page-md:w-80 page-md:border-r",
            inConversation && "hidden page-md:block",
          )}
        >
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
              <Button type="button" variant="outline" size="sm" className="gap-1.5" disabled={isFetching} onClick={() => void refetch()}>
                <RotateCw aria-hidden="true" className="h-3.5 w-3.5" />
                Try again
              </Button>
            </div>
          )}

          {!isLoading && isError && conversations && (
            <p role="alert" className="border-b px-4 py-2 text-xs text-destructive-text">
              Couldn&apos;t refresh your conversations — this list may be out of date.{" "}
              <button type="button" className="underline underline-offset-2" disabled={isFetching} onClick={() => void refetch()}>
                Try again
              </button>
            </p>
          )}

          {isEmpty && (
            <div className="space-y-3 px-4 py-12 text-center">
              <p className="text-sm font-medium">No conversations yet</p>
              {role && WHO_TO_WRITE_TO[role] && <p className="text-sm text-muted-foreground">{WHO_TO_WRITE_TO[role]}</p>}
              {newMessageButton}
            </div>
          )}

          {rows.map((c) => (
            <ConversationRow
              key={c.id}
              id={rowId(c.id)}
              conversation={c}
              selected={c.id === selectedId}
              now={now}
              studioTimezone={studio?.timezone}
              onOpen={() => openConversation(c.id)}
            />
          ))}
        </aside>

        {!isEmpty && (
          <section className={cn("min-h-0 min-w-0 flex-1 flex-col", inConversation ? "flex" : "hidden page-md:flex")}>
            {isGone && <ConversationGone onBack={backToList} />}
            {selected ? (
              // Keyed by conversation so switching remounts the thread: a draft typed for one person
              // is discarded, never carried into the next person's compose box and sent there (S07).
              <ConversationThread
                key={selected.id}
                conversation={selected}
                onBack={backToList}
                picks={picked?.id === selected.id ? picked.times : 0}
              />
            ) : !isGone && rows.length > 0 && (
              <div className="flex flex-1 flex-col items-center justify-center gap-3 p-4">
                <p className="text-sm text-muted-foreground">Choose a conversation, or start a new one.</p>
                {newMessageButton}
              </div>
            )}
          </section>
        )}
      </main>

      <NewConversationDialog open={newMessageOpen} onOpenChange={setNewMessageOpen} onConversationSelected={openPicked} />
    </div>
  );
}
