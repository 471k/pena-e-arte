import { describe, it, expect } from "vitest";
import { render, screen, within } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";

import authReducer from "@/features/auth/authSlice";
import { MarketingCtaRow } from "@/features/public/components/MarketingCtaRow";
import { StudioContentLayout } from "@/features/public/components/StudioContentLayout";
import { Role } from "@/shared/types/roles";

function renderAt(path: string, signedIn = false) {
  const store = configureStore({
    reducer: { auth: authReducer },
    preloadedState: {
      auth: {
        user: signedIn ? { id: "u-1", email: "owner@example.com" } : null, token: signedIn ? "fake-token" : null, tenantId: null,
        role: signedIn ? Role.Owner : null, pendingReferralCode: null, impersonation: null,
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
      } as any,
    },
  });
  return render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[path]}>
        <StudioContentLayout title="Test — TattooOS" canonicalPath={path}><h1>Page</h1></StudioContentLayout>
      </MemoryRouter>
    </Provider>,
  );
}

const links = (region: HTMLElement) =>
  within(region).getAllByRole("link").map((a) => [a.textContent?.trim(), a.getAttribute("href")]);

describe("the header of the pages for studios", () => {
  it("leads to the pages for studios, to sign-in and to the trial, in that order", () => {
    renderAt("/pricing");
    expect(links(screen.getByRole("navigation", { name: "Site navigation" }))).toEqual([
      ["Features", "/features"], ["Pricing", "/pricing"], ["FAQ", "/faq"], ["Sign in", "/login"], ["Start your free trial", "/register"],
    ]);
    expect(screen.getByRole("link", { name: "TattooOS — Home" })).toHaveAttribute("href", "/");
  });

  it("signed in, keeps the three links and shows the account menu instead of sign-in and the trial", () => {
    renderAt("/features", true);
    const nav = screen.getByRole("navigation", { name: "Site navigation" });
    expect(links(nav)).toEqual([["Features", "/features"], ["Pricing", "/pricing"], ["FAQ", "/faq"]]);
    expect(within(nav).getByRole("button", { name: "Account menu" })).toBeInTheDocument();
  });

  it.each([
    ["/features", "Features", "page"], ["/pricing", "Pricing", "page"], ["/faq", "FAQ", "page"],
    ["/use/booking", "Features", "true"], ["/use/deposits", "Features", "true"], ["/use/consent-forms", "Features", "true"],
  ])("on %s, marks %s with aria-current=%s and nothing else", (path, name, value) => {
    renderAt(path);
    const marked = Array.from(document.querySelectorAll("[aria-current]"));
    expect(marked.map((a) => [a.textContent, a.getAttribute("aria-current")])).toEqual([[name, value]]);
  });

  it("gives every link a 44px minimum height", () => {
    renderAt("/faq");
    for (const link of within(screen.getByRole("banner")).getAllByRole("link")) expect(link, link.textContent!).toHaveClass("min-h-11");
  });
});

describe("the shell of the pages for studios", () => {
  it("is in the ink look, and starts with a way past the header", () => {
    const { container } = renderAt("/faq");
    expect(container.firstElementChild).toHaveAttribute("data-theme", "public-ink");
    const first = container.querySelector("a");
    expect(first).toHaveTextContent("Skip to content");
    expect(document.querySelector(first!.getAttribute("href")!)).toBe(screen.getByRole("main"));
  });

  it("has a footer that starts with the way to Discover", () => {
    renderAt("/faq");
    expect(links(within(screen.getByRole("contentinfo")).getByRole("navigation", { name: "Site links" }))).toEqual([
      ["Find a studio", "/discover"], ["Privacy Policy", "/privacy"], ["Studio Terms", "/terms"], ["Client Terms", "/client-terms"],
      ["Refund Policy", "/refund-policy"], ["Contact", "/contact"],
    ]);
  });
});

describe("MarketingCtaRow", () => {
  it("puts the trial first and fills it; the prices are outlined", () => {
    render(<MemoryRouter><MarketingCtaRow /></MemoryRouter>);
    const [trial, pricing] = screen.getAllByRole("link");
    expect(trial).toHaveTextContent("Start your free trial");
    expect(trial).toHaveClass("bg-primary", "min-h-[52px]");
    expect(pricing).toHaveTextContent("See pricing");
    expect(pricing).toHaveClass("border", "min-h-[52px]");
    expect(pricing).not.toHaveClass("bg-primary");
  });

  it("on the pricing page offers the trial alone", () => {
    render(<MemoryRouter><MarketingCtaRow showPricing={false} /></MemoryRouter>);
    expect(screen.getAllByRole("link").map((a) => a.textContent)).toEqual(["Start your free trial"]);
  });
});
