import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import notificationsReducer from "@/features/notifications/notificationsSlice";
import { notificationsApi } from "@/features/notifications/notificationsApi";
import { artistsApi } from "@/features/artists/artistsApi";
import type { ArtistResponse } from "@/features/artists/artistsApi";
import { authApi } from "@/features/auth/authApi";
import { feedbackApi } from "@/features/feedback/feedbackApi";
import { onboardingApi } from "@/features/help/onboardingApi";
import { conductReportsApi } from "@/features/conduct-reports/conductReportsApi";
import { messagingApi } from "@/features/messaging/messagingApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { ArtistLayout } from "@/layouts/ArtistLayout";
import { policyNoticeApi } from "@/features/policy-notice/policyNoticeApi";
import { MAIN_CONTENT_ID } from "@/shared/components/SkipToContent";

// ── Seed data ──────────────────────────────────────────────────────────────────

const MY_ARTIST: ArtistResponse = {
  id:              "artist-u2",
  studioId:        "t1",
  userId:          "u2",
  firstName:       "Test",
  lastName:        "Artist",
  email:           "artist@ink.test",
  specializations: [],
  hourlyRate:      null,
  isActive:        true,
  avatarUrl:       null,
  portfolioImages: [],
  slug: null,
  createdAt:       "2024-01-01T00:00:00Z",
  updatedAt:       "2024-01-01T00:00:00Z",
};

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  http.get("http://localhost/api/v1/notifications", () =>
    HttpResponse.json([]),
  ),
  http.get("http://localhost/api/v1/notifications/unread-count", () => HttpResponse.json({ count: 0 })),
  // No policy notice by default (PRIVACY-NOTICE).
  http.get("http://localhost/api/v1/policy-notice", () => new HttpResponse(null, { status: 204 })),
  http.get("http://localhost/api/v1/artists/me", () =>
    HttpResponse.json(MY_ARTIST),
  ),
  // Onboarding tour: complete by default so it doesn't interfere with unrelated assertions.
  http.get("http://localhost/api/v1/support/requests/new-answers", () => HttpResponse.json({ count: 0 })),
  http.get("http://localhost/api/v1/onboarding/tour-status", () =>
    HttpResponse.json({ hasCompletedTour: true }),
  ),
  http.get("http://localhost/api/v1/artists/me/conduct-reports", () =>
    HttpResponse.json([]),
  ),
  http.get("http://localhost/api/v1/conversations/unread-count", () =>
    HttpResponse.json(0),
  ),
  // The layout loads the artist's studio (country + currency) so staff screens can show lek.
  http.get("http://localhost/api/v1/studios/me", () =>
    HttpResponse.json({ id: "t1", countryCode: "AL", currency: "ALL" }),
  ),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

type StoreOverrides = {
  readOnlyError?:   string | null;
  studioSuspended?: boolean;
  planLimitError?:  string | null;
  impersonationScopeError?:     string | null;
  impersonationSessionExpired?: boolean;
};

function makeStore(overrides: StoreOverrides = {}) {
  return configureStore({
    reducer: {
      auth:                            authReducer,
      ui:                              uiReducer,
      notifications:                   notificationsReducer,
      [notificationsApi.reducerPath]:  notificationsApi.reducer,
      [artistsApi.reducerPath]:        artistsApi.reducer,
      [onboardingApi.reducerPath]:     onboardingApi.reducer,
      [feedbackApi.reducerPath]:       feedbackApi.reducer,
      [authApi.reducerPath]:           authApi.reducer,
      [conductReportsApi.reducerPath]: conductReportsApi.reducer,
      [messagingApi.reducerPath]:      messagingApi.reducer,
      [studiosApi.reducerPath]:        studiosApi.reducer,
      [policyNoticeApi.reducerPath]:   policyNoticeApi.reducer,
    },
    middleware: (gd) => gd().concat(
      notificationsApi.middleware, artistsApi.middleware, onboardingApi.middleware, feedbackApi.middleware,
      authApi.middleware, conductReportsApi.middleware, messagingApi.middleware, studiosApi.middleware,
      policyNoticeApi.middleware,
    ),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u2", email: "artist@ink.test" }, token: "fake", tenantId: "t1", role: "artist", pendingReferralCode: null, impersonation: null } as any,
      ui:   { readOnlyError: overrides.readOnlyError ?? null, sessionExpired: false, studioSuspended: overrides.studioSuspended ?? false, planLimitError: overrides.planLimitError ?? null, impersonationScopeError: overrides.impersonationScopeError ?? null, impersonationSessionExpired: overrides.impersonationSessionExpired ?? false },
    },
  });
}

function renderLayout(overrides: StoreOverrides = {}, initialPath = "/schedule") {
  const store = makeStore(overrides);
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[initialPath]}>
        <Routes>
          <Route element={<ArtistLayout />}>
            <Route path="/schedule"                element={<div data-testid="outlet" />} />
            <Route path="/clients"                 element={<div data-testid="outlet" />} />
            <Route path="/designs"                 element={<div data-testid="outlet" />} />
            <Route path="/forms/intake"            element={<div data-testid="outlet" />} />
            <Route path="/forms/consent"           element={<div data-testid="outlet" />} />
            <Route path="/deposit-rules"           element={<div data-testid="outlet" />} />
            <Route path="/notifications"           element={<div data-testid="outlet" />} />
            <Route path="/artists/:id"             element={<div data-testid="portfolio-page" />} />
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

