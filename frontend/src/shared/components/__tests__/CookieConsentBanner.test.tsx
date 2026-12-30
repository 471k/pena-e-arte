import { describe, it, expect, afterEach, beforeEach, vi } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { CookieConsentBanner } from "@/shared/components/CookieConsentBanner";
import { COOKIE_NOTICE_ACCEPTED_EVENT, hasAcceptedCookieNotice } from "@/shared/utils/cookieNotice";

describe("CookieConsentBanner", () => {
  beforeEach(() => {
    localStorage.clear();
  });

  afterEach(() => {
    cleanup();
    localStorage.clear();
  });

  it("renders when consent has not been given", () => {
    render(<CookieConsentBanner />);
    expect(screen.getByRole("region", { name: /cookie consent/i })).toBeInTheDocument();
  });

  it("does not render when consent was already given", () => {
    localStorage.setItem("cookie-consent", "accepted");
    render(<CookieConsentBanner />);
    expect(screen.queryByRole("region", { name: /cookie consent/i })).not.toBeInTheDocument();
  });

  it("links to the Privacy Policy for details", () => {
    render(<CookieConsentBanner />);
    expect(screen.getByRole("link", { name: /privacy policy/i })).toHaveAttribute(
      "href",
      "/privacy",
    );
  });

  it("hides itself and persists consent when 'Got it' is clicked", async () => {
    const user = userEvent.setup();
    render(<CookieConsentBanner />);

    await user.click(screen.getByRole("button", { name: /got it/i }));

    expect(screen.queryByRole("region", { name: /cookie consent/i })).not.toBeInTheDocument();
    expect(localStorage.getItem("cookie-consent")).toBe("accepted");
  });

  // COOKIE-NOTICE-200. Heights are the browser's part (e2e/cookie-notice-height.spec.ts); here: when the words are a tab stop.
  it("the words are a tab stop only while they scroll, before the link and the button", async () => {
    const user = userEvent.setup();
    const scrollHeight = vi.spyOn(HTMLElement.prototype, "scrollHeight", "get").mockReturnValue(500);
    const clientHeight = vi.spyOn(HTMLElement.prototype, "clientHeight", "get").mockReturnValue(140);
    try {
      render(<CookieConsentBanner />);
      await user.tab();
      expect(screen.getByRole("group", { name: "About cookies" })).toHaveFocus();
      await user.tab();
      expect(screen.getByRole("link", { name: /privacy policy/i })).toHaveFocus();
      await user.tab();
      expect(screen.getByRole("button", { name: /got it/i })).toHaveFocus();

      cleanup();
      clientHeight.mockReturnValue(500);
      render(<CookieConsentBanner />);
      expect(screen.queryByRole("group")).not.toBeInTheDocument();
      await user.tab();
      expect(screen.getByRole("link", { name: /privacy policy/i })).toHaveFocus();
    } finally {
      scrollHeight.mockRestore();
      clientHeight.mockRestore();
    }
  });

  it("tells the help window at once, which waits for a yes before a visitor may chat (SUPPORT-ASSISTANT 16.2)", async () => {
    const heard = vi.fn();
    window.addEventListener(COOKIE_NOTICE_ACCEPTED_EVENT, heard);
    try {
      render(<CookieConsentBanner />);
      expect(hasAcceptedCookieNotice()).toBe(false);
      await userEvent.click(screen.getByRole("button", { name: /got it/i }));
      expect(heard).toHaveBeenCalledOnce();
      expect(hasAcceptedCookieNotice()).toBe(true);
    } finally {
      window.removeEventListener(COOKIE_NOTICE_ACCEPTED_EVENT, heard);
    }
  });

  // OWNER-DASHBOARD 2.9: the bar never covers the end of a page. While it shows, it publishes its height (measured: it
  // wraps on a phone) as --cookie-bar-h, which the signed-in layouts' content areas pad by, and removes it once it goes.
  it("publishes its own height while it shows, and removes it when dismissed", async () => {
    const height = Object.getOwnPropertyDescriptor(HTMLElement.prototype, "offsetHeight");
    Object.defineProperty(HTMLElement.prototype, "offsetHeight", { configurable: true, get: () => 72 });
    try {
      const user = userEvent.setup();
      render(<CookieConsentBanner />);
      expect(document.documentElement.style.getPropertyValue("--cookie-bar-h")).toBe("72px");
      expect(document.body.style.paddingBottom).toBe("");
      await user.click(screen.getByRole("button", { name: /got it/i }));
      expect(document.documentElement.style.getPropertyValue("--cookie-bar-h")).toBe("");
    } finally {
      if (height) Object.defineProperty(HTMLElement.prototype, "offsetHeight", height);
    }
  });

  it("publishes no height when consent was already given", () => {
    localStorage.setItem("cookie-consent", "accepted");
    render(<CookieConsentBanner />);
    expect(document.documentElement.style.getPropertyValue("--cookie-bar-h")).toBe("");
  });

  it("every signed-in layout pads its content area by the bar's height (inside the full-height shell, not <body>)", () => {
    const layouts = import.meta.glob("../../../layouts/*Layout.tsx", { query: "?raw", import: "default", eager: true }) as Record<string, string>;
    expect(Object.keys(layouts)).toHaveLength(4);
    for (const [path, src] of Object.entries(layouts)) {
      expect(src, path).toMatch(/id=\{MAIN_CONTENT_ID\}[^>]*pb-\[var\(--cookie-bar-h,0px\)\]/);
    }
  });

  it("every other bar pinned to the bottom sits on top of the notice, never under or over it (COOKIE-BAR-UNDER-BOOK-BAR)", () => {
    // The public studio and artist pages' QuickBookBar (z-[90]) covered the notice's Privacy Policy link and Got it on
    // every phone; the plan editor's mobile actions (z-10) sat under it. A bar pinned at bottom-0 can't share the
    // bottom with the notice, whichever is on top, so any new one must use the published height too. The notification
    // settings' "Save" row sticks inside its own card, in a layout that is already padded by the notice's height.
    const sources = import.meta.glob(["../../../**/*.tsx", "!../../../**/__tests__/**"], { query: "?raw", import: "default", eager: true }) as Record<string, string>;
    expect(Object.keys(sources).length).toBeGreaterThan(100);
    const pinnedAtZero = Object.entries(sources)
      .filter(([path]) => !/\/(CookieConsentBanner|NotificationPreferencesCard)\.tsx$/.test(path))
      .filter(([, src]) => /["'`][^"'`]*\b(fixed|sticky)\b[^"'`]*\bbottom-0\b|["'`][^"'`]*\bbottom-0\b[^"'`]*\b(fixed|sticky)\b/.test(src))
      .map(([path]) => path);
    expect(pinnedAtZero).toEqual([]);
    const onTop = Object.entries(sources).filter(([, src]) => /\b(fixed|sticky)\b[^"'`]*bottom-\[var\(--cookie-bar-h,0px\)\]|bottom-\[var\(--cookie-bar-h,0px\)\][^"'`]*\b(fixed|sticky)\b/.test(src)).map(([path]) => path.split("/").pop());
    expect(onTop.sort()).toEqual(["PlanEditPage.tsx", "QuickBookBar.tsx"]);
  });

  it("its button is the quiet outline style, and the words are unchanged", () => {
    render(<CookieConsentBanner />);
    const button = screen.getByRole("button", { name: "Got it" });
    expect(button.className).not.toMatch(/\bbg-primary\b/);
    expect(button.className).toMatch(/\bborder\b/);
  });
});
