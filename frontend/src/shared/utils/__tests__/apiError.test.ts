import { describe, it, expect } from "vitest";

import { apiErrorBody, isFetchBaseQueryError } from "@/shared/utils/apiError";

// OAUTH-ERROR-HIDDEN (21 Dec 2026): a rejected RTK Query call is a plain object, never an Error.
describe("apiError", () => {
  it("reads the API's coded 422 body", () => {
    const err = { status: 422, data: { status: 422, message: "No account found.", code: "OAUTH_NO_ACCOUNT" } };
    expect(isFetchBaseQueryError(err)).toBe(true);
    expect(apiErrorBody(err)).toEqual({ status: 422, message: "No account found.", detail: undefined, code: "OAUTH_NO_ACCOUNT" });
  });

  it("reads a 429 and a problem-details body's detail", () => {
    expect(apiErrorBody({ status: 429, data: { title: "Too Many Requests", detail: "Slow down." } }))
      .toEqual({ status: 429, message: undefined, detail: "Slow down.", code: undefined });
  });

  it("keeps RTK Query's string status for transport failures", () => {
    expect(apiErrorBody({ status: "FETCH_ERROR", error: "TypeError: Failed to fetch" })).toEqual({ status: "FETCH_ERROR" });
    expect(apiErrorBody({ status: "TIMEOUT_ERROR", error: "timed out" })).toEqual({ status: "TIMEOUT_ERROR" });
    expect(apiErrorBody({ status: "PARSING_ERROR", originalStatus: 502, data: "<html>", error: "SyntaxError" }))
      .toEqual({ status: "PARSING_ERROR" });
  });

  it("ignores non-string fields", () => {
    expect(apiErrorBody({ status: 500, data: { message: 42, code: null } }))
      .toEqual({ status: 500, message: undefined, detail: undefined, code: undefined });
  });

  it("is null for anything that isn't a rejected RTK Query call", () => {
    for (const value of [new Error("Y"), null, undefined, "oops", 42, { status: 500 }, { status: "SOMETHING", error: "x" }]) {
      expect(isFetchBaseQueryError(value), String(value)).toBe(false);
      expect(apiErrorBody(value)).toBeNull();
    }
  });
});
