import type { ReactElement } from "react";
import { useLocation } from "react-router-dom";
import { useAppSelector } from "@/app/hooks";
import { hasPublicHelp } from "../visitorPages";
import { AssistantHost } from "./AssistantHost";

/** The help button on the public pages, for visitors and for people who are signed in. The signed-in pages have theirs from HeaderActions. */
export function PublicAssistant(): ReactElement | null {
  const { pathname } = useLocation();
  const signedIn: boolean = useAppSelector((s) => s.auth.role !== null);
  return hasPublicHelp(pathname, signedIn) ? <AssistantHost tours={false} /> : null;
}
