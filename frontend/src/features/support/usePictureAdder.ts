import { useEffect, useRef, useState, type ClipboardEvent, type DragEvent, type HTMLAttributes } from "react";
import { ACCEPTED_IMAGE_TYPES } from "@/shared/hooks/useCategorizedImageUpload";
import { UNREADABLE_IMAGE_MESSAGE } from "@/shared/uploads/prepareImage";
import { FILE_TOO_LARGE_MESSAGE, isTooLarge } from "@/shared/uploads/uploadLimits";

/** A picture as it was picked. It is only ever shown in the editor: what leaves the browser is drawn again. */
export interface PickedPicture {
  file: File;
  url: string;
}

export interface PictureAdder {
  picked: PickedPicture | null;
  /** What was wrong with the last one. */
  problem: string | null;
  /** A file is being dragged over the area. */
  isOver: boolean;
  pick: (files: File[]) => void;
  close: () => void;
  /** For the element that takes a pasted or dropped picture. */
  area: Pick<HTMLAttributes<HTMLElement>, "onPaste" | "onDragOver" | "onDragLeave" | "onDrop">;
}

/**
 * A picture by button, paste or drag and drop, on its way to the editor.
 * @param isOn Pictures are switched on.
 * @param full What to say when there is no room for another one.
 */
export function usePictureAdder(isOn: boolean, full: string | null = null): PictureAdder {
  const [picked, setPicked] = useState<PickedPicture | null>(null);
  const [problem, setProblem] = useState<string | null>(null);
  const [isOver, setIsOver] = useState<boolean>(false);

  // Closing the window with the editor open leaves the picture too.
  const latest = useRef<PickedPicture | null>(null);
  useEffect(() => { latest.current = picked; });
  useEffect(() => () => { if (latest.current) URL.revokeObjectURL(latest.current.url); }, []);

  function pick(files: File[]): void {
    const file: File | undefined = files[0];
    if (!file || picked) return;
    const refusal: string | null = full ?? (!ACCEPTED_IMAGE_TYPES[file.type] ? UNREADABLE_IMAGE_MESSAGE : isTooLarge(file) ? FILE_TOO_LARGE_MESSAGE : null);
    setProblem(refusal ?? (files.length > 1 ? "One at a time. Here's the first one." : null));
    if (refusal === null) setPicked({ file, url: URL.createObjectURL(file) });
  }

  function close(): void {
    if (picked) URL.revokeObjectURL(picked.url);
    setPicked(null);
  }

  function handlePaste(e: ClipboardEvent): void {
    const files: File[] = [...e.clipboardData.files];
    // A copied cell or paragraph comes as text and as a picture of it: the text is what they mean.
    if (files.length === 0 || e.clipboardData.getData("text/plain") !== "") return;
    e.preventDefault();
    pick(files);
  }

  function handleDragOver(e: DragEvent): void {
    if (!e.dataTransfer.types.includes("Files")) return;
    e.preventDefault();
    setIsOver(true);
  }

  function handleDragLeave(e: DragEvent): void {
    if (!(e.relatedTarget instanceof Node && e.currentTarget.contains(e.relatedTarget))) setIsOver(false);
  }

  function handleDrop(e: DragEvent): void {
    setIsOver(false);
    if (e.dataTransfer.files.length === 0) return;
    e.preventDefault(); // or the browser opens the picture in place of the page
    pick([...e.dataTransfer.files]);
  }

  return {
    picked, problem, isOver, pick, close,
    area: isOn ? { onPaste: handlePaste, onDragOver: handleDragOver, onDragLeave: handleDragLeave, onDrop: handleDrop } : {},
  };
}
