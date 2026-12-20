import { useEffect, useState } from "react";

/** True once the component has been on the page for `ms`. */
export function useElapsed(ms: number): boolean {
  const [elapsed, setElapsed] = useState<boolean>(false);
  // Acceptable useEffect: a timer.
  useEffect(() => {
    const timer = setTimeout(() => setElapsed(true), ms);
    return () => clearTimeout(timer);
  }, [ms]);
  return elapsed;
}
