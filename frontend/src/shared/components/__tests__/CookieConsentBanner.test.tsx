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
  // OWNER-DASHBOARD 2.9: the bar never covers the end of a page. While it shows, the body gets a bottom padding of the
  // bar's height (measured: it wraps on a phone), and loses it once the bar goes.
  it("pads the page by its own height while it shows, and removes the padding when dismissed", async () => {
    const height = Object.getOwnPropertyDescriptor(HTMLElement.prototype, "offsetHeight");
    Object.defineProperty(HTMLElement.prototype, "offsetHeight", { configurable: true, get: () => 72 });
    try {
      const user = userEvent.setup();
      render(<CookieConsentBanner />);
      expect(document.body.style.paddingBottom).toBe("72px");
      await user.click(screen.getByRole("button", { name: /got it/i }));
      expect(document.body.style.paddingBottom).toBe("");
    } finally {
      if (height) Object.defineProperty(HTMLElement.prototype, "offsetHeight", height);
    }
  });

  it("adds no padding when consent was already given", () => {
    localStorage.setItem("cookie-consent", "accepted");
    render(<CookieConsentBanner />);
    expect(document.body.style.paddingBottom).toBe("");
  });

  it("its button is the quiet outline style, and the words are unchanged", () => {
    render(<CookieConsentBanner />);
    const button = screen.getByRole("button", { name: "Got it" });
    expect(button.className).not.toMatch(/\bbg-primary\b/);
    expect(button.className).toMatch(/\bborder\b/);
  });
});
