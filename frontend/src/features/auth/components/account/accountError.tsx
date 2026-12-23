import type { ReactNode } from "react";
import type { StatusMessageKind } from "@/shared/components/ui/status-message";
import { apiErrorBody } from "@/shared/utils/apiError";
import { ACCOUNT_COPY } from "./accountCopy";

export interface AccountMessage { kind: StatusMessageKind; text: ReactNode; refused: boolean }

/**
 * What to say when the API didn't do what a form asked. `refused` is the API's own no (a 4xx): the caller's words are
 * shown for it, or the API's message when the caller has none. An answer that isn't JSON (a proxy's error page during a
 * deploy) is our fault, not the person's connection.
 */
export function accountError(error: unknown, whenRefused?: ReactNode): AccountMessage {
  const body = apiErrorBody(error);
  if (body?.status === 429) return { kind: "wait", text: ACCOUNT_COPY.tooManyTries, refused: false };
  if (body?.status === "FETCH_ERROR" || body?.status === "TIMEOUT_ERROR") return { kind: "error", text: ACCOUNT_COPY.offline, refused: false };
  if (typeof body?.status !== "number" || body.status >= 500) return { kind: "error", text: ACCOUNT_COPY.serverFault, refused: false };
  return { kind: "error", text: whenRefused ?? body.message ?? body.detail ?? ACCOUNT_COPY.serverFault, refused: true };
}
