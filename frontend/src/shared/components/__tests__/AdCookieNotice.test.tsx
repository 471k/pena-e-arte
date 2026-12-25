import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";
import { act, render, screen } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { MemoryRouter } from "react-router-dom";
import { CookieConsentBanner } from "@/shared/components/CookieConsentBanner";
import { SiteFooter } from "@/shared/components/SiteFooter";
import { closeCookieSettings } from "@/shared/ads/cookieSettings";
import { hasAcceptedCookieNotice } from "@/shared/utils/cookieNotice";

// META-PIXEL §5.3 and §5.4: the notice as a real choice, and the footer's way back to it.
const WORDS = "We use essential cookies to keep you signed in and remember your preferences. If you agree, we also use Meta’s cookies to see whether our ads bring studios here. See our Privacy Policy.";
const notice = () => screen.queryByRole("region", { name: "Cookie consent" });
const button = (name: string) => screen.getByRole("button", { name });
const forget = (): void => { document.cookie = "tattooos_ad_cookies=; Path=/; Max-Age=0"; localStorage.clear(); };

beforeEach(() => { vi.stubEnv("VITE_META_PIXEL_ID", "123456789012345"); forget(); });
afterEach(() => { act(closeCookieSettings); vi.unstubAllEnvs(); vi.restoreAllMocks(); forget(); window.history.pushState(null, "", "/"); });

function renderWithFooter(variant?: "studio" | "account") {
  render(<MemoryRouter><SiteFooter variant={variant} /><CookieConsentBanner /></MemoryRouter>);
  return userEvent.setup();
}

describe("the cookie notice with a pixel id", () => {
  it("says Legal's words, one for one, with a link to the policy", () => {
    render(<CookieConsentBanner />);
    expect(notice()!.querySelector("p")!.textContent).toBe(WORDS);
    expect(screen.getByRole("link", { name: "Privacy Policy" })).toHaveAttribute("href", "/privacy");
    expect(notice()).toHaveAttribute("data-cookie-banner");
  });

  it("offers two answers that look the same, after the text, and no way to close it without one (M7)", () => {
    render(<CookieConsentBanner />);
    const buttons = screen.getAllByRole("button");
    expect(buttons.map((b) => b.textContent)).toEqual(["Allow ad cookies", "Essential only"]);
    expect(buttons[0].className).toBe(buttons[1].className);
    expect(buttons[0].className).toMatch(/\bborder\b/);
    expect(notice()!.querySelector("p")!.compareDocumentPosition(buttons[0]) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it.each([["Allow ad cookies", "allow"], ["Essential only", "essential"]])("%s is kept and closes it", async (label, stored) => {
    render(<CookieConsentBanner />);
    await userEvent.click(button(label));
    expect(notice()).not.toBeInTheDocument();
    expect(document.cookie).toContain(`tattooos_ad_cookies=${stored}`);
    expect(hasAcceptedCookieNotice()).toBe(true); // what the help window's chat waits for
  });

  it("asks someone who accepted the old notice again (M4), and nobody who has answered this one", () => {
    localStorage.setItem("cookie-consent", "accepted");
    const { unmount } = render(<CookieConsentBanner />);
    expect(notice()).toBeInTheDocument();
    unmount();
    document.cookie = "tattooos_ad_cookies=essential; Path=/";
    render(<CookieConsentBanner />);
    expect(notice()).not.toBeInTheDocument();
  });

  it("publishes its height while it shows", async () => {
    vi.spyOn(HTMLElement.prototype, "offsetHeight", "get").mockReturnValue(120);
    render(<CookieConsentBanner />);
    expect(document.documentElement.style.getPropertyValue("--cookie-bar-h")).toBe("120px");
    await userEvent.click(button("Essential only"));
    expect(document.documentElement.style.getPropertyValue("--cookie-bar-h")).toBe("");
  });

  it("a studio's own website keeps the plain notice (M9)", () => {
    window.history.pushState(null, "", "/embed/tinta-alma");
    render(<CookieConsentBanner />);
    expect(button("Got it")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Allow ad cookies" })).not.toBeInTheDocument();
  });

  it("doesn't take the focus on a first visit", () => {
    render(<CookieConsentBanner />);
    expect(document.body).toHaveFocus();
  });
});

describe("Cookie settings in the footer", () => {
  it.each([undefined, "studio", "account"] as const)("is the last item of the %s footer, as a button", (variant) => {
    renderWithFooter(variant);
    const settings = button("Cookie settings");
    expect(settings).toHaveAttribute("type", "button");
    const nav = settings.closest("nav")!;
    expect(nav.lastElementChild).toBe(settings);
    expect(settings.className).toBe(screen.getByRole("link", { name: "Contact" }).className);
  });

  it.each([undefined, "studio", "account"] as const)("isn't in the %s footer without a pixel id", (variant) => {
    vi.stubEnv("VITE_META_PIXEL_ID", "");
    renderWithFooter(variant);
    expect(screen.queryByRole("button", { name: "Cookie settings" })).not.toBeInTheDocument();
  });

  it.each([["allow", "Ad cookies are allowed now."], ["essential", "Ad cookies are off now."]])(
    "opens the notice again with the answer that counts now (%s), and moves the focus to it", async (stored, line) => {
      document.cookie = `tattooos_ad_cookies=${stored}; Path=/`;
      const user = renderWithFooter();
      expect(notice()).not.toBeInTheDocument();
      await user.click(button("Cookie settings"));
      expect(notice()).toHaveFocus();
      expect(screen.getByText(line)).toBeInTheDocument();
    });

  it("gives the focus back after an answer", async () => {
    document.cookie = "tattooos_ad_cookies=allow; Path=/";
    const user = renderWithFooter();
    await user.click(button("Cookie settings"));
    await user.click(button("Essential only"));
    expect(notice()).not.toBeInTheDocument();
    expect(button("Cookie settings")).toHaveFocus();
    expect(document.cookie).toContain("tattooos_ad_cookies=essential");
  });

  it("Escape changes nothing and gives the focus back", async () => {
    document.cookie = "tattooos_ad_cookies=allow; Path=/";
    const user = renderWithFooter();
    await user.click(button("Cookie settings"));
    await user.keyboard("{Escape}");
    expect(notice()).not.toBeInTheDocument();
    expect(button("Cookie settings")).toHaveFocus();
    expect(document.cookie).toContain("tattooos_ad_cookies=allow");
  });

  it("on a first visit Escape gives the focus back, but the question stays: no answer isn't an answer", async () => {
    const user = renderWithFooter();
    await user.click(button("Cookie settings"));
    expect(screen.getByText("Ad cookies are off now.")).toBeInTheDocument();
    await user.keyboard("{Escape}");
    expect(button("Cookie settings")).toHaveFocus();
    expect(notice()).toBeInTheDocument();
    expect(screen.queryByText("Ad cookies are off now.")).not.toBeInTheDocument();
  });
});
