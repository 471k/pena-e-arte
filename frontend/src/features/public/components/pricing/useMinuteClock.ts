import { useEffect, useState } from "react";

const MINUTE_MS: number = 60_000;
// Ticks land 50 ms after the minute boundary, so a tick never reads the clock a hair before an offer's end.
const AFTER_BOUNDARY_MS: number = 50;

/**
 * The current instant (ms), re-read once a minute, aligned to the minute, for as long as `until` (ISO 8601, UTC)
 * is still ahead. With `until` null, or once it has passed, nothing ticks. LP2 phase 5: drives the launch-offer
 * countdown, and makes the struck prices drop at the offer's end without a reload. A timer, not data fetching:
 * the approved kind of effect. Cleared on unmount.
 */
export function useMinuteClock(until: string | null): number {
  const [now, setNow] = useState<number>(() => Date.now());

  useEffect(() => {
    if (until === null) return undefined;
    const end = Date.parse(until);
    if (!Number.isFinite(end) || Date.now() > end + MINUTE_MS) return undefined;

    let interval: ReturnType<typeof setInterval> | undefined;
    const stop = (): void => {
      if (interval !== undefined) clearInterval(interval);
      interval = undefined;
    };
    const tick = (): void => {
      const t = Date.now();
      setNow(t);
      if (t >= end) stop();
    };
    const align = setTimeout(() => {
      tick();
      if (Date.now() < end) interval = setInterval(tick, MINUTE_MS);
    }, MINUTE_MS - (Date.now() % MINUTE_MS) + AFTER_BOUNDARY_MS);

    return () => {
      clearTimeout(align);
      stop();
    };
  }, [until]);

  return now;
}
