import { useEffect, useMemo, useRef, useState } from "react";
import { useLocation, useNavigate, useSearchParams } from "react-router-dom";
import { MessageCircle, Pencil } from "lucide-react";
import { toast } from "sonner";
import { useAppSelector } from "@/app/hooks";
import { Button } from "@/shared/components/ui/button";
import { useMediaQuery } from "@/shared/hooks/useMediaQuery";
import { useMinuteClock } from "@/shared/hooks/useMinuteClock";
import { Role } from "@/shared/types/roles";
import { cn } from "@/shared/utils/cn";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import {
  useCloseConversationMutation, useGetConversationsQuery, useMarkConversationUnreadMutation, useReopenConversationMutation,
} from "../messagingApi";
import { filterFrom, type ConversationFilter } from "../conversationFilters";
import { resultId, rowId } from "../listIds";
import { photoWords } from "../messagePhotos";
import type { MessageSearchResult } from "../messaging.types";
import type { MessageTarget } from "../useGoToMessage";
import { AddNoteButton, ClientPanel, ClientPanelButton } from "./ClientPanel";
import { ConversationGone } from "./ConversationGone";
import { ConversationList } from "./ConversationList";
import { ConversationThread } from "./ConversationThread";
import { NewConversationDialog } from "./NewConversationDialog";

const WHO_TO_WRITE_TO: Partial<Record<Role, string>> = {
  [Role.Client]: "Message your artist or the studio. Replies arrive here.",
  [Role.Artist]: "Message a client or the studio owner. Replies arrive here.",
  [Role.Owner]:  "Message a client or an artist in your studio. Replies arrive here.",
};

/** Room for the list, the conversation and the client beside it: 1,280px. */
const THREE_COLUMNS = "(min-width: 80rem)";

