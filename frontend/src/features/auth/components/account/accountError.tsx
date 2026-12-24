import type { ReactNode } from "react";
import type { StatusMessageKind } from "@/shared/components/ui/status-message";
import { apiErrorBody } from "@/shared/utils/apiError";
import { tryAgainLater } from "../../tryAgainLater";
import { ACCOUNT_COPY } from "./accountCopy";

export interface AccountMessage { kind: StatusMessageKind; text: ReactNode; refused: boolean }

const RESET = "reset your password";

/** The API's sentence after wrong passwords ends in "or reset your password": on the sign-in page those words are a link. */
function withResetLink(text: string, link: ((words: string) => ReactNode) | undefined): ReactNode {
  const at = text.indexOf(RESET);
  if (!link || at < 0) return text;
  return <>{text.slice(0, at)}{link(RESET)}{text.slice(at + RESET.length)}</>;
}

/**
 * What to say when the API didn't do what a form asked. `refused` is the API's own no (a 4xx): the caller's words are
 * shown for it, or the API's message when the caller has none. An answer that isn't JSON (a proxy's error page during a
 * deploy) is our fault, not the person's connection.
 */
export function accountError(error: unknown, whenRefused?: ReactNode, resetLink?: (words: string) => ReactNode): AccountMessage {
  const body = apiErrorBody(error);
  const wait = tryAgainLater(error);
  if (wait) return { kind: "wait", text: withResetLink(wait, resetLink), refused: false };
  if (body?.status === "FETCH_ERROR" || body?.status === "TIMEOUT_ERROR") return { kind: "error", text: ACCOUNT_COPY.offline, refused: false };
  if (typeof body?.status !== "number" || body.status >= 500) return { kind: "error", text: ACCOUNT_COPY.serverFault, refused: false };
  return { kind: "error", text: whenRefused ?? body.message ?? body.detail ?? ACCOUNT_COPY.serverFault, refused: true };
}
