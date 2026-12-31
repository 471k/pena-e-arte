import { apiErrorBody } from "@/shared/utils/apiError";
import { ACCOUNT_COPY } from "./components/account/accountCopy";

/** The API's codes for "not yet" whose sentence says how long to wait: after wrong passwords or codes, and for an email that just
 *  went out. */
const SAYS_HOW_LONG: ReadonlySet<string> = new Set(["SIGN_IN_TOO_SOON", "CODE_TOO_SOON", "MAIL_JUST_SENT"]);

/** What to say when the API asked to wait (429), or null when the failure is something else. */
export function tryAgainLater(error: unknown): string | null {
  const body = apiErrorBody(error);
  if (body?.status !== 429) return null;
  return (body.code && SAYS_HOW_LONG.has(body.code) && body.message) || ACCOUNT_COPY.tooManyTries;
}