const PARAM = "conversation";
const FILTER_PARAM = "filter";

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
  const [target, setTarget] = useState<(MessageTarget & { conversationId: string }) | null>(null);
  const filter = filterFrom(searchParams.get(FILTER_PARAM), role);
  const [markUnread] = useMarkConversationUnreadMutation();
  const [closeConversation] = useCloseConversationMutation();
  const [reopenConversation] = useReopenConversationMutation();
  const outbox = useAppSelector((s) => s.outbox);
  // The newest of each: a later one takes the place of an earlier one.
  const notSent = useMemo(
    () => new Map(outbox.filter((m) => m.status === "unanswered" || m.status === "refused")
      .map((m) => [m.conversationId, m.body || photoWords(m.photos.length)])),
    [outbox],
  );
  const now = useMinuteClock();
  // A row's appointment label renders in the studio's timezone, so it waits for it.
  const hasAppointmentLabels = conversations?.some((c) => c.lastMessageAppointment) ?? false;
  const { data: studio } = useGetMyStudioQuery(undefined, { skip: !hasAppointmentLabels });

  const selected = conversations?.find((c) => c.id === selectedId) ?? null;
  const threeColumns = useMediaQuery(THREE_COLUMNS);
  const client = role !== Role.Client && selected?.otherRole === "client"
    ? { conversationId: selected.id, name: selected.otherDisplayName }
    : null;
  // "Add a note", pressed in the conversation that is open: forgotten when it isn't any more, however it was left.
  const [noteAsk, setNoteAsk] = useState<{ conversationId: string; times: number } | null>(null);
  if (noteAsk && noteAsk.conversationId !== selectedId) setNoteAsk(null);
  // Picking a name creates the conversation on the server before anything is written, and the server lists it for both
  // people. It shows once it has a message (M4), also one that couldn't be sent; the open one always does.
  const listed = conversations?.filter((c) => c.lastMessageAt || c.id === selectedId || notSent.has(c.id));
  // In the address but not in the list: the client deleted their account, or the link is old. Not said before the list
  // has loaded or when that failed, because then nobody knows. A new conversation is put into the list as it is created.
  const isGone = selectedId !== null && !selected && conversations !== undefined && !isError;
  const inConversation = selected !== null || isGone;
  const isEmpty = !isLoading && !isError && listed?.length === 0 && !isGone;

  function openConversation(id: string) {
    setPicked(null);
    setTarget(null);
    showConversation(id);
  }

  function openPicked(id: string) {
    setPicked((last) => ({ id, times: (last?.times ?? 0) + 1 }));
    setTarget(null);
    showConversation(id);
  }

  function openMessage({ conversationId, messageId }: MessageSearchResult) {
    setPicked(null);
    setTarget((last) => ({ conversationId, messageId, times: (last?.times ?? 0) + 1 }));
    showConversation(conversationId);
  }

  const address = (conversationId: string | null, shown: ConversationFilter = filter) => ({
    ...(shown !== "all" && { [FILTER_PARAM]: shown }),
    ...(conversationId && { [PARAM]: conversationId }),
  });

  function showConversation(id: string) {
    // From the list: a new entry, so a phone's Back returns to it. From one conversation to another: the same entry.
    const state: FromList = selected ? (location.state as FromList | null) ?? {} : { fromList: true };
    setSearchParams(address(id), { replace: selected !== null, state });
  }

  function showFilter(next: ConversationFilter) {
    // The list this conversation was opened from had another filter: going back to it would undo this choice.
    setSearchParams(address(selectedId, next), { replace: true, state: {} });
  }

  function backToList() {
    if ((location.state as FromList | null)?.fromList) void navigate(-1);
    else setSearchParams(address(null), { replace: true });
  }

  // Leaving the conversation is part of both: open, it would be read again at once.
  async function leaveUnread(id: string) {
    backToList();
    try {
      await markUnread(id).unwrap();
    } catch {
      toast.error("Couldn't mark the conversation as unread. Try again.");
    }
  }

  async function setClosed(id: string, closed: boolean) {
    if (closed) {
      rowGoes.current = true;
      backToList();
    }
    try {
      await (closed ? closeConversation(id) : reopenConversation(id)).unwrap();
      if (closed) toast.success("Conversation closed", { action: { label: "Undo", onClick: () => void setClosed(id, false) } });
      else toast.success("Conversation reopened");
    } catch {
      toast.error(closed ? "Couldn't close the conversation. Try again." : "Couldn't reopen the conversation. Try again.");
    }
  }

  // Leaving a conversation puts the keyboard back on what opened it: its row, or the message found by a search. A closed
  // one's row goes away, so the list itself takes it; a conversation nobody wrote in has no row.
  const newMessageRef = useRef<HTMLButtonElement>(null);
  const listRef = useRef<HTMLElement>(null);
  const rowGoes = useRef(false);
  const openId = inConversation ? selectedId : null;
  const lastOpenId = useRef<string | null>(null);
  useEffect(() => {
    const left = lastOpenId.current;
    lastOpenId.current = openId;
    if (!left || openId) return;
    const back = rowGoes.current ? listRef.current
      : (target && document.getElementById(resultId(target.messageId))) ?? document.getElementById(rowId(left)) ?? newMessageRef.current;
    rowGoes.current = false;
    back?.focus();
  }, [openId, target]);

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
        <ConversationList
          listRef={listRef}
          className={cn(
            "w-full shrink-0",
            !isEmpty && "page-md:w-80 page-md:border-r",
            inConversation ? "hidden page-md:flex" : "flex",
          )}
          conversations={listed}
          loading={{ isLoading, isError, isFetching, retry: () => void refetch() }}
          role={role}
          selectedId={selectedId}
          now={now}
          studioTimezone={studio?.timezone}
          notSent={notSent}
          filter={filter}
          onFilter={showFilter}
          onOpen={openConversation}
          onOpenMessage={openMessage}
          empty={isEmpty && (
            <div className="space-y-3 px-4 py-12 text-center">
              <p className="text-sm font-medium">No conversations yet</p>
              {role && WHO_TO_WRITE_TO[role] && <p className="text-sm text-muted-foreground">{WHO_TO_WRITE_TO[role]}</p>}
              {newMessageButton}
            </div>
          )}
        />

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
                target={target && target.conversationId === selected.id ? target : undefined}
                onMarkUnread={() => void leaveUnread(selected.id)}
                onSetClosed={role === Role.Client ? undefined : (closed) => void setClosed(selected.id, closed)}
                about={client && !threeColumns && <ClientPanelButton {...client} />}
                addNote={client && (
                  <AddNoteButton
                    {...client}
                    onAsk={threeColumns
                      ? () => setNoteAsk((last) => ({ conversationId: client.conversationId, times: (last?.times ?? 0) + 1 }))
                      : undefined}
                  />
                )}
              />
            ) : !isGone && (listed?.length ?? 0) > 0 && (
              <div className="flex flex-1 flex-col items-center justify-center gap-3 p-4">
                <p className="text-sm text-muted-foreground">Choose a conversation, or start a new one.</p>
                {newMessageButton}
              </div>
            )}
          </section>
        )}
        {client && threeColumns && <ClientPanel key={client.conversationId} {...client} noteAsks={noteAsk?.times ?? 0} />}
      </main>

      <NewConversationDialog open={newMessageOpen} onOpenChange={setNewMessageOpen} onConversationSelected={openPicked} />
    </div>
  );
}
