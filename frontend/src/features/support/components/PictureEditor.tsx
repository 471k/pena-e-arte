import { useId, useRef, useState, type KeyboardEvent, type PointerEvent, type ReactElement } from "react";
import { Loader2 } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/shared/components/ui/dialog";
import { UNREADABLE_IMAGE_MESSAGE, type PictureArea } from "@/shared/uploads/prepareImage";
import { cn } from "@/shared/utils/cn";
import {
  coverAround, coverBetween, growCover, moveCover, nextCover, resizeCover, whereCoverIs, WHOLE_PICTURE, type PicturePoint,
} from "../pictureCovers";
import { coverPicture } from "../supportPictures";
import type { PickedPicture } from "../usePictureAdder";

const STEP = 0.02;
/** Shorter than this in pixels, and it was a tap. */
const TAP = 6;
const ARROWS: Record<string, [number, number]> = { ArrowLeft: [-STEP, 0], ArrowRight: [STEP, 0], ArrowUp: [0, -STEP], ArrowDown: [0, STEP] };

interface Cover extends PictureArea {
  id: number;
}

/** What a finger or the mouse is doing: drawing a new cover, or moving one. */
interface Drag {
  from: PicturePoint;
  start: { x: number; y: number };
  moves: Cover | null;
}

interface PictureEditorProps {
  picture: PickedPicture;
  /** With the address of the covered picture. */
  onDone: (pictureUrl: string) => void;
  onClose: () => void;
}

/**
 * Covers what is private in a picture before it goes anywhere (SUPPORT-ASSISTANT 17.3, P11). The covers are solid and
 * painted into the picture here in the browser; the picture as it was picked is never uploaded.
 *
 * With a mouse or a finger: draw over something, tap to put a cover there, or drag a cover. With the keyboard, while the
 * picture or a cover has the focus: N, the arrows, Shift and the arrows, Delete. Every one of these has a button or a tap too.
 */
