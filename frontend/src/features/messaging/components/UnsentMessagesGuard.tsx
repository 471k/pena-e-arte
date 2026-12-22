import { useEffect, useRef } from "react";
import { useAppSelector } from "@/app/hooks";
import { letGoOfPhotos, type ChosenPhoto } from "../messagePhotos";

/** Closing the tab loses what wasn't sent, so the browser asks first. Moving between pages doesn't, and isn't stopped. */
export function UnsentMessagesGuard() {
  const outbox = useAppSelector((s) => s.outbox);
  const unsent = outbox.length > 0;
  // Sent, deleted or signed out: whichever way a message left the outbox, its files aren't needed any more.
  const held = useRef<ChosenPhoto[]>([]);
  useEffect(() => {
    const photos = outbox.flatMap((m) => m.photos);
    const still = new Set(photos.map((p) => p.url));
    letGoOfPhotos(held.current.filter((p) => !still.has(p.url)));
    held.current = photos;
  }, [outbox]);
  useEffect(() => {
    if (!unsent) return;
    const ask = (e: BeforeUnloadEvent): void => { e.preventDefault(); e.returnValue = ""; };
    window.addEventListener("beforeunload", ask);
    return () => window.removeEventListener("beforeunload", ask);
  }, [unsent]);
  return null;
}
