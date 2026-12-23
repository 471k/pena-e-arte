import { useState } from "react";
import { photoWords } from "./messagePhotos";
import type { ChatMessageResponse } from "./messaging.types";

const MAX_SPOKEN = 120;

/**
 * What a screen reader hears when the other person writes in the open conversation: "{name}: {text}", once. Silent on
 * opening, for older pages (they are added at the front) and for one's own messages.
 */
export function useArrivalAnnouncement(messages: ChatMessageResponse[] | undefined, myId: string | undefined, name: string): string {
  const lastId = messages ? (messages.at(-1)?.id ?? null) : undefined;
  const [heard, setHeard] = useState<{ lastId: string | null | undefined; text: string; turn: boolean }>(
    { lastId: undefined, text: "", turn: false },
  );
  // Adjusting state while rendering when an input changes (react.dev), so the words are there in the same render.
  if (messages && lastId !== heard.lastId) {
    const opening = heard.lastId === undefined;
    const since   = messages.slice(messages.findIndex((m) => m.id === heard.lastId) + 1);
    const arrived = opening ? undefined : since.filter((m) => m.senderUserId !== myId).at(-1);
    const text    = arrived && (arrived.body || photoWords(arrived.photoCount ?? 0));
    const words   = text && text.length > MAX_SPOKEN ? `${text.slice(0, MAX_SPOKEN)}…` : text;
    setHeard({ lastId, text: words ? `${name}: ${words}` : "", turn: !heard.turn });
  }
  // The same words twice ("ok", "ok") would leave the region's text unchanged, and it would stay silent.
  return heard.text && heard.turn ? `${heard.text}\u00a0` : heard.text;
}
