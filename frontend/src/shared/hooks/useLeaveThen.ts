import { useCallback, useEffect, useRef } from "react";
import { useNavigate } from "react-router-dom";

/** Longest wait for the page to go before `then` runs anyway (a move that never finishes must not keep a session). */
const LEAVE_WAIT_MS = 5_000;

/**
 * LEAVE-LANDS-ON-DISCOVER (21 Dec 2026): moves to `to`, and runs `then` once the calling component is gone, that is,
 * once the next page is on screen. For a change to the session that the page being left can't survive, such as
 * signing out.
 *
 * Why not straight after `navigate`: a page's code loads on demand (PAGES-ON-DEMAND), so the move takes a moment, and
 * even once the router has moved, React shows the new page in a transition. A sign-out is drawn before that
 * transition, on the old page, whose role guard (router.tsx, RoleGuard) then sends the visitor to sign-in instead.
 */
export function useLeaveThen(): (to: string, then: () => void | Promise<void>) => Promise<void> {
  const navigate = useNavigate();
  const gone = useRef<(() => void) | null>(null);

  // Only a real unmount settles a pending leave. React's development double run (mount, unmount, mount) happens before
  // anything can be pending.
  useEffect(() => () => { gone.current?.(); }, []);

  return useCallback(async (to: string, then: () => void | Promise<void>): Promise<void> => {
    const left = new Promise<void>((resolve) => {
      const timer = setTimeout(resolve, LEAVE_WAIT_MS);
      gone.current = () => { clearTimeout(timer); resolve(); };
    });
    await navigate(to, { replace: true });
    await left;
    await then();
  }, [navigate]);
}
