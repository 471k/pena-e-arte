import { useId, useLayoutEffect, useRef, type ReactNode, type RefObject } from "react";
import { ImagePlus, Send } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Textarea } from "@/shared/components/ui/textarea";
import { LiveAnnouncement } from "@/shared/components/LiveAnnouncement";
import { useCoarsePointer } from "@/shared/hooks/useCoarsePointer";
import { cn } from "@/shared/utils/cn";
import { MAX_MESSAGE_LENGTH } from "../messageLimits";
import { photoWords, type ChosenPhoto } from "../messagePhotos";
import { useChosenPhotos } from "../useChosenPhotos";
import { ChosenPhotos } from "./ChosenPhotos";

const COUNT_FROM = 1800;

interface MessageComposerProps {
  boxRef: RefObject<HTMLTextAreaElement | null>;
  recipient: string;
  draft: string;
  onDraftChange: (draft: string) => void;
  /** Gets the text without the spaces around it. The box is emptied by the caller and never disabled. */
  onSend: (text: string, photos: ChosenPhoto[]) => void;
  /** Off where the studio's messages don't take photos: there is no button then. */
  photosEnabled: boolean;
  /** Under the box, at the start of the line. */
  tools?: ReactNode;
}

export function MessageComposer({ boxRef, recipient, draft, onDraftChange, onSend, photosEnabled, tools }: MessageComposerProps) {
  // On a touch screen Return adds a line, as in every phone's own messages app, and only the button sends (M7).
  const touch = useCoarsePointer();
  const hintId = useId();
  const countId = useId();
  const text = draft.trim();
  const { photos, preparing, error, add, remove, handOver } = useChosenPhotos();
  const fileRef = useRef<HTMLInputElement>(null);
  const photoButtonRef = useRef<HTMLButtonElement>(null);
  // Not while a photo is being made ready: it would stay behind.
  const canSend = (text.length > 0 || photos.length > 0) && text.length <= MAX_MESSAGE_LENGTH && !preparing;
  const showCount = draft.length >= COUNT_FROM;

  // Touch: one line that grows with the text, to five (the class's max-height), so the thread keeps the room.
  useLayoutEffect(() => {
    const box = boxRef.current;
    if (!box) return;
    box.style.height = "";
    if (touch) box.style.height = `${box.scrollHeight + box.offsetHeight - box.clientHeight}px`;
  }, [boxRef, draft, touch]);

  function send() {
    if (!canSend) return;
    onSend(text, handOver());
    // Clicking the button took the cursor away, and the button is disabled once the box is empty.
    boxRef.current?.focus();
  }

  return (
    <div className="space-y-1 border-t p-3">
      {photos.length > 0 && (
        <ChosenPhotos photos={photos} onRemove={(photo) => { remove(photo); photoButtonRef.current?.focus(); }} />
      )}
      {error && <p role="alert" className="text-xs text-destructive-text">{error}</p>}
      <LiveAnnouncement message={preparing ? "Preparing your photos…" : photos.length > 0 ? `${photoWords(photos.length)} added` : ""} />
      <div className="flex items-end gap-2">
        {photosEnabled && (
          <>
            {/* No `capture`: a phone then offers its camera and its photos, not the camera alone. */}
            <input
              ref={fileRef}
              type="file"
              multiple
              accept="image/jpeg,image/png,image/webp"
              className="hidden"
              onChange={(e) => {
                const picked = Array.from(e.target.files ?? []);
                e.target.value = ""; // so the same photo can be picked again after "Remove"
                void add(picked);
              }}
            />
            <Button
              ref={photoButtonRef}
              type="button"
              variant="ghost"
              size="icon"
              className="h-11 w-11 shrink-0"
              aria-label="Add photos"
              aria-busy={preparing}
              onClick={() => fileRef.current?.click()}
            >
              <ImagePlus aria-hidden="true" className={cn("h-5 w-5", preparing && "animate-pulse")} />
            </Button>
          </>
        )}
        <Textarea
          ref={boxRef}
          value={draft}
          onChange={(e) => onDraftChange(e.target.value)}
          // Named for the recipient, so the field itself says who will receive the text (S07).
          aria-label={`Message to ${recipient}`}
          aria-describedby={[!touch && hintId, showCount && countId].filter(Boolean).join(" ") || undefined}
          placeholder="Type a message…"
          rows={touch ? 1 : 2}
          maxLength={MAX_MESSAGE_LENGTH}
          className={cn("resize-none text-sm", touch && "min-h-11 max-h-[calc(5lh+1rem+2px)]")}
          onKeyDown={(e) => {
            // Enter while an accent or a suggestion is being composed picks it; it doesn't send.
            if (e.key !== "Enter" || e.shiftKey || touch || e.nativeEvent.isComposing) return;
            e.preventDefault();
            send();
          }}
        />
        <Button type="button" size="icon" className="h-11 w-11 shrink-0" disabled={!canSend} onClick={send} aria-label="Send message">
          <Send aria-hidden="true" className="h-4 w-4" />
        </Button>
      </div>
      {(tools || !touch || showCount) && (
        <div className="flex items-center justify-between gap-3 text-xs text-muted-foreground">
          {tools}
          {!touch && <p id={hintId}>Enter sends · Shift+Enter adds a new line</p>}
          {showCount && (
            <p id={countId} className="ml-auto tabular-nums">
              {draft.length.toLocaleString("en-GB")} of {MAX_MESSAGE_LENGTH.toLocaleString("en-GB")}
            </p>
          )}
        </div>
      )}
    </div>
  );
}
