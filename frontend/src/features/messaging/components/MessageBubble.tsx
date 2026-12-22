import { useId } from "react";
import { Button } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";
import { messageTime } from "../messageDates";
import { photoWords } from "../messagePhotos";
import type { OutgoingMessage } from "../outboxSlice";
import type { ThreadItem } from "../threadItems";
import { MessageAppointmentLabel } from "./MessageAppointmentLabel";
import { MessagePhotos } from "./MessagePhotos";
import { MessageText } from "./MessageText";

interface MessageBubbleProps {
  item: ThreadItem;
  /** Who wrote it, for the names of its photos. */
  from: string;
  /** The space above it: less to a message of the same person. */
  className?: string;
  /** Undefined until it has loaded: the appointment label waits for it. */
  studioTimezone: string | undefined;
  /** A search led here: it can take the keyboard's place, and is outlined for a moment. */
  target?: boolean;
  outlined?: boolean;
  onTryAgain: (message: OutgoingMessage) => void;
  onDelete: (message: OutgoingMessage) => void;
  /** Reads the conversation again for a photo's new address. */
  onRenewPhoto: (photoId: string) => Promise<string | undefined>;
}

export function MessageBubble({
  item: m, from, className, studioTimezone, target, outlined, onTryAgain, onDelete, onRenewPhoto,
}: MessageBubbleProps) {
  const textId = useId();
  const unsent = m.outgoing?.status === "unanswered" || m.outgoing?.status === "refused" ? m.outgoing : undefined;
  return (
    <div data-message-id={m.id} tabIndex={target ? -1 : undefined} className={cn("focus:outline-hidden", className)}>
      {m.label && studioTimezone && (
        <div className={cn("flex max-w-[75%] py-1", m.mine ? "ml-auto justify-end" : "justify-start")}>
          <MessageAppointmentLabel label={m.label} studioTimezone={studioTimezone} asLink />
        </div>
      )}
      <div
        className={cn(
          "flow-root w-fit max-w-[75%] rounded-md px-3 py-2 text-sm wrap-anywhere",
          m.mine && "ml-auto",
          unsent ? "border border-destructive-text" : m.mine ? "bg-primary text-primary-foreground" : "bg-muted",
          outlined && "outline-2 outline-offset-2 outline-ring",
        )}
      >
        {m.photoCount > 0 && <MessagePhotos photos={m.photos} count={m.photoCount} from={from} onRenew={onRenewPhoto} />}
        <p id={textId} className="whitespace-pre-wrap">
          {m.body ? <MessageText text={m.body} /> : <span className="sr-only">{photoWords(m.photoCount)}</span>}{" "}
          {/* Floated: it ends the last line when there is room for it there, and starts a new one when not. */}
          <span className={cn("float-right mt-0.5 ml-2 text-xs", (!m.mine || unsent) && "text-muted-foreground")}>
            {m.outgoing && !unsent ? "Sending…" : messageTime(m.at)}
          </span>
        </p>
      </div>
      {m.read && <p className="mt-1 text-right text-xs text-muted-foreground">Read</p>}
      {unsent && (
        <div className="ml-auto flex max-w-[75%] flex-wrap items-center justify-end gap-x-1 text-xs">
          <p className="text-destructive-text">Not sent{unsent.reason ? `: ${unsent.reason}` : ""}</p>
          {unsent.status === "unanswered" && (
            <Button type="button" variant="ghost" size="sm" className="pointer-coarse:h-11" aria-describedby={textId} onClick={() => onTryAgain(unsent)}>
              Try again
            </Button>
          )}
          <Button type="button" variant="ghost" size="sm" className="pointer-coarse:h-11" aria-describedby={textId} onClick={() => onDelete(unsent)}>
            Delete
          </Button>
        </div>
      )}
    </div>
  );
}
