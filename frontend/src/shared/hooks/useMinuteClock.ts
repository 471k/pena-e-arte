import { useEffect, useState } from "react";

const MINUTE_MS = 60_000;

/**
 * The time now, updated once a minute on the minute (REDESIGN-INK P3/P4: the needle and the now-line). One timer at a
 * time, cleared on unmount. A clock, not a data fetch: nothing is requested.
 */
export function useMinuteClock(): Date {
  const [now, setNow] = useState<Date>(() => new Date());
  useEffect(() => {
    let timer: number | undefined;
    const schedule = (): void => {
      // A few ms past the minute, so the new minute has certainly begun.
      timer = window.setTimeout(() => {
        setNow(new Date());
        schedule();
      }, MINUTE_MS - (Date.now() % MINUTE_MS) + 20);
    };
    schedule();
    return () => window.clearTimeout(timer);
  }, []);
  return now;
}
