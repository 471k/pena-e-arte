import { useEffect, useState } from "react";

const MINUTE_MS = 60_000;
// Ticks land just after the minute turns, so "closes 18:00" never reads the clock a hair before 18:00.
const AFTER_BOUNDARY_MS = 50;

/**
 * The current time, read again once a minute and whenever the tab comes back into view: a hidden tab's timers are
 * throttled or stopped, and someone who returns the next morning must not read last night's "Open until 18:00". Timers and a
 * DOM event, no data fetching: the approved kind of effect.
 */
export function useMinuteNow(): Date {
  const [now, setNow] = useState<Date>(() => new Date());

  useEffect(() => {
    let timer: ReturnType<typeof setTimeout>;
    const schedule = (): void => {
      timer = setTimeout(() => {
        setNow(new Date());
        schedule();
      }, MINUTE_MS - (Date.now() % MINUTE_MS) + AFTER_BOUNDARY_MS);
    };
    const onVisible = (): void => {
      if (document.visibilityState === "visible") setNow(new Date());
    };
    schedule();
    document.addEventListener("visibilitychange", onVisible);
    return () => {
      clearTimeout(timer);
      document.removeEventListener("visibilitychange", onVisible);
    };
  }, []);

  return now;
}