export function PictureEditor({ picture, onDone, onClose }: PictureEditorProps): ReactElement {
  const [covers, setCovers] = useState<Cover[]>([]);
  const [chosenId, setChosenId] = useState<number | null>(null);
  const [drawing, setDrawing] = useState<PictureArea | null>(null);
  const [isChecked, setIsChecked] = useState<boolean>(false);
  const [isBusy, setIsBusy] = useState<boolean>(false);
  const [error, setError] = useState<string | null>(null);
  const [said, setSaid] = useState<string>("");
  const stage = useRef<HTMLDivElement>(null);
  const drag = useRef<Drag | null>(null);
  const lastId = useRef<number>(0);
  const keysId: string = useId();

  const chosen: Cover | undefined = covers.find((c) => c.id === chosenId);
  const numberOf = (cover: Cover): number => covers.indexOf(cover) + 1;

  /** They said yes to the picture as it was, so each change asks again. */
  function change(next: Cover[], words: string): void {
    setCovers(next);
    setSaid(words);
    setIsChecked(false);
  }

  function add(area: PictureArea): void {
    lastId.current += 1;
    // It takes the focus itself when it appears.
    change([...covers, { ...area, id: lastId.current }], "Cover added");
    setChosenId(lastId.current);
  }

  function update(cover: Cover, area: PictureArea): void {
    change(covers.map((c) => (c === cover ? { ...area, id: c.id } : c)), `Cover ${numberOf(cover)}: ${whereCoverIs(area)}`);
  }

  function remove(cover: Cover): void {
    stage.current?.focus();
    change(covers.filter((c) => c !== cover), `Cover ${numberOf(cover)} removed`);
    setChosenId(null);
  }

  function coverEverything(): void {
    lastId.current += 1;
    change([{ ...WHOLE_PICTURE, id: lastId.current }], "The whole picture is covered");
    setChosenId(lastId.current);
  }

  function handleKey(e: KeyboardEvent): void {
    if (isBusy || e.ctrlKey || e.metaKey || e.altKey) return;
    if (e.key.toLowerCase() === "n") {
      e.preventDefault();
      add(nextCover(covers.length));
      return;
    }
    const cover: Cover | undefined = covers.find((c) => String(c.id) === (e.target as HTMLElement).dataset.cover);
    if (!cover) return;
    const arrow: [number, number] | undefined = ARROWS[e.key];
    if (arrow) {
      e.preventDefault(); // or the dialog scrolls
      update(cover, e.shiftKey ? resizeCover(cover, ...arrow) : moveCover(cover, ...arrow));
    } else if (e.key === "Delete" || e.key === "Backspace") {
      e.preventDefault();
      remove(cover);
    }
  }

  function pointAt(e: PointerEvent): PicturePoint {
    const { left, top, width, height } = stage.current!.getBoundingClientRect();
    return { x: (e.clientX - left) / width, y: (e.clientY - top) / height };
  }

  function handleDown(e: PointerEvent): void {
    if (isBusy || error !== null || e.button !== 0 || !e.isPrimary) return;
    const id: string | undefined = (e.target as HTMLElement).dataset.cover;
    const moves: Cover | null = covers.find((c) => String(c.id) === id) ?? null;
    drag.current = { from: pointAt(e), start: { x: e.clientX, y: e.clientY }, moves };
    stage.current?.setPointerCapture?.(e.pointerId);
    if (moves) setChosenId(moves.id);
  }

  function handleMove(e: PointerEvent): void {
    if (!drag.current) return;
    const { from, moves } = drag.current;
    const to: PicturePoint = pointAt(e);
    if (!moves) setDrawing(coverBetween(from, to));
    else setCovers((before) => before.map((c) => (c.id === moves.id ? { ...moveCover(moves, to.x - from.x, to.y - from.y), id: c.id } : c)));
  }

  function handleUp(e: PointerEvent): void {
    if (!drag.current) return;
    const { from, start, moves } = drag.current;
    drag.current = null;
    setDrawing(null);
    const isTap: boolean = Math.hypot(e.clientX - start.x, e.clientY - start.y) < TAP;
    if (moves) {
      if (!isTap) setIsChecked(false);
    } else {
      add(isTap ? coverAround(from) : resizeCover(coverBetween(from, pointAt(e)), 0, 0));
    }
  }

  function handleCancel(): void {
    drag.current = null;
    setDrawing(null);
  }

  async function handleDone(): Promise<void> {
    setIsBusy(true);
    try {
      onDone(await coverPicture(picture.file, covers));
    } catch (e) {
      setError(e instanceof Error ? e.message : UNREADABLE_IMAGE_MESSAGE);
      setIsBusy(false);
    }
  }

  return (
    <Dialog open onOpenChange={(open) => { if (!open) onClose(); }}>
      <DialogContent
        // A press beside it, or a line drawn over its edge, must not throw the covers away.
        onInteractOutside={(e) => e.preventDefault()}
        // As tall as the window, so it reaches the public pages' header, which lies above ordinary dialogs (z-100 over z-50).
        className={cn(
          "z-[1200] max-h-dvh max-w-2xl grid-cols-[minmax(0,1fr)] overflow-y-auto",
          "help-sheet:inset-0 help-sheet:max-w-none help-sheet:translate-x-0 help-sheet:translate-y-0 help-sheet:content-start",
          "help-sheet:rounded-none help-sheet:border-0 help-sheet:p-4",
        )}
      >
        <DialogHeader className="pr-6 text-left">
          <DialogTitle>Cover what&apos;s private</DialogTitle>
          <DialogDescription>
            Draw over names, contact details and anything else that&apos;s nobody&apos;s business. The covers become part of the picture before it
            leaves your device.
          </DialogDescription>
        </DialogHeader>

        <div
          ref={stage}
          role="application"
          aria-label="Your picture"
          aria-describedby={keysId}
          tabIndex={0}
          onKeyDown={handleKey}
          onPointerDown={handleDown}
          onPointerMove={handleMove}
          onPointerUp={handleUp}
          onPointerCancel={handleCancel}
          className="relative mx-auto w-fit max-w-full cursor-crosshair touch-none select-none border border-input focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
        >
          <img
            src={picture.url} alt="What you picked" draggable={false} className="block max-h-[50dvh] max-w-full"
            onError={() => setError(UNREADABLE_IMAGE_MESSAGE)}
          />
          {covers.map((cover) => (
            <button
              key={cover.id}
              type="button"
              // A new cover is what the next key is meant for.
              autoFocus
              data-cover={cover.id}
              aria-label={`Cover ${numberOf(cover)} of ${covers.length}`}
              onFocus={() => setChosenId(cover.id)}
              style={styleOf(cover)}
              className={cn(
                // The line around it is light and dark, so it shows on any picture. It isn't part of the picture.
                "absolute cursor-move bg-black outline-1 outline-white forced-color-adjust-none",
                cover.id === chosenId && "ring-4 ring-ring outline-2",
              )}
            />
          ))}
          {drawing && <span className="absolute bg-black forced-color-adjust-none" style={styleOf(drawing)} />}
        </div>
        <p role="status" className="sr-only">{said}</p>

        <div className="flex flex-wrap gap-2">
          <Tool onClick={() => add(nextCover(covers.length))} disabled={isBusy}>Add a cover</Tool>
          <Tool onClick={() => chosen && update(chosen, growCover(chosen, STEP))} disabled={isBusy || !chosen}>Bigger</Tool>
          <Tool onClick={() => chosen && update(chosen, growCover(chosen, -STEP))} disabled={isBusy || !chosen}>Smaller</Tool>
          <Tool onClick={() => chosen && remove(chosen)} disabled={isBusy || !chosen}>Remove</Tool>
          <Tool onClick={coverEverything} disabled={isBusy}>Cover everything</Tool>
        </div>
        <p id={keysId} className="text-xs text-muted-foreground help-sheet:sr-only">
          With the keyboard: N adds a cover, the arrows move it, Shift and the arrows change its size, Delete removes it, and Tab goes to the next one.
        </p>

        {error !== null && <p role="alert" className="text-sm text-destructive-text">{error}</p>}
        <label className="flex min-h-10 items-center gap-2 text-sm">
          <input type="checkbox" className="size-4 shrink-0" checked={isChecked} disabled={isBusy} onChange={(e) => setIsChecked(e.target.checked)} />
          I&apos;ve covered names, contact details and anything private
        </label>
        <div className="flex flex-wrap justify-end gap-2">
          <Button type="button" variant="outline" className="min-h-10" onClick={onClose}>Cancel</Button>
          <Button type="button" className="min-h-10" disabled={!isChecked || isBusy || error !== null} onClick={() => void handleDone()}>
            {isBusy && <Loader2 className="mr-1.5 h-4 w-4 animate-spin" aria-hidden="true" />}
            Add picture
          </Button>
        </div>
      </DialogContent>
    </Dialog>
  );
}

const percent = (share: number): string => `${share * 100}%`;
const styleOf = ({ x, y, width, height }: PictureArea) => ({ left: percent(x), top: percent(y), width: percent(width), height: percent(height) });

function Tool({ onClick, disabled, children }: { onClick: () => void; disabled: boolean; children: string }): ReactElement {
  return <Button type="button" variant="outline" size="sm" wrapLabel className="min-h-10" onClick={onClick} disabled={disabled}>{children}</Button>;
}
