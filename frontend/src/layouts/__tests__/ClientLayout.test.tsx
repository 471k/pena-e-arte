import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { delay, http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import notificationsReducer from "@/features/notifications/notificationsSlice";
import { notificationsApi } from "@/features/notifications/notificationsApi";
import { authApi } from "@/features/auth/authApi";
import { feedbackApi } from "@/features/feedback/feedbackApi";
import { onboardingApi } from "@/features/help/onboardingApi";
import { messagingApi } from "@/features/messaging/messagingApi";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { ClientLayout } from "@/layouts/ClientLayout";
import { policyNoticeApi } from "@/features/policy-notice/policyNoticeApi";
import { MAIN_CONTENT_ID } from "@/shared/components/SkipToContent";

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  // S08: the header names the client's active studio.
  http.get("http://localhost/api/v1/studios/me", () => HttpResponse.json({ id: "s1", name: "Tinta & Alma", timezone: "Europe/Tirane" })),
  http.get("http://localhost/api/v1/notifications", () =>
    HttpResponse.json([]),
  ),
  http.get("http://localhost/api/v1/notifications/unread-count", () => HttpResponse.json({ count: 0 })),
  // No policy notice by default (PRIVACY-NOTICE).
  http.get("http://localhost/api/v1/policy-notice", () => new HttpResponse(null, { status: 204 })),
  http.get("http://localhost/api/v1/auth/my-studios", () =>
    HttpResponse.json([]),
  ),
  // Onboarding tour: complete by default so it doesn't interfere with unrelated assertions.
  http.get("http://localhost/api/v1/support/requests/new-answers", () => HttpResponse.json({ count: 0 })),
  http.get("http://localhost/api/v1/onboarding/tour-status", () =>
    HttpResponse.json({ hasCompletedTour: true }),
  ),
  http.get("http://localhost/api/v1/conversations/unread-count", () =>
    HttpResponse.json(0),
  ),
  // Saved cards off by default (Payments:SavedCardsEnabled, C-9): no "Payment Methods" entry.
  http.get("http://localhost/api/v1/payments/capabilities", () =>
    HttpResponse.json(capabilities(false)),
  ),
);

function capabilities(savedCardsAvailable: boolean, giftCardAndPackageSalesAvailable?: boolean) {
  return {
    cardPaymentsAvailable: true, pokEnvironment: "staging", currency: "ALL",
    cardUnavailableReason: null, savedCardsAvailable, giftCardAndPackageSalesAvailable,
  };
}

function savedCardsOn() {
  server.use(http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json(capabilities(true))));
}

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

type StoreOverrides = {
  readOnlyError?:   string | null;
  studioSuspended?: boolean;
  planLimitError?:  string | null;
  impersonationScopeError?:     string | null;
  impersonationSessionExpired?: boolean;
  emailVerified?: boolean;
};

function makeStore(overrides: StoreOverrides = {}) {
  return configureStore({
    reducer: {
      auth:                            authReducer,
      ui:                              uiReducer,
      notifications:                   notificationsReducer,
      [notificationsApi.reducerPath]:  notificationsApi.reducer,
      [authApi.reducerPath]:           authApi.reducer,
      [onboardingApi.reducerPath]:     onboardingApi.reducer,
      [feedbackApi.reducerPath]:       feedbackApi.reducer,
      [messagingApi.reducerPath]:      messagingApi.reducer,
      [paymentsApi.reducerPath]:       paymentsApi.reducer,
      [studiosApi.reducerPath]:        studiosApi.reducer,
      [policyNoticeApi.reducerPath]:   policyNoticeApi.reducer,
    },
    middleware: (gd) => gd().concat(
      notificationsApi.middleware, authApi.middleware, onboardingApi.middleware, messagingApi.middleware, feedbackApi.middleware,
      paymentsApi.middleware, studiosApi.middleware, policyNoticeApi.middleware,
    ),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "client@test.com", emailVerified: overrides.emailVerified }, token: "fake", tenantId: "t1", role: "client", pendingReferralCode: null, impersonation: null } as any,
      ui:   { readOnlyError: overrides.readOnlyError ?? null, sessionExpired: false, studioSuspended: overrides.studioSuspended ?? false, planLimitError: overrides.planLimitError ?? null, impersonationScopeError: overrides.impersonationScopeError ?? null, impersonationSessionExpired: overrides.impersonationSessionExpired ?? false },
    },
  });
}

