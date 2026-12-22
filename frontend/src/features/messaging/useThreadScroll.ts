import { useCallback, useEffect, useLayoutEffect, useRef, useState } from "react";

/**
 * Where a conversation stands in its scrolling box (MESSAGES-PAGE step 2).
 *
 * - It follows the end: opened at the newest message before the first paint, and kept there while messages, labels or
 *   an on-screen keyboard change its height.
 * - Once the reader has scrolled up it follows them instead: whatever is added or removed ABOVE the first loaded message
 *   moves the box by the same amount, so the line being read stays where it is. `overflow-anchor: none` on the box keeps
 *   the browser from correcting a second time (Safari never does, so the code has to).
 * - "At the end" is the last element being visible in the WINDOW, not only in the box, because it decides what counts as
 *   read: a page scrolled away from the end, on a very short window, has not shown the message.
 *
 * Scroll position and observers are browser state, so effects are the right tool here; no data is fetched in them.
 */
export function useThreadScroll({ ready, lastId, canLoadOlder, loadOlder }: {
  /** The messages are on the page (true for a conversation with none). */
  ready: boolean;
  lastId: string | undefined;
  canLoadOlder: boolean;
  loadOlder: () => void;
}) {
  const boxRef     = useRef<HTMLDivElement>(null);
  const contentRef = useRef<HTMLDivElement>(null);
  const startRef   = useRef<HTMLDivElement>(null);
  const endRef     = useRef<HTMLSpanElement>(null);
  const following  = useRef(true);
  const firstSeen  = useRef<{ id: string; top: number } | null>(null);
  const newestId   = useRef<string | undefined>(undefined);
  const [atEnd, setAtEnd] = useState(false);
  const [jumps, setJumps] = useState(0);
  /** The newest message when the reader left the end: later ones are the new ones. */
  const [leftAt, setLeftAt] = useState<string | undefined>(undefined);

  const settle = useCallback(() => {
    const box = boxRef.current;
    if (!box) return;
    const messages = Array.from(box.querySelectorAll<HTMLElement>("[data-message-id]"));
    if (following.current) {
      box.scrollTop = box.scrollHeight;
    } else if (firstSeen.current) {
      const { id, top } = firstSeen.current;
      const same = messages.find((el) => el.dataset.messageId === id);
      if (same && same.offsetTop !== top) box.scrollTop += same.offsetTop - top;
    }
    const first = messages[0];
    firstSeen.current = first?.dataset.messageId ? { id: first.dataset.messageId, top: first.offsetTop } : null;
  }, []);

  // After every render, before the paint: any of them may have changed the height.
  useLayoutEffect(() => {
    newestId.current = lastId;
    settle();
  });

  useEffect(() => {
    const box = boxRef.current;
    const content = contentRef.current;
    if (!box || !content) return;
    const sizes = new ResizeObserver(settle);
    sizes.observe(box);
    sizes.observe(content);
    return () => sizes.disconnect();
  }, [settle]);

  useEffect(() => {
    const end = endRef.current;
    if (!ready || !end) return;
    const observer = new IntersectionObserver((entries) => {
      const visible = entries[entries.length - 1].isIntersecting;
      following.current = visible;
      setAtEnd(visible);
      if (!visible) setLeftAt(newestId.current);
    });
    observer.observe(end);
    return () => observer.disconnect();
  }, [ready, jumps]);

  useEffect(() => {
    const start = startRef.current;
    if (!canLoadOlder || !start) return;
    // A new observer reports once at the start, so a page too short to fill the box loads the next one too.
    const observer = new IntersectionObserver((entries) => {
      if (entries[entries.length - 1].isIntersecting) loadOlder();
    });
    observer.observe(start);
    return () => observer.disconnect();
  }, [canLoadOlder, loadOlder]);

  /** To the newest message, and on following it from here. */
  const goToEnd = useCallback(() => {
    following.current = true;
    settle();
  }, [settle]);

  /** To one message, in the middle, where the keyboard goes too. A new observer says whether the end can be seen from there. */
  const goTo = useCallback((messageId: string) => {
    const message = Array.from(boxRef.current?.querySelectorAll<HTMLElement>("[data-message-id]") ?? [])
      .find((el) => el.dataset.messageId === messageId);
    if (!message) return;
    following.current = false;
    message.scrollIntoView({ block: "center" });
    message.focus({ preventScroll: true });
    setAtEnd(false);
    setJumps((n) => n + 1);
  }, []);

  return { boxRef, contentRef, startRef, endRef, atEnd, following, leftAt, goToEnd, goTo };
}
