import { afterEach, describe, expect, it, vi } from "vitest";
import { act, renderHook } from "@testing-library/react";
import { COOKIE_NOTICE_ACCEPTED_EVENT, COOKIE_NOTICE_KEY, hasAcceptedCookieNotice, useCookieNoticeAccepted } from "../cookieNotice";

afterEach(() => { vi.restoreAllMocks(); localStorage.clear(); });

describe("the cookie notice's answer", () => {
  it("is yes only after it was accepted", () => {
    expect(hasAcceptedCookieNotice()).toBe(false);
    localStorage.setItem(COOKIE_NOTICE_KEY, "accepted");
    expect(hasAcceptedCookieNotice()).toBe(true);
  });

  it("is no when the browser's storage is blocked, although the bar isn't shown then", () => {
    vi.spyOn(Storage.prototype, "getItem").mockImplementation(() => { throw new DOMException("blocked", "SecurityError"); });
    expect(hasAcceptedCookieNotice()).toBe(false);
  });

  it("reaches whoever waits for it at once, in this tab and from another one", () => {
    const { result } = renderHook(() => useCookieNoticeAccepted());
    expect(result.current).toBe(false);
    act(() => {
      localStorage.setItem(COOKIE_NOTICE_KEY, "accepted");
      window.dispatchEvent(new Event(COOKIE_NOTICE_ACCEPTED_EVENT));
    });
    expect(result.current).toBe(true);
    act(() => {
      localStorage.removeItem(COOKIE_NOTICE_KEY);
      window.dispatchEvent(new StorageEvent("storage", { key: COOKIE_NOTICE_KEY }));
    });
    expect(result.current).toBe(false);
  });
});