describe("ArtistLayout", () => {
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

  it("renders the static artist nav links, categorised", async () => {
    const user = userEvent.setup();
    renderLayout();
    for (const heading of ["Clients", "Creative", "Setup", "Me"]) {
      // "Clients" is both a section heading and a link — heading is the non-link match
      expect(screen.getAllByText(heading).length).toBeGreaterThan(0);
    }
    expect(screen.getByRole("link", { name: /^schedule$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^clients$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^messages$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^designs$/i })).toBeInTheDocument();
    // Forms & rules is a collapsed group until expanded.
    expect(screen.queryByRole("link", { name: /intake forms/i })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /forms & rules/i }));
    expect(screen.getByRole("link", { name: /intake forms/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /consent forms/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /deposit rules/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /notifications/i })).toBeInTheDocument();
  });

  it("shows 'My Portfolio' nav link once the artist record loads", async () => {
    renderLayout();
    expect(await screen.findByRole("link", { name: /my portfolio/i })).toBeInTheDocument();
  });

  it("'My Portfolio' link points to the artist's own profile page", async () => {
    renderLayout();
    const link = await screen.findByRole("link", { name: /my portfolio/i });
    expect(link).toHaveAttribute("href", `/artists/${MY_ARTIST.id}`);
  });

  it("renders the UserChip with the logged-in artist's identifier", () => {
    renderLayout();
    expect(screen.getByText("artist")).toBeInTheDocument();
    expect(screen.getByText("Artist")).toBeInTheDocument();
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
    renderLayout({}, "/schedule");
    expect(screen.getByTestId("outlet")).toBeInTheDocument();
  });

  it("ReadOnlyBanner is hidden when there is no read-only error", () => {
    renderLayout({ readOnlyError: null });
    expect(screen.queryByRole("button", { name: /dismiss/i })).not.toBeInTheDocument();
  });

  it("ReadOnlyBanner is visible when readOnlyError is set in ui state", () => {
    renderLayout({ readOnlyError: "Grace period: studio is in read-only mode." });
    // An artist gets their own sentence, not the server's owner-facing one, and no link to owner-only Billing.
    expect(screen.getByText(/studio owner can sort this out/i)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /manage subscription/i })).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /dismiss/i })).toBeInTheDocument();
  });

  it("PlanLimitBanner is hidden when there is no plan limit error", () => {
    renderLayout({ planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false });
    expect(screen.queryByText(/upgrade the plan/i)).not.toBeInTheDocument();
  });

  it("PlanLimitBanner is visible for artist role but with no upgrade link (artist can't act on billing)", () => {
    renderLayout({ planLimitError: "This studio's plan allows up to 6 artists. Upgrade the plan to continue.", impersonationScopeError: null, impersonationSessionExpired: false });
    expect(screen.getByText(/allows up to 6 artists/i)).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /manage subscription/i })).not.toBeInTheDocument();
    expect(screen.getByText(/ask the studio owner to upgrade the plan/i)).toBeInTheDocument();
  });

  it("active nav link gets the primary background class", () => {
    renderLayout({}, "/schedule");
    const scheduleLink = screen.getByRole("link", { name: /^schedule$/i });
    expect(scheduleLink.className).toMatch(/bg-primary/);
    const clientsLink = screen.getByRole("link", { name: /^clients$/i });
    expect(clientsLink.className).not.toMatch(/bg-primary/);
  });

  it("SuspensionBanner is hidden when studio is not suspended", () => {
    renderLayout({ studioSuspended: false });
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("SuspensionBanner is visible when studioSuspended is true in ui state", () => {
    renderLayout({ studioSuspended: true });
    expect(screen.getByRole("alert")).toBeInTheDocument();
    expect(screen.getByText(/studio's account has been suspended/i)).toBeInTheDocument();
  });

  it("SuspensionBanner shows artist-role copy (not owner reactivation link)", () => {
    renderLayout({ studioSuspended: true });
    expect(screen.queryByRole("link", { name: /reactivate your subscription/i })).not.toBeInTheDocument();
    expect(screen.getByText(/contact your studio owner/i)).toBeInTheDocument();
  });

  it("renders a mobile nav drawer trigger", () => {
    renderLayout();
    expect(screen.getByRole("button", { name: /open navigation menu/i })).toBeInTheDocument();
  });

  it("opening the drawer includes the conditional 'My Portfolio' item once the artist record loads", async () => {
    const user = userEvent.setup();
    renderLayout();
    await user.click(screen.getByRole("button", { name: /open navigation menu/i }));

    const portfolioLinks = await screen.findAllByRole("link", { name: /my portfolio/i });
    expect(portfolioLinks.length).toBeGreaterThanOrEqual(1);
  });

  it("opening the drawer and clicking a nav item navigates and closes it", async () => {
    const user = userEvent.setup();
    renderLayout({}, "/schedule");
    await user.click(screen.getByRole("button", { name: /open navigation menu/i }));

    const clientsLinks = await screen.findAllByRole("link", { name: /^clients$/i });
    await user.click(clientsLinks[clientsLinks.length - 1]);

    await screen.findByTestId("outlet");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });
});
