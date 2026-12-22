import { describe, it, expect, afterEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import type { ReactElement } from "react";

import authReducer from "@/features/auth/authSlice";
import { PublicContentLayout } from "@/features/public/components/PublicContentLayout";
import { MarketingCtaRow } from "@/features/public/components/MarketingCtaRow";

// LP1 phase 1 (2026-12-04): the public pages' brand accent scope and the tokenised marketing CTAs.
// Colour itself is a real-browser concern (accessibility.spec.ts scans the scoped pages in both schemes);
// these pin the hooks the CSS relies on and that no raw violet classes come back.

function renderPublic(ui: ReactElement) {
  const store = configureStore({
    reducer: { auth: authReducer },
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: null, token: null, tenantId: null, role: null, pendingReferralCode: null, impersonation: null } as any,
    },
  });
  return render(
    <Provider store={store}>
      <MemoryRouter>{ui}</MemoryRouter>
    </Provider>,
  );
}

describe("PublicContentLayout", () => {
  afterEach(cleanup);

  it("sets data-theme=\"public\" on its root element and renders header, main and footer inside it", () => {
    const { container } = renderPublic(
      <PublicContentLayout title="Test page" canonicalPath="/test">
        <p>Body copy</p>
      </PublicContentLayout>,
    );
    const root = container.firstElementChild as HTMLElement;
    expect(root).toHaveAttribute("data-theme", "public");
    expect(root).toContainElement(screen.getByRole("banner"));
    expect(root).toContainElement(screen.getByRole("main"));
    expect(root).toContainElement(screen.getByRole("contentinfo"));
    expect(screen.getByRole("main")).toHaveTextContent("Body copy");
  });

  it("keeps <main> at the reading width unless a page asks for wide (Pricing's side-by-side cards, LP2)", () => {
    renderPublic(
      <PublicContentLayout title="Test page" canonicalPath="/test">
        <p>Body copy</p>
      </PublicContentLayout>,
    );
    expect(screen.getByRole("main").className).toContain("max-w-3xl");
    cleanup();
    renderPublic(
      <PublicContentLayout title="Test page" canonicalPath="/test" wide>
        <p>Body copy</p>
      </PublicContentLayout>,
    );
    expect(screen.getByRole("main").className).toContain("max-w-6xl");
    expect(screen.getByRole("main").className).not.toContain("max-w-3xl");
  });

  it("never sets the signed-in After Hours theme", () => {
    const { container } = renderPublic(
      <PublicContentLayout title="Test page" canonicalPath="/test">
        <p>Body copy</p>
      </PublicContentLayout>,
    );
    expect(container.querySelector('[data-theme="after-hours"]')).toBeNull();
  });
});

describe("MarketingCtaRow", () => {
  afterEach(cleanup);

  // STUDIO-PAGES S5 (22 Dec 2026): the trial is the filled button and comes first; it was the outlined, second one.
  it("puts the trial first and fills it; pricing is second and outlined, both at least 52px high", () => {
    renderPublic(<MarketingCtaRow />);
    const [register, pricing] = screen.getAllByRole("link");
    expect(register).toHaveTextContent("Start your free trial");
    expect(register).toHaveAttribute("href", "/register");
    expect(pricing).toHaveTextContent("See pricing");
    expect(pricing).toHaveAttribute("href", "/pricing");
    expect(register.className).toContain("bg-primary");
    expect(pricing.className).toContain("border-input");
    expect(pricing.className).not.toContain("bg-primary");
    for (const link of [register, pricing]) expect(link.className).toContain("min-h-[52px]");
  });

  it("leaves only the filled trial on the pricing page itself", () => {
    renderPublic(<MarketingCtaRow showPricing={false} />);
    expect(screen.queryByRole("link", { name: "See pricing" })).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Start your free trial" }).className).toContain("bg-primary");
  });

  it("uses no raw violet classes", () => {
    const { container } = renderPublic(<MarketingCtaRow />);
    for (const link of Array.from(container.querySelectorAll("a"))) {
      expect(link.className).not.toMatch(/violet-/);
    }
  });

  it("renders links, never a nested button", () => {
    const { container } = renderPublic(<MarketingCtaRow />);
    expect(container.querySelector("button")).toBeNull();
  });
});
