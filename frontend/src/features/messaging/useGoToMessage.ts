import { useEffect, useLayoutEffect, useRef, useState } from "react";
import { toast } from "sonner";

/** A message somebody chose in the search. `times` goes up with every choice, so choosing the same one again goes there again. */
export interface MessageTarget { messageId: string; times: number }

const MAX_PAGES  = 20;
const OUTLINE_MS = 2_500;

/**
 * Takes an open conversation to one message: loads older pages until it is there, shows it in the middle and outlines
 * it for a moment. After 20 pages it stops at the newest message and says so.
 */
export function useGoToMessage({ target, ids, pages, hasMore, busy, failed, loadOlder, goTo }: {
  target:    MessageTarget | undefined;
  /** The messages on the page; undefined until the first page has loaded. */
  ids:       string[] | undefined;
  pages:     number;
  hasMore:   boolean;
  busy:      boolean;
  failed:    boolean;
  loadOlder: () => void;
  /** Shows the message and gives it the keyboard's place. */
  goTo:      (messageId: string) => void;
}) {
  const [stoppedAt, setStoppedAt] = useState<{ times: number; failed: boolean }>({ times: 0, failed: false });
  const [outlineOver, setOutlineOver] = useState(0);

  const times   = target?.times ?? 0;
  const stopped = stoppedAt.times === times;
  const found   = target !== undefined && !stopped && (ids?.includes(target.messageId) ?? false);
  const looking = target !== undefined && !stopped && !found;
  // Adjusting state while rendering when an input changes (react.dev).
  if (looking && ids && !busy && (failed || !hasMore || pages >= MAX_PAGES)) setStoppedAt({ times, failed });

  useEffect(() => {
    if (looking && ids && !busy && hasMore && !failed && pages < MAX_PAGES) loadOlder();
  }, [looking, ids, busy, hasMore, failed, pages, loadOlder]);

  // A page that couldn't be loaded says so itself, at the top of the conversation.
  useEffect(() => {
    if (stoppedAt.times > 0 && !stoppedAt.failed) toast.info("That message is further back. Scroll up to find it.");
  }, [stoppedAt]);

  // Before the paint: nobody sees the end of the conversation first when the message is already there.
  const wentTo = useRef(0);
  const messageId = target?.messageId;
  useLayoutEffect(() => {
    if (!found || !messageId || wentTo.current === times) return;
    wentTo.current = times;
    goTo(messageId);
  }, [found, messageId, times, goTo]);

  const outlined = found && outlineOver !== times ? messageId : undefined;
  useEffect(() => {
    if (!outlined) return;
    const timer = setTimeout(() => setOutlineOver(times), OUTLINE_MS);
    return () => clearTimeout(timer);
  }, [outlined, times]);

  return { looking, outlined };
}
