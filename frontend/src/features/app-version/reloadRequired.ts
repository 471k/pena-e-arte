import type { BaseQueryFn, FetchBaseQueryError } from "@reduxjs/toolkit/query";
import { reloadRequiredByApi } from "./appVersionSlice";

/**
 * The code the API puts on an answer that refuses a request only an older build of the app sends
 * (`ClientReloadRequiredException`, mapped in the API's ExceptionMiddleware). Matched on the code, never on the
 * sentence, which stays free to change. First use: an upload URL asked for without the file's size.
 */
export const CLIENT_RELOAD_REQUIRED = "CLIENT_RELOAD_REQUIRED";

export function isReloadRequiredError(error: FetchBaseQueryError | undefined): boolean {
  if (!error || typeof error.status !== "number") return false;
  const data: unknown = error.data;
  if (typeof data !== "object" || data === null) return false;
  return (data as { code?: unknown }).code === CLIENT_RELOAD_REQUIRED;
}

/**
 * Wraps a base query so an answer carrying CLIENT_RELOAD_REQUIRED also turns the "TattooOS has been updated"
 * bar on. The answer itself is passed through untouched: the caller still shows the API's own sentence.
 * For the base queries that do not go through shared/api/baseQuery (which does the same inline).
 */
export function withReloadPrompt<Args, Extra extends object, Meta>(
  inner: BaseQueryFn<Args, unknown, FetchBaseQueryError, Extra, Meta>,
): BaseQueryFn<Args, unknown, FetchBaseQueryError, Extra, Meta> {
  return async (args, api, extraOptions) => {
    const result = await inner(args, api, extraOptions);
    if (isReloadRequiredError(result.error)) api.dispatch(reloadRequiredByApi());
    return result;
  };
}
