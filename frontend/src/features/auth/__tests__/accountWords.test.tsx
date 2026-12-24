import { describe, it, expect } from "vitest";
import { render } from "@testing-library/react";
import { ACCOUNT_COPY, signInTitle } from "@/features/auth/components/account/accountCopy";
import { accountError } from "@/features/auth/components/account/accountError";

describe("signInTitle: why someone was sent to sign in (ACCOUNT-PAGES)", () => {
  it.each([
    ["/my-appointments/42", "Sign in to see your appointment"],
    ["/my-appointments", "Sign in to see your bookings"],
    ["/appointments/42", "Sign in to see this appointment"],
    ["/booking-drafts/resume?draft=1", "Sign in to go on with your booking"],
    ["/book?studio=ink", "Sign in to book"],
    ["/messages", "Sign in to see your messages"],
    ["/s/ink", "Sign in to leave a review"],
    ["/artist/ana", "Sign in to leave a review"],
    ["/appointments", "Sign in"],
    ["/dashboard", "Sign in"],
    ["", "Sign in"],
  ])("%s → %s", (redirect, title) => {
    expect(signInTitle(redirect)).toBe(title);
  });
});

describe("accountError: what a form says when the API didn't do it (ACCOUNT-PAGES)", () => {
  const refusal = { status: 422, data: { status: 422, message: "Passwords must have a digit." } };

  it("a refusal shows the page's words, or the API's when the page has none", () => {
    expect(accountError(refusal, "Ours")).toEqual({ kind: "error", text: "Ours", refused: true });
    expect(accountError(refusal)).toEqual({ kind: "error", text: "Passwords must have a digit.", refused: true });
    expect(accountError({ status: 409, data: {} })).toEqual({ kind: "error", text: ACCOUNT_COPY.serverFault, refused: true });
  });

  it.each([
    ["too many tries", { status: 429, data: { message: "Too many requests." } }, "wait", ACCOUNT_COPY.tooManyTries],
    ["our fault", { status: 500, data: { message: "An unexpected error occurred." } }, "error", ACCOUNT_COPY.serverFault],
    ["no connection", { status: "FETCH_ERROR", error: "TypeError: Failed to fetch" }, "error", ACCOUNT_COPY.offline],
    ["no answer in time", { status: "TIMEOUT_ERROR", error: "AbortError" }, "error", ACCOUNT_COPY.offline],
    // A proxy's HTML page during a deploy: the person is online, so "check your connection" would send them the wrong way.
    ["an answer that isn't JSON", { status: "PARSING_ERROR", originalStatus: 502, data: "<html>", error: "SyntaxError" }, "error", ACCOUNT_COPY.serverFault],
    ["not an API failure at all", new Error("boom"), "error", ACCOUNT_COPY.serverFault],
  ])("%s: never the page's words for a refusal, and never blamed on a field", (_label, error, kind, text) => {
    expect(accountError(error, "Ours")).toEqual({ kind, text, refused: false });
  });

  const tooSoon = { status: 429, data: { status: 429, code: "SIGN_IN_TOO_SOON", retryAfterSeconds: 120, message: "Too many wrong tries. Wait 2 minutes, then try again, or reset your password." } };

  it("after wrong passwords it says how long to wait, in the API's words", () => {
    expect(accountError(tooSoon, "Ours")).toEqual({ kind: "wait", text: tooSoon.data.message, refused: false });
  });

  it("there, 'reset your password' is a link where the page has one", () => {
    const { container } = render(<>{accountError(tooSoon, "Ours", (words) => <a href="/forgot-password">{words}</a>).text}</>);
    expect(container).toHaveTextContent(tooSoon.data.message);
    expect(container.querySelector("a")).toHaveTextContent("reset your password");
  });

  it("the page's words can hold a link", () => {
    const { container } = render(<>{accountError(refusal, <a href="/forgot-password">reset it</a>).text}</>);
    expect(container.querySelector("a")).toHaveAttribute("href", "/forgot-password");
  });
});
