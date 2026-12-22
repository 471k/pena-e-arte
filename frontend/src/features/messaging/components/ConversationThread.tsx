import { Fragment, useCallback, useEffect, useMemo, useRef, useState, type ReactNode } from "react";
import { flushSync } from "react-dom";
import { ArrowDown, ArrowLeft, EllipsisVertical, RotateCw } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Avatar, AvatarFallback } from "@/shared/components/ui/avatar";
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "@/shared/components/ui/dropdown-menu";
import { InitialsGlyph } from "@/shared/components/InitialsGlyph";
import { LiveAnnouncement } from "@/shared/components/LiveAnnouncement";
import { useCoarsePointer } from "@/shared/hooks/useCoarsePointer";
import { useMinuteClock } from "@/shared/hooks/useMinuteClock";
import { usePageVisible } from "@/shared/hooks/usePageVisible";
import { apiErrorBody } from "@/shared/utils/apiError";
import { useAppDispatch, useAppSelector } from "@/app/hooks";
import { Role } from "@/shared/types/roles";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import { messagesInOrder, messagingApi, useGetMessagesInfiniteQuery, useGetMessagingSettingsQuery, useMarkConversationReadMutation } from "../messagingApi";
import type { ConversationResponse } from "../messaging.types";
import { initials } from "../initials";
import { dayHeading, dayKey } from "../messageDates";
import { MAX_MESSAGE_LENGTH } from "../messageLimits";
import { removeOutgoing, sendAgain, sendInBackground } from "../outboxSlice";
import { roleLabel } from "../roleLabel";
import { threadItems } from "../threadItems";
import { useArrivalAnnouncement } from "../useArrivalAnnouncement";
import { useGoToMessage, type MessageTarget } from "../useGoToMessage";
import { useThreadScroll } from "../useThreadScroll";
import { ConversationGone } from "./ConversationGone";
import { MessageBubble } from "./MessageBubble";
import { MessageComposer } from "./MessageComposer";
import { SavedReplies } from "./SavedReplies";

interface ConversationThreadProps {
  conversation: ConversationResponse;
  /** Back to the list, on a window too narrow for both. */
  onBack: () => void;
  /** Goes up each time this person is picked in "New message"; 0 when the conversation was opened from the list. */
  picks?: number;
  /** The message a search led to. */
  target?: MessageTarget;
  onMarkUnread: () => void;
  /** Closes the conversation, or opens a closed one again. Not for clients. */
  onSetClosed?: (closed: boolean) => void;
  /** Opens what is known about the other person, on a window with no room for it beside the conversation. */
  about?: ReactNode;
  /** "Add a note", for staff writing with a client. */
  addNote?: ReactNode;
}