function renderLayout(overrides: StoreOverrides = {}, initialPath = "/book") {
  const store = makeStore(overrides);
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[initialPath]}>
        <Routes>
          <Route element={<ClientLayout />}>
            <Route path="/book"          element={<div data-testid="outlet" />} />
            <Route path="/designs"       element={<div data-testid="outlet" />} />
            <Route path="/forms/intake"  element={<div data-testid="outlet" />} />
            <Route path="/forms/consent" element={<div data-testid="outlet" />} />
            <Route path="/clients/me"    element={<div data-testid="outlet" />} />
            <Route path="/clients/me/payment-methods" element={<div data-testid="outlet" />} />
          </Route>
          <Route path="/login" element={<div data-testid="login-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

afterEach(() => { server.resetHandlers(); cleanup(); });

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("ClientLayout", () => {
  it("PRIVACY-NOTICE: the bar about a changed legal text stands above the top bar", async () => {
    server.use(http.get("http://localhost/api/v1/policy-notice", () => HttpResponse.json({
      key: "privacy-2027-01", effectiveDate: "2027-01-05", message: "Our Privacy Policy changes on 5 January 2027.", // gitleaks:allow
    })));
    renderLayout();
    const text = await screen.findByText("Our Privacy Policy changes on 5 January 2027.");
    const top = document.querySelector("header[data-pinned-shell]")!;
    expect(text.compareDocumentPosition(top) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(screen.getByRole("button", { name: "Got it" })).toBeInTheDocument();
  });

  it("the first Tab stop is Skip to content, and Enter moves focus to the page (WCAG 2.4.1)", async () => {
    const user = userEvent.setup();
    renderLayout();
    await screen.findByTestId("outlet");
    await user.tab();
    const skip = screen.getByRole("link", { name: "Skip to content" });
    expect(skip).toHaveFocus();
    await user.keyboard("{Enter}");
    expect(document.getElementById(MAIN_CONTENT_ID)).toHaveFocus();
    expect(document.getElementById(MAIN_CONTENT_ID)).toContainElement(screen.getByTestId("outlet"));
  });

  describe("a client whose email isn't confirmed", () => {
    const notice = () => screen.queryByText(/we sent a link to client@test\.com/i);

    it("sees the notice above the page, on every page but the booking page, which has its own", () => {
      renderLayout({ emailVerified: false }, "/designs");
      // First thing in the content area, under the top bar: the menu beside it keeps its height.
      const main = document.getElementById(MAIN_CONTENT_ID)!;
      expect(main.firstElementChild).toContainElement(notice());
      cleanup();
      renderLayout({ emailVerified: false }, "/book");
      expect(notice()).not.toBeInTheDocument();
    });

    it("sees none once it is", () => {
      renderLayout({ emailVerified: true }, "/designs");
      expect(notice()).not.toBeInTheDocument();
    });
  });

  it("scopes the After Hours palette to its root element (DEC01)", () => {
    renderLayout();
    const themed = document.querySelectorAll<HTMLElement>("[data-theme=\"after-hours\"]");
    expect(themed).toHaveLength(1);
    // The attribute sits on the layout's outermost element: header and page both inherit it.
    expect(themed[0]).toContainElement(screen.getByRole("banner"));
    expect(themed[0]).toContainElement(screen.getByTestId("outlet"));
    expect(themed[0].parentElement?.closest("[data-theme]")).toBeNull();
  });

  it("has the sidebar toggle in the header (always on screen), not inside the sidebar", () => {
    renderLayout();
    const header = screen.getByRole("banner");
    expect(within(header).getByRole("button", { name: "Collapse sidebar" })).toBeInTheDocument();
    const aside = screen.getByRole("complementary", { name: /sidebar/i });
    expect(within(aside).queryByRole("button", { name: /collapse sidebar/i })).not.toBeInTheDocument();
  });

  it("names the TattooOS brand once in the header, and the brand adds no tab stop", () => {
    renderLayout();
    const banner = screen.getByRole("banner");
    // Brand master 1.0.0: one role="img" named TattooOS; the lockup/micro images inside are decorative.
    expect(within(banner).getAllByRole("img", { name: "TattooOS" })).toHaveLength(1);
    const brand = within(banner).getByRole("img", { name: "TattooOS" });
    expect(brand.querySelectorAll("a, button, [tabindex]")).toHaveLength(0);
    expect(brand.querySelectorAll('img[alt=""]').length).toBeGreaterThan(0);
  });

  it("names the client's active studio in the header (S08)", async () => {
    renderLayout();
    expect(await within(screen.getByRole("banner")).findByText("Tinta & Alma")).toBeInTheDocument();
  });

  it("renders the client nav links, categorised", async () => {
    const user = userEvent.setup();
    renderLayout();
    expect(screen.getByRole("link", { name: /book appointment/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^messages$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /my designs/i })).toBeInTheDocument();

    // Forms and Account are collapsed groups until expanded.
    expect(screen.queryByRole("link", { name: /intake forms/i })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^forms$/i }));
    expect(screen.getByRole("link", { name: /intake forms/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /consent forms/i })).toBeInTheDocument();

    expect(screen.queryByRole("link", { name: /my profile/i })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /my account/i }));
    expect(screen.getByRole("link", { name: /my profile/i })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /payment methods/i })).not.toBeInTheDocument();
  });

  it("shows Payment Methods in the Account group only while saved cards are switched on", async () => {
    const user = userEvent.setup();
    savedCardsOn();
    renderLayout();
    await user.click(screen.getByRole("button", { name: /my account/i }));
    expect(await screen.findByRole("link", { name: /payment methods/i })).toBeInTheDocument();
  });

  // C-3 (a): packages aren't sold online, so the menu doesn't offer them. Cards themselves are on in both cases.
  it("has no Packages entry while packages aren't sold online, also when the API doesn't send the switch yet", async () => {
    const user = userEvent.setup();
    for (const salesAvailable of [false, undefined]) {
      server.use(http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json(capabilities(true, salesAvailable))));
      renderLayout();
      // Payment Methods showing means the answer has arrived and was applied.
      await user.click(screen.getByRole("button", { name: /my account/i }));
      await screen.findByRole("link", { name: /payment methods/i });
      expect(screen.queryByRole("link", { name: "Packages" })).not.toBeInTheDocument();
      expect(document.querySelector('a[href="/packages/buy"]')).toBeNull();
      cleanup();
    }
  });

  it("has no Packages entry while the answer is still loading", async () => {
    server.use(http.get("http://localhost/api/v1/payments/capabilities", async () => {
      await delay("infinite");
      return HttpResponse.json(capabilities(true, true));
    }));
    renderLayout();
    await screen.findByRole("link", { name: /my designs/i });
    expect(document.querySelector('a[href="/packages/buy"]')).toBeNull();
  });

  it("shows Packages once they are sold online, without needing saved cards", async () => {
    server.use(http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json(capabilities(false, true))));
    renderLayout();
    expect(await screen.findByRole("link", { name: "Packages" })).toHaveAttribute("href", "/packages/buy");
  });

  it("renders the UserChip with the logged-in user's identifier", () => {
    renderLayout();
    // email prefix "client" becomes the display name (no name field)
    expect(screen.getByText("client")).toBeInTheDocument();
    expect(screen.getByText("Client")).toBeInTheDocument();
  });

  it("does not show Log out as a persistent top-level button", () => {
    renderLayout();
    expect(screen.queryByRole("button", { name: /log out/i })).not.toBeInTheDocument();
  });

  it("reveals Log out inside the user menu dropdown on click", async () => {
    const user = userEvent.setup();
    renderLayout();
    await user.click(screen.getByRole("button", { name: /user menu/i }));
    expect(await screen.findByRole("menuitem", { name: /log out/i })).toBeInTheDocument();
  });

  it("clicking Log out clears the Redux auth state", async () => {
    const user  = userEvent.setup();
    const store = renderLayout();

    await user.click(screen.getByRole("button", { name: /user menu/i }));
    await user.click(await screen.findByRole("menuitem", { name: /log out/i }));

    expect(store.getState().auth.user).toBeNull();
    expect(store.getState().auth.token).toBeNull();
  });

  it("clicking Log out navigates to /login", async () => {
    const user = userEvent.setup();
    renderLayout();

    await user.click(screen.getByRole("button", { name: /user menu/i }));
    await user.click(await screen.findByRole("menuitem", { name: /log out/i }));

    expect(screen.getByTestId("login-page")).toBeInTheDocument();
  });

  it("outlet renders its child route", () => {
    renderLayout({}, "/book");
    expect(screen.getByTestId("outlet")).toBeInTheDocument();
  });

  it("ReadOnlyBanner is hidden when there is no read-only error", () => {
    renderLayout({ readOnlyError: null });
    expect(screen.queryByRole("button", { name: /dismiss/i })).not.toBeInTheDocument();
  });

  it("ReadOnlyBanner is visible when readOnlyError is set in ui state", () => {
    renderLayout({ readOnlyError: "This action is blocked in read-only mode." });
    // A client is told to contact the studio, with no link to owner-only Billing.
    expect(screen.getByText(/contact the studio directly/i)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /manage subscription/i })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /dismiss/i })).toBeInTheDocument();
  });

  it("PlanLimitBanner is hidden when there is no plan limit error", () => {
    renderLayout({ planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false });
    expect(screen.queryByText(/upgrade the plan/i)).not.toBeInTheDocument();
  });

  it("PlanLimitBanner is visible for client role but with no upgrade link (client can't act on billing)", () => {
    renderLayout({ planLimitError: "This studio's plan allows up to 6 artists. Upgrade the plan to continue.", impersonationScopeError: null, impersonationSessionExpired: false });
    expect(screen.getByText(/allows up to 6 artists/i)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /manage subscription/i })).not.toBeInTheDocument();
    expect(screen.getByText(/ask the studio owner to upgrade the plan/i)).toBeInTheDocument();
  });

  it("active nav link gets the primary highlight class", () => {
    renderLayout({}, "/book");
    const bookLink = screen.getByRole("link", { name: /book appointment/i });
    expect(bookLink.className).toMatch(/bg-primary/);
    const designsLink = screen.getByRole("link", { name: /my designs/i });
    expect(designsLink.className).not.toMatch(/bg-primary/);
  });

  it("opens the Account group around the active route, and only highlights My Profile on its own page", async () => {
    savedCardsOn();
    renderLayout({}, "/clients/me/payment-methods");
    expect((await screen.findByRole("link", { name: /payment methods/i })).className).toMatch(/bg-primary/);
    expect(screen.getByRole("button", { name: /my account/i })).toHaveAttribute("aria-expanded", "true");
    expect(screen.getByRole("link", { name: /my profile/i }).className).not.toMatch(/bg-primary/);
  });

  it("SuspensionBanner is hidden when studio is not suspended", () => {
    renderLayout({ studioSuspended: false });
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("SuspensionBanner is visible when studioSuspended is true in ui state", () => {
    renderLayout({ studioSuspended: true });
    expect(screen.getByRole("alert")).toBeInTheDocument();
    expect(screen.getByText(/studio.*suspended/i)).toBeInTheDocument();
  });

  it("SuspensionBanner shows client-role copy mentioning studio contact", () => {
    renderLayout({ studioSuspended: true });
    expect(screen.getByText(/contact the studio/i)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /reactivate your subscription/i })).not.toBeInTheDocument();
  });

  it("renders a mobile nav drawer trigger", () => {
    renderLayout();
    expect(screen.getByRole("button", { name: /open navigation menu/i })).toBeInTheDocument();
  });

  it("opening the drawer and clicking a nav item navigates and closes it", async () => {
    const user = userEvent.setup();
    renderLayout({}, "/book");
    await user.click(screen.getByRole("button", { name: /open navigation menu/i }));

    const drawerDesignsLink = await screen.findAllByRole("link", { name: /my designs/i });
    // Two matches once open: the desktop nav link (hidden lg:flex, still in DOM) and the drawer's.
    expect(drawerDesignsLink.length).toBeGreaterThanOrEqual(1);
    await user.click(drawerDesignsLink[drawerDesignsLink.length - 1]);

    await screen.findByTestId("outlet");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });
});
