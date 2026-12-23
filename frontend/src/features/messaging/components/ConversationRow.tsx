import { Avatar, AvatarFallback } from "@/shared/components/ui/avatar";
import { Badge } from "@/shared/components/ui/badge";
import { InitialsGlyph } from "@/shared/components/InitialsGlyph";
import { cn } from "@/shared/utils/cn";
import type { ConversationResponse } from "../messaging.types";
import { isUnread } from "../conversationFilters";
import { initials } from "../initials";
import { rowDate } from "../messageDates";
import { photoWords } from "../messagePhotos";
import { roleLabel } from "../roleLabel";
import { MessageAppointmentLabel } from "./MessageAppointmentLabel";

interface ConversationRowProps {
  id: string;
  conversation: ConversationResponse;
  selected: boolean;
  now: Date;
  /** Undefined until it has loaded: the appointment label waits for it. */
  studioTimezone: string | undefined;
  /** The text of a message to them that wasn't sent: it takes the place of the last message. */
  notSent?: string;
  onOpen: () => void;
}

/** One conversation in the list. Its own words are its name, so nothing on the row is missing from what is read out. */
export function ConversationRow({ id, conversation: c, selected, now, studioTimezone, notSent, onOpen }: ConversationRowProps) {
  const unread = isUnread(c);
  return (
    <button
      id={id}
      type="button"
      onClick={onOpen}
      aria-current={selected ? "true" : undefined}
      className={cn(
        "flex w-full items-center gap-3 border-b px-4 py-3 text-left transition-colors",
        "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring",
        selected
          // Not by colour alone: a bar on the inner edge, and an outline where the system draws the colours.
          ? "bg-muted shadow-[inset_3px_0_0_var(--color-primary)] forced-colors:outline-2 forced-colors:-outline-offset-2"
          : "hover:bg-muted/50",
      )}
    >
      <Avatar className="h-9 w-9">
        <AvatarFallback className={cn(selected && "bg-background")}>
          <InitialsGlyph initials={initials(c.otherDisplayName)} />
        </AvatarFallback>
      </Avatar>
      {/* The spaces between the parts are real text: flex and block layout draw none, and the row is read as one line. */}
      <span className="block min-w-0 flex-1">
        <span className="flex items-baseline gap-1.5">
          <span className={cn("truncate text-sm", unread ? "font-semibold" : "font-medium")}>{c.otherDisplayName}</span>{" "}
          <span className="shrink-0 text-xs text-muted-foreground">{roleLabel(c.otherRole)}{c.isClosed && " · Closed"}</span>
        </span>{" "}
        {notSent === undefined ? (
          <span className={cn("block truncate text-xs", unread ? "font-medium text-foreground" : "text-muted-foreground")}>
            {c.lastMessageFromMe && "You: "}
            {c.lastMessagePreview || (c.lastMessagePhotoCount ? photoWords(c.lastMessagePhotoCount) : "No messages yet")}
          </span>
        ) : (
          <span className="block truncate text-xs text-destructive-text">Not sent: {notSent}</span>
        )}{" "}
        {/* Which appointment the last message is about. */}
        {c.lastMessageAppointment && studioTimezone && notSent === undefined && (
          <MessageAppointmentLabel label={c.lastMessageAppointment} studioTimezone={studioTimezone} asLink={false} className="mt-1" />
        )}
      </span>{" "}
      {/* One column for the date and the count, so the dates line up with and without a count. */}
      <span className="flex shrink-0 flex-col items-end gap-1 self-start pt-0.5">
        {c.lastMessageAt && <span className="text-xs text-muted-foreground">{rowDate(c.lastMessageAt, now)}</span>}{" "}
        {c.unreadCount > 0 ? (
          <>
            <Badge aria-hidden="true" className="h-5 min-w-5 justify-center px-1">{c.unreadCount > 9 ? "9+" : c.unreadCount}</Badge>
            <span className="sr-only">{c.unreadCount} unread</span>
          </>
        ) : unread && (
          <>
            <span aria-hidden="true" className="m-1 h-2.5 w-2.5 rounded-full bg-primary forced-colors:bg-[Highlight]" />
            <span className="sr-only">Marked as unread</span>
          </>
        )}
      </span>
    </button>
  );
}
