import { describe, it, expect, afterEach, vi } from "vitest";
import { render, screen, cleanup, fireEvent, within } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";

import authReducer from "@/features/auth/authSlice";
import { FeaturesPage } from "@/features/public/components/FeaturesPage";
import { FEATURE_SECTIONS, RUN_ITEMS } from "@/features/public/featuresCopy";
import copySource from "@/features/public/featuresCopy.ts?raw";

function renderPage() {
  const store = configureStore({
    reducer: { auth: authReducer },
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: null, token: null, tenantId: null, role: null, pendingReferralCode: null, impersonation: null } as any,
    },
  });
  return render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/features"]}>
        <FeaturesPage />
      </MemoryRouter>
    </Provider>,
  );
}

const SECTIONS = ["Get booked", "Get paid", "Prepare the session", "Run the studio"];

describe("FeaturesPage", () => {
  afterEach(cleanup);

  it("says who it is for, and has one h1, the four sections and the closing band", () => {
    renderPage();

    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Run your tattoo studio without the DMs");
    expect(screen.getAllByRole("heading", { level: 2 }).map((h) => h.textContent)).toEqual([...SECTIONS, "Get your bookings out of the DMs"]);
    const h3 = screen.getAllByRole("heading", { level: 3 }).map((h) => h.textContent);
    expect(h3).toEqual([...FEATURE_SECTIONS.flatMap((s) => s.rows.map((r) => r.title)), ...RUN_ITEMS.map((r) => r.title)]);
  });

  it("offers the trial first in the hero, then the prices, and says what the trial costs", () => {
    renderPage();
    const main = within(screen.getByRole("main"));

    const trial = main.getAllByRole("link", { name: "Start your free trial" });
    expect(trial).toHaveLength(2);
    for (const link of trial) expect(link).toHaveAttribute("href", "/register");
    const pricing = main.getAllByRole("link", { name: "See pricing" });
    expect(pricing.map((link) => link.getAttribute("href"))).toEqual(["/pricing", "/pricing"]);
    expect(trial[0].compareDocumentPosition(pricing[0]) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(trial[0]).toHaveClass("bg-primary");
    expect(pricing[0]).not.toHaveClass("bg-primary");
    expect(main.getByText("14 days free, no card. No commission on bookings.")).toBeInTheDocument();
    expect(main.getByRole("link", { name: "Read the FAQ" })).toHaveAttribute("href", "/faq");
  });

  it("jumps to each section and puts the keyboard on its heading", () => {
    renderPage();
    const jumps = within(screen.getByRole("navigation", { name: "On this page" })).getAllByRole("link");
    expect(jumps.map((a) => a.textContent)).toEqual(SECTIONS);

    const scrolled = vi.spyOn(window.HTMLElement.prototype, "scrollIntoView");
    for (const jump of jumps) {
      const section = document.getElementById(jump.getAttribute("href")!.slice(1));
      expect(section, jump.textContent!).not.toBeNull();
      fireEvent.click(jump);
      expect(within(section!).getByRole("heading", { level: 2, name: jump.textContent! })).toHaveFocus();
      expect(scrolled.mock.contexts.at(-1)).toBe(section);
    }
  });

  it("leads to the three pages that say more", () => {
    renderPage();
    expect(screen.getByRole("link", { name: "More about booking" })).toHaveAttribute("href", "/use/booking");
    expect(screen.getByRole("link", { name: "More about deposits" })).toHaveAttribute("href", "/use/deposits");
    expect(screen.getByRole("link", { name: "More about consent forms" })).toHaveAttribute("href", "/use/consent-forms");
  });

  it("names every picture, and gives it a size so nothing moves while it loads", () => {
    const { container } = renderPage();
    const images = Array.from(container.querySelectorAll<HTMLImageElement>("main img"));
    expect(images).toHaveLength(6);
    for (const img of images) {
      expect(img.alt.length, img.src).toBeGreaterThan(20);
      expect(img.src).toMatch(/\/images\/features\/[\w-]+\.webp$/);
      expect(Number(img.getAttribute("width")), img.src).toBeGreaterThan(0);
      expect(Number(img.getAttribute("height")), img.src).toBeGreaterThan(0);
    }
    expect(images[0]).toHaveAttribute("fetchpriority", "high");
    expect(images[0]).not.toHaveAttribute("loading");
    for (const img of images.slice(1)) expect(img, img.src).toHaveAttribute("loading", "lazy");
  });

  it("doesn't say again what wasn't true, or only on some plans (22 Dec 2026)", () => {
    const { container } = renderPage();
    const text = container.textContent!;
    expect(text).not.toMatch(/tied to the booking/i);
    expect(text).not.toMatch(/book the artist and time they want/i);
    expect(text).not.toMatch(/by email and SMS/i);
  });

  it("names no payment company", () => {
    expect(copySource).not.toMatch(/\bPOK\b|stripe|paypal|polar/i);
  });

  it("sets its own document title", () => {
    renderPage();
    expect(document.title).toBe("Features — TattooOS");
  });
});
