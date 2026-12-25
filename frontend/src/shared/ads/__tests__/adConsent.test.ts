import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, renderHook } from "@testing-library/react";

// META-PIXEL §5.1. The module remembers an answer that couldn't be stored, so each test gets a fresh one.
const load = () => import("../adConsent");
const clear = (): void => { document.cookie = "tattooos_ad_cookies=; Path=/; Max-Age=0"; };

beforeEach(() => { vi.resetModules(); clear(); });
afterEach(() => { vi.restoreAllMocks(); clear(); });

describe("readAdChoice", () => {
  it.each([
    ["allow", "allow"], ["essential", "essential"],
    ["", null], ["accepted", null], ["ALLOW", null], ["allow ", "allow"], ["%61llow", null],
  ])("a cookie that says %j reads as %j", async (value, expected) => {
    document.cookie = `tattooos_ad_cookies=${value}; Path=/`;
    expect((await load()).readAdChoice()).toBe(expected);
  });

  it("no cookie, or another one with a similar name, is no answer", async () => {
    const { readAdChoice } = await load();
    expect(readAdChoice()).toBeNull();
    document.cookie = "x_tattooos_ad_cookies=allow; Path=/";
    document.cookie = "tattooos_ad_cookies2=allow; Path=/";
    expect(readAdChoice()).toBeNull();
    document.cookie = "x_tattooos_ad_cookies=; Path=/; Max-Age=0";
    document.cookie = "tattooos_ad_cookies2=; Path=/; Max-Age=0";
  });

  it("the old notice's yes was for essential cookies only: it is no answer here (M4)", async () => {
    localStorage.setItem("cookie-consent", "accepted");
    expect((await load()).adChoice()).toBeNull();
    localStorage.clear();
  });

  it("a browser that throws is no answer", async () => {
    const { readAdChoice } = await load();
    vi.spyOn(document, "cookie", "get").mockImplementation(() => { throw new DOMException("blocked", "SecurityError"); });
    expect(readAdChoice()).toBeNull();
  });
});

describe("saveAdChoice", () => {
  it.each(["allow", "essential"] as const)("keeps %j for 180 days, without a domain on another host", async (choice) => {
    const { adChoice, saveAdChoice } = await load();
    const written = vi.spyOn(document, "cookie", "set");
    saveAdChoice(choice);
    expect(written).toHaveBeenCalledExactlyOnceWith(`tattooos_ad_cookies=${choice}; Path=/; Max-Age=15552000; SameSite=Lax`);
    expect(adChoice()).toBe(choice);
  });

  it.each([
    ["doesn't keep it", () => undefined],
    ["throws", () => { throw new DOMException("blocked", "SecurityError"); }],
  ])("a yes that the browser %s counts as no, until the page is loaded again (M3)", async (_what, write) => {
    const { adChoice, readAdChoice, saveAdChoice } = await load();
    vi.spyOn(document, "cookie", "set").mockImplementation(write);
    saveAdChoice("allow");
    expect(readAdChoice()).toBeNull();
    expect(adChoice()).toBe("essential");
  });

  it("a no that can't be stored still beats the yes that is", async () => {
    const { adChoice, saveAdChoice } = await load();
    saveAdChoice("allow");
    const blocked = vi.spyOn(document, "cookie", "set").mockImplementation(() => undefined);
    saveAdChoice("essential");
    expect(adChoice()).toBe("essential");
    blocked.mockRestore();
    saveAdChoice("allow");
    expect(adChoice()).toBe("allow");
  });
});

describe("siteDomain", () => {
  it.each([
    ["tattooos.co", "tattooos.co"], ["app.tattooos.co", "tattooos.co"], ["staging.tattooos.co", "tattooos.co"],
    ["localhost", null], ["eviltattooos.co", null], ["tattooos.co.evil.test", null], ["", null],
  ])("%s: %s", async (host, expected) => {
    expect((await load()).siteDomain(host)).toBe(expected);
  });
});

describe("useAdChoice", () => {
  it("follows an answer at once, and one given in another tab when the window gets the focus", async () => {
    const { saveAdChoice, useAdChoice } = await load();
    const { result, unmount } = renderHook(() => useAdChoice());
    expect(result.current).toBeNull();

    act(() => saveAdChoice("allow"));
    expect(result.current).toBe("allow");

    document.cookie = "tattooos_ad_cookies=essential; Path=/";
    act(() => { window.dispatchEvent(new Event("focus")); });
    expect(result.current).toBe("essential");
    unmount();
  });
});
