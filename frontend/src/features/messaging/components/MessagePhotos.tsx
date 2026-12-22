import { useRef, useState, type KeyboardEvent } from "react";
import { ChevronLeft, ChevronRight } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogTitle } from "@/shared/components/ui/dialog";
import { cn } from "@/shared/utils/cn";
import type { MessagePhoto } from "../messaging.types";

type RenewPhoto = (photoId: string) => Promise<string | undefined>;

interface MessagePhotosProps {
  /** Undefined while the server hasn't said where they are: it does when the conversation is read, not when it is sent. */
  photos: MessagePhoto[] | undefined;
  count: number;
  /** Whose they are, as in "Open photo 1 of 3 from Ana". */
  from: string;
  /** Reads the conversation again and answers with the photo's new address. */
  onRenew: RenewPhoto;
}

/** The photos of one message: up to three squares in a row, and each opens whole. */
export function MessagePhotos({ photos, count, from, onRenew }: MessagePhotosProps) {
  const [open, setOpen] = useState(false);
  const [at, setAt] = useState(0);
  const squaresRef = useRef<HTMLDivElement>(null);
  const shown = photos?.length ?? count;
  const missing = count - shown;
  const nameOf = (i: number): string => `photo ${i + 1} of ${shown} from ${from}`;

  return (
    <>
      {shown > 0 && (
        <div
          ref={squaresRef}
          className="mb-1 grid gap-1"
          style={{ gridTemplateColumns: `repeat(${Math.min(shown, 3)}, minmax(0, 150px))` }}
        >
          {photos
            ? photos.map((photo, i) => (
              <button
                key={photo.id}
                type="button"
                aria-label={`Open ${nameOf(i)}`}
                className="aspect-square overflow-hidden rounded-sm bg-background text-foreground focus-visible:outline-hidden
                           focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 focus-visible:ring-offset-background"
                onClick={() => { setAt(i); setOpen(true); }}
              >
                <Picture photo={photo} alt="" className="h-full w-full object-cover" onRenew={onRenew} />
              </button>
            ))
            : Array.from({ length: shown }, (_, i) => <span key={i} className="aspect-square rounded-sm bg-background/50" />)}
        </div>
      )}
      {missing > 0 && (
        <p className="mb-1 text-xs">
          {missing === 1 ? "This photo is" : "These photos are"} no longer kept. Photos in messages are deleted after 12 months.
        </p>
      )}
      {photos && photos.length > 0 && (
        <PhotoDialog
          open={open}
          photos={photos}
          // A photo can go while the dialog is open.
          at={Math.min(at, photos.length - 1)}
          nameOf={nameOf}
          onMove={setAt}
          onClose={() => setOpen(false)}
          onClosed={() => squaresRef.current?.querySelectorAll("button")[at]?.focus()}
          onRenew={onRenew}
        />
      )}
    </>
  );
}

interface PhotoDialogProps {
  open: boolean;
  photos: MessagePhoto[];
  at: number;
  nameOf: (i: number) => string;
  onMove: (to: number) => void;
  onClose: () => void;
  onClosed: () => void;
  onRenew: RenewPhoto;
}

function PhotoDialog({ open, photos, at, nameOf, onMove, onClose, onClosed, onRenew }: PhotoDialogProps) {
  const many = photos.length > 1;
  // Round and round, so neither button is ever switched off under the finger or the keyboard.
  const move = (by: number): void => onMove((at + by + photos.length) % photos.length);
  function handleKeyDown(e: KeyboardEvent): void {
    if (many && e.key === "ArrowLeft") move(-1);
    if (many && e.key === "ArrowRight") move(1);
  }
  const name = nameOf(at);
  return (
    <Dialog open={open} onOpenChange={(next) => { if (!next) onClose(); }}>
      <DialogContent
        className="max-w-4xl gap-3 p-4"
        onKeyDown={handleKeyDown}
        // Radix gives the focus back to a trigger only, and these squares aren't one.
        onCloseAutoFocus={(e) => { e.preventDefault(); onClosed(); }}
      >
        <DialogTitle className="pr-8 text-sm font-medium" aria-live="polite">{name[0].toUpperCase() + name.slice(1)}</DialogTitle>
        <DialogDescription className="sr-only">
          {many ? "The left and right arrow keys show the other photos." : "The whole photo."}
        </DialogDescription>
        {/* One height for all of them, so the buttons stay where they are. */}
        <div className="flex h-[min(700px,calc(100dvh-11rem))] min-h-32 items-center justify-center">
          <Picture
            key={photos[at].id}
            photo={photos[at]}
            alt={name[0].toUpperCase() + name.slice(1)}
            className="h-auto max-h-full w-auto max-w-full"
            onRenew={onRenew}
          />
        </div>
        {many && (
          <div className="flex justify-center gap-2">
            <Button type="button" variant="outline" size="icon" className="h-11 w-11" aria-label="Previous photo" onClick={() => move(-1)}>
              <ChevronLeft aria-hidden="true" className="h-5 w-5" />
            </Button>
            <Button type="button" variant="outline" size="icon" className="h-11 w-11" aria-label="Next photo" onClick={() => move(1)}>
              <ChevronRight aria-hidden="true" className="h-5 w-5" />
            </Button>
          </div>
        )}
      </DialogContent>
    </Dialog>
  );
}

/**
 * One picture. It keeps the address it started with for as long as that works: every time the conversation is read the
 * server signs a new one for the same file, and following it would fetch the picture again with each new message. When it
 * has run out, the conversation is read again, once.
 */
function Picture({ photo, alt, className, onRenew }: { photo: MessagePhoto; alt: string; className: string; onRenew: RenewPhoto }) {
  const [url, setUrl] = useState(photo.url);
  const [state, setState] = useState<"first" | "renewed" | "failed">("first");

  async function handleError(): Promise<void> {
    const fresh = state === "first" ? await onRenew(photo.id) : undefined;
    if (fresh) setUrl(fresh);
    setState(fresh ? "renewed" : "failed");
  }

  if (state === "failed") {
    return <span className={cn("grid place-items-center p-1 text-center text-xs", !alt && "h-full")}>Couldn&apos;t load this photo.</span>;
  }
  return (
    <img
      src={url}
      alt={alt}
      width={photo.width}
      height={photo.height}
      loading="lazy"
      className={className}
      onError={() => void handleError()}
    />
  );
}
