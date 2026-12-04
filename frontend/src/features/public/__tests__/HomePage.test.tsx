import { describe, it, expect, afterEach } from "vitest";
import { render, screen, cleanup, within } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";

import authReducer from "@/features/auth/authSlice";
import { HomePage } from "@/features/public/components/HomePage";
import {
  HOME_HEADLINE,
  HOME_SUBLINE,
  HOME_STUDIOS_HEADING,
  HOME_STUDIOS_SENTENCE,
  HOME_STUDIOS_ACTION,
} from "@/features/public/homeCopy";

// The public home page, clients first (LP1, 2026-12-04). Loading / error / empty states: not applicable.
// The page is static and fetches nothing. Signed-in users never reach it (IndexRedirect, router.test.tsx).

function renderHome() {
  const store = configureStore({
    reducer: { auth: authReducer },
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: null, token: null, tenantId: null, role: null, pendingReferralCode: null, impersonation: null } as any,
    },
  });
  return render(
    <Provider store={store}>
      <MemoryRouter>
        <HomePage />
      </MemoryRouter>
    </Provider>,
  );
}

describe("HomePage (clients first)", () => {
  afterEach(cleanup);

  it("has exactly one h1, the client headline, and no wordmark", () => {
    renderHome();
    const h1s = screen.getAllByRole("heading", { level: 1 });
    expect(h1s).toHaveLength(1);
    expect(h1s[0]).toHaveTextContent(HOME_HEADLINE);
    expect(document.querySelector(".font-wordmark")).toBeNull();
    expect(screen.getByText(HOME_SUBLINE)).toBeInTheDocument();
  });

  it("has one main action, Discover studios, and it is the only filled link on the page", () => {
    renderHome();
    const discover = screen.getAllByRole("link", { name: "Discover studios" });
    expect(discover).toHaveLength(1);
    expect(discover[0]).toHaveAttribute("href", "/discover");
    expect(discover[0].className).toContain("bg-primary");
    const filled = screen.getAllByRole("link").filter((a) => /(^|\s)bg-primary(\s|$)/.test(a.className));
    expect(filled).toEqual(discover);
  });

  it("does not link to /register anywhere on the page (header included, since LP1 phase 3)", () => {
    renderHome();
    const registerLinks = screen.getAllByRole("link").filter((a) => a.getAttribute("href") === "/register");
    expect(registerLinks).toHaveLength(0);
  });

  it("has a For studios band: an h2, its sentence, a link to /features and a nav to Features, Pricing and FAQ", () => {
    renderHome();
    expect(screen.getByRole("heading", { level: 2, name: HOME_STUDIOS_HEADING })).toBeInTheDocument();
    expect(screen.getByText(HOME_STUDIOS_SENTENCE)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: HOME_STUDIOS_ACTION })).toHaveAttribute("href", "/features");
    const nav = screen.getByRole("navigation", { name: "For studios" });
    expect(within(nav).getByRole("link", { name: "Features" })).toHaveAttribute("href", "/features");
    expect(within(nav).getByRole("link", { name: "Pricing" })).toHaveAttribute("href", "/pricing");
    expect(within(nav).getByRole("link", { name: "FAQ" })).toHaveAttribute("href", "/faq");
  });

  it("uses no raw violet classes", () => {
    const { container } = renderHome();
    for (const el of Array.from(container.querySelectorAll("main *"))) {
      expect(el.getAttribute("class") ?? "").not.toMatch(/violet-/);
    }
  });
});
