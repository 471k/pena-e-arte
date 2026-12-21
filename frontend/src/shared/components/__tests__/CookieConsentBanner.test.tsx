import { describe, it, expect, afterEach, beforeEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { CookieConsentBanner } from "@/shared/components/CookieConsentBanner";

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

  it("its button is the quiet outline style, and the words are unchanged", () => {
    render(<CookieConsentBanner />);
    const button = screen.getByRole("button", { name: "Got it" });
    expect(button.className).not.toMatch(/\bbg-primary\b/);
    expect(button.className).toMatch(/\bborder\b/);
  });
});
