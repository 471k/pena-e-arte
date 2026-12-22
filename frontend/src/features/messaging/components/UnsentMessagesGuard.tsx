import { useEffect } from "react";
import { useAppSelector } from "@/app/hooks";

/** Closing the tab loses what wasn't sent, so the browser asks first. Moving between pages doesn't, and isn't stopped. */
export function UnsentMessagesGuard() {
  const unsent = useAppSelector((s) => s.outbox.length > 0);
  useEffect(() => {
    if (!unsent) return;
    const ask = (e: BeforeUnloadEvent): void => { e.preventDefault(); e.returnValue = ""; };
    window.addEventListener("beforeunload", ask);
    return () => window.removeEventListener("beforeunload", ask);
  }, [unsent]);
  return null;
}