export function ConversationThread({
  conversation, onBack, picks = 0, target, onMarkUnread, onSetClosed, about, addNote,
}: ConversationThreadProps) {
  const { id: conversationId, otherDisplayName: name } = conversation;
  const currentUserId = useAppSelector((s) => s.auth.user?.id);
  const isClient = useAppSelector((s) => s.auth.role) === Role.Client;
  const {
    data, isLoading, isError, error, isFetching, refetch,
    hasNextPage, fetchNextPage, isFetchingNextPage, isFetchNextPageError,
  } = useGetMessagesInfiniteQuery({ conversationId });
  const messages = useMemo(() => (data ? messagesInOrder(data.pages) : undefined), [data]);
  // The client deleted their account: the conversation went with it, and the list must hear it too.
  const dispatch = useAppDispatch();
  const gone = isError && apiErrorBody(error)?.status === 404;
  useEffect(() => {
    if (gone) dispatch(messagingApi.util.invalidateTags(["Conversation", "UnreadCount"]));
  }, [gone, dispatch]);
  const [markRead] = useMarkConversationReadMutation();
  const [draft, setDraft] = useState("");
  const now = useMinuteClock();
  const visible = usePageVisible();
  // Appointment labels render in the studio's timezone, so they wait for it (never browser-local).
  const hasAppointmentLabels = messages?.some((m) => m.appointment) ?? false;
  const { data: studio } = useGetMyStudioQuery(undefined, { skip: !hasAppointmentLabels });
  const studioTimezone = studio?.timezone;

  const { data: settings } = useGetMessagingSettingsQuery();

  const outbox = useAppSelector((s) => s.outbox);
  const items  = useMemo(
    () => threadItems(messages ?? [], outbox.filter((m) => m.conversationId === conversationId), currentUserId),
    [messages, outbox, conversationId, currentUserId],
  );

  const loadOlder = useCallback(() => void fetchNextPage(), [fetchNextPage]);
  const { boxRef, contentRef, startRef, endRef, atEnd, following, leftAt, goToEnd, goTo } = useThreadScroll({
    ready: messages !== undefined,
    lastId: messages?.at(-1)?.id,
    canLoadOlder: hasNextPage && !isFetching && !isFetchNextPageError,
    loadOlder,
  });
  const ids = useMemo(() => messages?.map((m) => m.id), [messages]);
  const { looking, outlined } = useGoToMessage({
    target, ids, pages: data?.pages.length ?? 0, hasMore: hasNextPage, busy: isFetching, failed: isFetchNextPageError, loadOlder, goTo,
  });

  // "Read" means the message was on screen: the tab in front and the conversation at its end (M9). Once per message:
  // the cached copy stays unread until the next load, and the answer would otherwise ask again.
  const newestReceived = messages?.findLast((m) => m.senderUserId !== currentUserId);
  const unreadId = newestReceived && !newestReceived.readAt ? newestReceived.id : undefined;
  // Opening it also ends "Mark as unread". Only opening: marked in another tab, it stays marked while it is open here.
  const [openedMarked] = useState(conversation.isMarkedUnread ?? false);
  const markedId = useRef<string | undefined>(undefined);
  useEffect(() => {
    // `following` too: a jump to an older message takes effect in it before `atEnd` hears of it.
    if (!messages || !atEnd || !following.current || !visible || looking) return;
    const toMark = unreadId ?? (openedMarked && !markedId.current ? "the mark" : undefined);
    if (!toMark || markedId.current === toMark) return;
    markedId.current = toMark;
    markRead(conversationId).unwrap().catch(() => { markedId.current = undefined; });
  }, [messages, unreadId, openedMarked, atEnd, following, visible, looking, conversationId, markRead]);

  // A narrow window shows the list or the conversation: opening one takes the row that was pressed off the page. With
  // room for both, somebody just picked to write to gets the cursor in the box, unless that raises a keyboard. It is
  // done here and not as the dialog closes, because the address changes in a transition and this appears after that.
  const touch = useCoarsePointer();
  const backRef = useRef<HTMLButtonElement>(null);
  const textRef = useRef<HTMLTextAreaElement>(null);
  useEffect(() => {
    if (backRef.current?.offsetParent) backRef.current.focus({ preventScroll: true });
    else if (picks > 0 && !touch) textRef.current?.focus({ preventScroll: true });
  }, [picks, touch]);

  /** At the cursor, in place of what is selected. It is known once the box has the new text, so that comes first. */
  function insertReply(text: string): boolean {
    const box = textRef.current;
    const from = box?.selectionStart ?? draft.length;
    const next = draft.slice(0, from) + text + draft.slice(box?.selectionEnd ?? from);
    if (next.length > MAX_MESSAGE_LENGTH) return false;
    flushSync(() => setDraft(next));
    box?.setSelectionRange(from + text.length, from + text.length);
    return true;
  }

  const renewPhoto = useCallback(async (photoId: string) => {
    const { data: fresh } = await refetch();
    return fresh?.pages.flat().flatMap((m) => m.photos ?? []).find((photo) => photo.id === photoId)?.url;
  }, [refetch]);

  const announcement = useArrivalAnnouncement(messages, currentUserId, name);
  const newCount = atEnd || !messages || !leftAt
    ? 0
    : messages.slice(messages.findIndex((m) => m.id === leftAt) + 1).filter((m) => m.senderUserId !== currentUserId).length;
  /** The bubble's own button goes with it; the box keeps the keyboard's place in the conversation. */
  const keepPlace = () => boxRef.current?.focus({ preventScroll: true });

  if (gone) return <ConversationGone onBack={onBack} />;

  return (
    <div className="flex min-h-0 flex-1 flex-col">
      {/* 56px tall on a phone too, back arrow included: the first message starts 112px from the top. */}
      <div className="flex min-h-14 items-center gap-2 border-b px-4 py-1">
        <Button
          ref={backRef}
          type="button"
          variant="ghost"
          size="icon"
          aria-label="Back to all messages"
          className="-ml-3 h-11 w-11 shrink-0 page-md:hidden"
          onClick={onBack}
        >
          <ArrowLeft aria-hidden="true" className="h-5 w-5" />
        </Button>
        <Avatar className="h-8 w-8">
          <AvatarFallback><InitialsGlyph initials={initials(name)} /></AvatarFallback>
        </Avatar>
        <h2 className="min-w-0 truncate text-sm font-medium">{name}</h2>
        <span className="shrink-0 text-xs text-muted-foreground">
          {roleLabel(conversation.otherRole)}{conversation.isClosed && " · Closed"}
        </span>
        <span className="ml-auto" />
        {about}
        <DropdownMenu>
          <DropdownMenuTrigger asChild>
            <Button type="button" variant="ghost" size="icon" aria-label="More actions" className="-mr-3 h-11 w-11 shrink-0">
              <EllipsisVertical aria-hidden="true" className="h-5 w-5" />
            </Button>
          </DropdownMenuTrigger>
          <DropdownMenuContent align="end">
            <DropdownMenuItem className="pointer-coarse:min-h-11" onSelect={onMarkUnread}>Mark as unread</DropdownMenuItem>
            {onSetClosed && (
              <DropdownMenuItem className="pointer-coarse:min-h-11" onSelect={() => onSetClosed(!conversation.isClosed)}>
                {conversation.isClosed ? "Reopen conversation" : "Close conversation"}
              </DropdownMenuItem>
            )}
          </DropdownMenuContent>
        </DropdownMenu>
      </div>

      {isError && messages && !isFetchNextPageError && (
        <p role="alert" className="border-b px-4 py-2 text-center text-xs text-destructive-text">
          Couldn&apos;t refresh this conversation — newer messages may be missing.{" "}
          <button type="button" className="underline underline-offset-2" disabled={isFetching} onClick={() => void refetch()}>
            Try again
          </button>
        </p>
      )}

      <div className="relative flex min-h-0 flex-1 flex-col">
        {/* The only thing that scrolls, at every size. Not role="log": older messages are added at the top and would be
            read out. New ones are announced below instead. */}
        <div
          ref={boxRef}
          tabIndex={0}
          role="region"
          aria-label={`Messages with ${name}`}
          className="relative min-h-0 flex-1 overflow-y-auto overscroll-contain px-4 py-3 [overflow-anchor:none]
                     short-viewport:max-h-[70vh] focus-visible:outline-hidden focus-visible:ring-2
                     focus-visible:ring-inset focus-visible:ring-ring"
        >
          <div ref={contentRef} className="relative">
            {isLoading && (
              <div className="space-y-2">
                <Skeleton className="h-10 w-3/4" />
                <Skeleton className="ml-auto h-10 w-2/3" />
              </div>
            )}

            {/* A failed history load is never "No messages yet" (S07). */}
            {!isLoading && isError && !messages && (
              <div className="space-y-2 py-8 text-center" role="alert">
                <p className="text-sm text-destructive-text">Couldn&apos;t load this conversation.</p>
                <Button type="button" variant="outline" size="sm" className="gap-1.5" disabled={isFetching} onClick={() => void refetch()}>
                  <RotateCw aria-hidden="true" className="h-3.5 w-3.5" />
                  Try again
                </Button>
              </div>
            )}

            {messages && !isError && items.length === 0 && (
              <p className="py-8 text-center text-xs text-muted-foreground">
                No messages yet — say hello.
              </p>
            )}

            {messages && messages.length > 0 && (
              <div className="pb-1 text-center text-xs text-muted-foreground">
                <div ref={startRef} aria-hidden="true" className="h-px" />
                <LiveAnnouncement>{isFetchingNextPage ? "Loading older messages…" : null}</LiveAnnouncement>
                {!isFetchingNextPage && isFetchNextPageError && (
                  <p role="alert" className="text-destructive-text">
                    Couldn&apos;t load older messages.{" "}
                    <button type="button" className="underline underline-offset-2" onClick={loadOlder}>Try again</button>
                  </p>
                )}
                {!isFetchingNextPage && !isFetchNextPageError && hasNextPage && (
                  <Button
                    type="button"
                    variant="ghost"
                    size="sm"
                    // The button goes while they load; the box keeps the keyboard's place in the conversation.
                    onClick={() => { keepPlace(); loadOlder(); }}
                  >
                    Load older messages
                  </Button>
                )}
                {!hasNextPage && <p>This is the start of your conversation.</p>}
              </div>
            )}

            {items.map((m, i) => {
              const previous = i > 0 ? items[i - 1] : undefined;
              const date = new Date(m.at);
              const newDay = !previous || dayKey(new Date(previous.at)) !== dayKey(date);
              return (
                <Fragment key={m.key}>
                  {newDay && <p className="my-3 text-center text-xs text-muted-foreground">{dayHeading(date, now)}</p>}
                  <MessageBubble
                    item={m}
                    from={m.mine ? "you" : name}
                    className={newDay ? undefined : previous.mine === m.mine ? "mt-1" : "mt-3"}
                    studioTimezone={studioTimezone}
                    target={m.id !== undefined && m.id === target?.messageId}
                    outlined={m.id !== undefined && m.id === outlined}
                    onTryAgain={(message) => { keepPlace(); void dispatch(sendAgain(message)); goToEnd(); }}
                    onDelete={(message) => { keepPlace(); dispatch(removeOutgoing(message.id)); }}
                    onRenewPhoto={renewPhoto}
                  />
                </Fragment>
              );
            })}
            {/* "At the end" allows for the last 24px, so a hair's breadth of scroll doesn't count as leaving it. */}
            {messages && <span ref={endRef} aria-hidden="true" className="pointer-events-none absolute bottom-0 left-0 h-6 w-px" />}
          </div>
        </div>

        {newCount > 0 && (
          <Button
            type="button"
            className="absolute bottom-2 left-1/2 h-11 -translate-x-1/2 gap-1.5 shadow-md"
            onClick={() => { goToEnd(); keepPlace(); }}
          >
            <ArrowDown aria-hidden="true" className="h-4 w-4" />
            {newCount === 1 ? "1 new message" : `${newCount} new messages`}
          </Button>
        )}
      </div>

      <LiveAnnouncement message={announcement} />

      <MessageComposer
        boxRef={textRef}
        recipient={name}
        draft={draft}
        onDraftChange={setDraft}
        photosEnabled={settings?.photosEnabled ?? false}
        onSend={(text, photos) => {
          setDraft("");
          void dispatch(sendInBackground({ conversationId, name, body: text, photos }));
          goToEnd();
        }}
        tools={!isClient && (
          <div className="flex flex-wrap">
            <SavedReplies boxRef={textRef} draft={draft} onInsert={insertReply} />
            {addNote}
          </div>
        )}
      />
    </div>
  );
}
