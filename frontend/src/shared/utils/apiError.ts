import type { FetchBaseQueryError } from "@reduxjs/toolkit/query";

/**
 * Reading a rejected RTK Query call (OAUTH-ERROR-HIDDEN, 21 Dec 2026).
 *
 * `useXMutation()(...).unwrap()` rejects with RTK Query's `FetchBaseQueryError`, a plain object, never an `Error`.
 * So `err instanceof Error ? err.message : generic` turns every server answer into the generic line. That hid the
 * API's "No account found …" on Google sign-in. Read API failures with these two functions instead.
 */

const STRING_STATUSES: ReadonlySet<string> = new Set(["FETCH_ERROR", "PARSING_ERROR", "TIMEOUT_ERROR", "CUSTOM_ERROR"]);

/** True for every shape RTK Query's fetchBaseQuery rejects with (RTK ships the type, not a guard). */
export function isFetchBaseQueryError(e: unknown): e is FetchBaseQueryError {
  if (typeof e !== "object" || e === null || !("status" in e)) return false;
  const status: unknown = (e as { status: unknown }).status;
  if (typeof status === "number") return "data" in e;
  return typeof status === "string" && STRING_STATUSES.has(status);
}

/** What the API's ExceptionMiddleware puts in an error body, plus RTK Query's own status for transport failures. */
export interface ApiErrorBody {
  /** The HTTP status, or RTK Query's string status ("FETCH_ERROR", "TIMEOUT_ERROR", "PARSING_ERROR", "CUSTOM_ERROR"). */
  status: number | string;
  message?: string;
  detail?: string;
  code?: string;
}

function stringField(data: object, key: "message" | "detail" | "code"): string | undefined {
  const value: unknown = (data as Record<string, unknown>)[key];
  return typeof value === "string" && value.length > 0 ? value : undefined;
}

/** The body of a rejected RTK Query call, or null when the value isn't one (an `Error`, a string, anything else). */
export function apiErrorBody(e: unknown): ApiErrorBody | null {
  if (!isFetchBaseQueryError(e)) return null;
  const body: ApiErrorBody = { status: e.status };
  const data: unknown = "data" in e ? e.data : undefined;
  if (typeof data === "object" && data !== null) {
    body.message = stringField(data, "message");
    body.detail = stringField(data, "detail");
    body.code = stringField(data, "code");
  }
  return body;
}

/** The API's code for "a valid Google/Apple token, but no TattooOS account can sign in with that email". */
const OAUTH_NO_ACCOUNT = "OAUTH_NO_ACCOUNT";

/** The server said that no TattooOS account uses this Google or Apple email. */
export function isNoAccount(e: unknown): boolean {
  return apiErrorBody(e)?.code === OAUTH_NO_ACCOUNT;
}

/** The API's code for "this needs the account's email to be confirmed first". */
const EMAIL_NOT_CONFIRMED = "EMAIL_NOT_CONFIRMED";

/** The server refused because the signed-in person hasn't confirmed their email yet. */
export function isEmailNotConfirmed(e: unknown): boolean {
  return apiErrorBody(e)?.code === EMAIL_NOT_CONFIRMED;
}

/** Sign-up refused because the email has an account. Identity's own words name its "username"; there is no code for it. */
export function isEmailTaken(e: unknown): boolean {
  return /is already taken/i.test(apiErrorBody(e)?.message ?? "");
}
