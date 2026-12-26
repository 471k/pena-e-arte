import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { delay, http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import notificationsReducer from "@/features/notifications/notificationsSlice";
import { billingApi } from "@/features/billing/billingApi";
import { studiosApi } from "@/features/studios/studiosApi";
import type { StudioResponse } from "@/features/studios/studiosApi";
import { notificationsApi } from "@/features/notifications/notificationsApi";
import { authApi } from "@/features/auth/authApi";
import { feedbackApi } from "@/features/feedback/feedbackApi";
import { onboardingApi } from "@/features/help/onboardingApi";
import { artistsApi } from "@/features/artists/artistsApi";
import { conductReportsApi } from "@/features/conduct-reports/conductReportsApi";
import { messagingApi } from "@/features/messaging/messagingApi";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { OwnerLayout } from "@/layouts/OwnerLayout";
import { policyNoticeApi } from "@/features/policy-notice/policyNoticeApi";
import { MAIN_CONTENT_ID } from "@/shared/components/SkipToContent";

// ── Seed data ──────────────────────────────────────────────────────────────────

const ACTIVE_STUDIO: StudioResponse = {
  id:                   "stud-0001",
  name:                 "Ink Soul",
  slug:                 "ink-soul",
  city:                 "Porto",
  latitude:             41.1,
  longitude:            -8.6,
  showPlatformBranding: true,
  allowBrandingRemoval: false, allowApiAccess: false,
  trialExpiresAt:       "2099-01-01T00:00:00Z",
  createdAt:            "2024-01-01T00:00:00Z",
  isActive:             true,
  slugLockedAt:         null,
  phoneNumber:          null,
  instagramHandle:      null,
  nipt:                 null,
  isSolo:               false,
  isPublished:          true,
  timezone:             "Europe/Tirane",
  addressLine1:         null,
  addressLine2:         null,
  postalCode:           null,
  countryCode: "AL",
  currency: "EUR",
  currencyLocked: false,
};

const SUSPENDED_STUDIO: StudioResponse = { ...ACTIVE_STUDIO, isActive: false };

const MY_ARTIST_PROFILE = {
  id:              "art-owner-1",
  studioId:        "stud-0001",
  userId:          "u3",
  firstName:       "Owner",
  lastName:        "Artist",
  email:           "owner@ink.test",
  specializations: [],
  hourlyRate:      null,
  isActive:        true,
  avatarUrl:       null,
  portfolioImages: [],
  slug:            "owner-artist",
  createdAt:       "2026-01-01T00:00:00Z",
  updatedAt:       "2026-01-01T00:00:00Z",
};

const SUBSCRIPTION_ACTIVE = {
  id:                   "sub-0001",
  studioId:             "stud-0001",
  planId:               null,
  pendingPlanId:        null,
  status:               "Active",
  trialExpiresAt:       "2099-01-01T00:00:00Z",
  currentPeriodEnd:     "2099-02-01T00:00:00Z",
  gracePeriodEnd:       "2099-02-08T00:00:00Z",
};

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  http.get("http://localhost/api/v1/billing/subscription", () =>
    HttpResponse.json(SUBSCRIPTION_ACTIVE),
  ),
  http.get("http://localhost/api/v1/studios/me", () =>
    HttpResponse.json(ACTIVE_STUDIO),
  ),
  http.get("http://localhost/api/v1/notifications", () =>
    HttpResponse.json([]),
  ),
  http.get("http://localhost/api/v1/notifications/unread-count", () => HttpResponse.json({ count: 0 })),
  // No policy notice by default (PRIVACY-NOTICE).
  http.get("http://localhost/api/v1/policy-notice", () => new HttpResponse(null, { status: 204 })),
  // Onboarding tour: complete by default so it doesn't interfere with unrelated assertions.
  http.get("http://localhost/api/v1/support/requests/new-answers", () => HttpResponse.json({ count: 0 })),
  http.get("http://localhost/api/v1/onboarding/tour-status", () =>
    HttpResponse.json({ hasCompletedTour: true }),
  ),
  // No linked artist profile by default — a normal 404, same as ArtistLayout expects for every artist.
  http.get("http://localhost/api/v1/artists/me", () =>
    HttpResponse.json({ message: "Not found" }, { status: 404 }),
  ),
  http.get("http://localhost/api/v1/studios/me/conduct-reports", () =>
    HttpResponse.json([]),
  ),
  http.get("http://localhost/api/v1/artists/me/conduct-reports", () =>
    HttpResponse.json([]),
  ),
  http.get("http://localhost/api/v1/support/studio-requests", () =>
    HttpResponse.json({ items: [], totalCount: 0, page: 1, pageSize: 1 }),
  ),
  http.get("http://localhost/api/v1/conversations/unread-count", () =>
    HttpResponse.json(0),
  ),
  // Gift cards and packages aren't sold online (Payments:GiftCardAndPackageSalesEnabled, C-3), as everywhere today.
  http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json(capabilities(false))),
);

function capabilities(giftCardAndPackageSalesAvailable: boolean) {
  return {
    cardPaymentsAvailable: true, pokEnvironment: "staging", currency: "EUR", cardUnavailableReason: null,
    savedCardsAvailable: true, giftCardAndPackageSalesAvailable,
  };
}

function salesOn() {
  server.use(http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json(capabilities(true))));
}

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

type StoreOverrides = {
  readOnlyError?:  string | null;
  planLimitError?: string | null;
  impersonationScopeError?:     string | null;
  impersonationSessionExpired?: boolean;
  emailVerified?: boolean;
  /** A TattooOS admin looking at the studio. */
  impersonation?: object;
};

function makeStore(overrides: StoreOverrides = {}) {
  return configureStore({
    reducer: {
      auth:                            authReducer,
      ui:                              uiReducer,
      notifications:                   notificationsReducer,
      [billingApi.reducerPath]:        billingApi.reducer,
      [studiosApi.reducerPath]:        studiosApi.reducer,
      [notificationsApi.reducerPath]:  notificationsApi.reducer,
      [onboardingApi.reducerPath]:     onboardingApi.reducer,
      [feedbackApi.reducerPath]:       feedbackApi.reducer,
      [authApi.reducerPath]:           authApi.reducer,
      [artistsApi.reducerPath]:        artistsApi.reducer,
      [conductReportsApi.reducerPath]: conductReportsApi.reducer,
      [messagingApi.reducerPath]:      messagingApi.reducer,
      [paymentsApi.reducerPath]:       paymentsApi.reducer,
      [policyNoticeApi.reducerPath]:   policyNoticeApi.reducer,
    },
    middleware: (gd) => gd().concat(
      billingApi.middleware, studiosApi.middleware, notificationsApi.middleware, onboardingApi.middleware, feedbackApi.middleware,
      authApi.middleware, artistsApi.middleware, conductReportsApi.middleware, messagingApi.middleware,
      paymentsApi.middleware, policyNoticeApi.middleware,
    ),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u3", email: "owner@ink.test", emailVerified: overrides.emailVerified }, token: "fake", tenantId: "t1", role: "owner", pendingReferralCode: null, impersonation: overrides.impersonation ?? null } as any,
      ui:   { readOnlyError: overrides.readOnlyError ?? null, sessionExpired: false, studioSuspended: false, planLimitError: overrides.planLimitError ?? null, impersonationScopeError: overrides.impersonationScopeError ?? null, impersonationSessionExpired: overrides.impersonationSessionExpired ?? false },
    },
  });
}

function renderLayout(overrides: StoreOverrides = {}, initialPath = "/dashboard") {
  const store = makeStore(overrides);
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[initialPath]}>
        <Routes>
          <Route element={<OwnerLayout />}>
            <Route path="/dashboard"   element={<div data-testid="outlet" />} />
            <Route path="/schedule"    element={<div data-testid="outlet" />} />
            <Route path="/artists"     element={<div data-testid="outlet" />} />
            <Route path="/artists/:id" element={<div data-testid="artist-outlet" />} />
            <Route path="/earnings"    element={<div data-testid="earnings-outlet" />} />
            <Route path="/clients"     element={<div data-testid="outlet" />} />
            <Route path="/designs"     element={<div data-testid="outlet" />} />
            <Route path="/payments"    element={<div data-testid="outlet" />} />
            <Route path="/billing"     element={<div data-testid="outlet" />} />
            <Route path="/studios/me"  element={<div data-testid="outlet" />} />
          </Route>
          <Route path="/login" element={<div data-testid="login-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

async function expandGroup(user: ReturnType<typeof userEvent.setup>, name: RegExp) {
  await user.click(screen.getByRole("button", { name }));
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("OwnerLayout", () => {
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

  describe("an owner whose email isn't confirmed", () => {
    const notice = () => screen.queryByText(/requests to join a studio appear here once it's confirmed/i);
    const studioIs = (isSolo: boolean) =>
      server.use(http.get("http://localhost/api/v1/studios/me", () => HttpResponse.json({ ...ACTIVE_STUDIO, isSolo })));

    it("sees the notice in a solo studio, whose owner can be asked to join another", async () => {
      studioIs(true);
      renderLayout({ emailVerified: false });
      await waitFor(() => expect(notice()).toBeInTheDocument());
    });

    it.each([["in a studio with a team", false, false], ["once it is confirmed", true, true]])("sees none %s", async (_case, isSolo, emailVerified) => {
      studioIs(isSolo);
      const store = renderLayout({ emailVerified });
      await waitFor(() => expect(studiosApi.endpoints.getMyStudio.select()(store.getState()).data?.isSolo).toBe(isSolo));
      expect(notice()).not.toBeInTheDocument();
    });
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

  it("names the TattooOS brand once in the header, and the brand adds no tab stop", () => {
    renderLayout();
    const banner = screen.getByRole("banner");
    // Brand master 1.0.0: one role="img" named TattooOS; the lockup/micro images inside are decorative.
    expect(within(banner).getAllByRole("img", { name: "TattooOS" })).toHaveLength(1);
    const brand = within(banner).getByRole("img", { name: "TattooOS" });
    expect(brand.querySelectorAll("a, button, [tabindex]")).toHaveLength(0);
    expect(brand.querySelectorAll('img[alt=""]').length).toBeGreaterThan(0);
  });

  it("renders the owner nav grouped into labelled sections with expandable categories", async () => {
    const user = userEvent.setup();
    renderLayout();
    for (const heading of ["Operations", "Sales", "Growth", "Studio"]) {
      expect(screen.getByText(heading)).toBeInTheDocument();
    }
    // Always-visible top-level links.
    expect(screen.getByRole("link", { name: /^dashboard$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^schedule$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^messages$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^reports$/i })).toBeInTheDocument();

    // Everything else sits in a collapsed category until it is expanded.
    expect(screen.queryByRole("link", { name: /^artists$/i })).not.toBeInTheDocument();
    await expandGroup(user, /^people$/i);
    expect(screen.getByRole("link", { name: /^artists$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^clients$/i })).toBeInTheDocument();
    await expandGroup(user, /^client work$/i);
    expect(screen.getByRole("link", { name: /^designs$/i })).toBeInTheDocument();
    await expandGroup(user, /^payments$/i);
    expect(screen.getByRole("link", { name: /^payments$/i })).toBeInTheDocument();
    await expandGroup(user, /^manage studio/i);
    expect(screen.getByRole("link", { name: /^billing$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /studio settings/i })).toBeInTheDocument();
  });

  // C-3 (a): with nothing else on sale the Catalog group would hold one link, so Services stands on its own.
  it("shows a plain Services link, no Catalog group, Packages or Gift Cards, while they aren't sold online", async () => {
    const store = renderLayout();
    await waitFor(() =>
      expect(paymentsApi.endpoints.getPaymentCapabilities.select()(store.getState()).status).toBe("fulfilled"));
    expect(screen.queryByRole("button", { name: /^catalog$/i })).not.toBeInTheDocument();
    const services = screen.getByRole("link", { name: "Services" });
    expect(services).toHaveAttribute("href", "/services");
    // The tour's "Build your service catalog" step points here.
    expect(services).toHaveAttribute("data-tour", "owner-services-nav");
    expect(document.querySelector('a[href="/packages"], a[href="/gift-cards"]')).toBeNull();
  });

  it("shows the Catalog group with all three once they are sold online, with the same tour target", async () => {
    const user = userEvent.setup();
    salesOn();
    renderLayout();
    await user.click(await screen.findByRole("button", { name: /^catalog$/i }));
    expect(screen.getByRole("link", { name: "Services" })).toHaveAttribute("data-tour", "owner-services-nav");
    expect(screen.getByRole("link", { name: "Packages" })).toHaveAttribute("href", "/packages");
    expect(screen.getByRole("link", { name: "Gift Cards" })).toHaveAttribute("href", "/gift-cards");
  });

  it("quick search finds neither page while they aren't sold online, and both once they are", async () => {
    const user = userEvent.setup();
    const pagesFor = async (text: string): Promise<string[]> => {
      await user.keyboard("{Control>}k{/Control}");
      const box = await screen.findByRole("combobox");
      await user.type(box, text);
      // The Help group still finds the Packages and Gift cards articles, which say why: only the pages matter here.
      const pages = screen.queryByRole("group", { name: "Pages" });
      const labels = pages ? within(pages).getAllByRole("option").map((o) => o.textContent ?? "") : [];
      await user.keyboard("{Escape}");
      await waitFor(() => expect(screen.queryByRole("combobox")).not.toBeInTheDocument());
      return labels;
    };
    renderLayout();
    await screen.findByTestId("outlet");
    // A positive control: the search does list pages.
    expect((await pagesFor("services")).join("|")).toMatch(/Services/);
    expect((await pagesFor("packages")).join("|")).not.toMatch(/Packages/);
    expect((await pagesFor("gift")).join("|")).not.toMatch(/Gift Cards/);
    cleanup();

    salesOn();
    renderLayout();
    await screen.findByRole("button", { name: /^catalog$/i });
    expect((await pagesFor("packages")).join("|")).toMatch(/Packages/);
    expect((await pagesFor("gift")).join("|")).toMatch(/Gift Cards/);
  });

  // OWNER-DASHBOARD D4 (2.10): Conduct Reports is "Client conduct" inside Manage studio, its count on the closed group.
  it("Client conduct sits in Manage studio, with the same page and tour anchor", async () => {
    const user = userEvent.setup();
    renderLayout();
    expect(screen.queryByRole("link", { name: /conduct/i })).not.toBeInTheDocument();
    await expandGroup(user, /^manage studio/i);
    const link = screen.getByRole("link", { name: /^client conduct$/i });
    expect(link).toHaveAttribute("href", "/conduct-reports");
    expect(link).toHaveAttribute("data-tour", "owner-conduct-reports-nav");
  });

  it("the open conduct reports count shows on the closed Manage studio group", async () => {
    server.use(http.get("http://localhost/api/v1/studios/me/conduct-reports", () =>
      HttpResponse.json([{ id: "r1" }, { id: "r2" }])));
    renderLayout();
    const group = await screen.findByRole("button", { name: /^manage studio/i });
    await waitFor(() => expect(group).toHaveTextContent(/2/));
  });

  describe("SUPPORT-ASSISTANT 17.2: Support requests in Manage studio", () => {
    const requests = (totalCount: number) => {
      const asked: string[] = [];
      server.use(http.get("http://localhost/api/v1/support/studio-requests", ({ request }) => {
        asked.push(new URL(request.url).search);
        return HttpResponse.json({ items: [], totalCount, page: 1, pageSize: 1 });
      }));
      return asked;
    };

    it("counts the open ones on the closed group and on the link", async () => {
      const user = userEvent.setup();
      const asked = requests(4);
      renderLayout();
      const group = await screen.findByRole("button", { name: /^manage studio/i });
      await waitFor(() => expect(group).toHaveTextContent(/4/));
      expect(asked).toEqual(["?status=Open&pageSize=1"]);
      await user.click(group);
      expect(screen.getByRole("link", { name: /^support requests/i })).toHaveAttribute("href", "/support-requests");
    });

    it("isn't there for a TattooOS admin looking at the studio, and nothing is asked", async () => {
      const user = userEvent.setup();
      const asked = requests(4);
      renderLayout({ impersonation: { studioName: "Ink Soul", expiresAt: "2099-01-01T00:00:00Z" } });
      await expandGroup(user, /^manage studio/i);
      expect(screen.getByRole("link", { name: /^client conduct$/i })).toBeInTheDocument();
      expect(screen.queryByRole("link", { name: /^support requests/i })).not.toBeInTheDocument();
      expect(asked).toEqual([]);
    });
  });

  it("an owner with an artist profile gets no 'My artist profile' group: the switch leads there", async () => {
    server.use(http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json(MY_ARTIST_PROFILE)));
    renderLayout();
    await screen.findByRole("tab", { name: /artist/i });
    expect(screen.queryByText(/^my artist profile$/i)).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /^my portfolio$/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /^my earnings$/i })).not.toBeInTheDocument();
  });

  it("Notifications is not a top-nav link (access via header bell icon)", () => {
    renderLayout();
    // The NotificationBell in the header handles notifications — no nav link
    expect(screen.queryByRole("link", { name: /^notifications$/i })).not.toBeInTheDocument();
  });

  it("renders the UserChip with the logged-in owner's identifier", () => {
    renderLayout();
    expect(screen.getByText("owner")).toBeInTheDocument();
    expect(screen.getByText("Owner")).toBeInTheDocument();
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
    renderLayout({}, "/dashboard");
    expect(screen.getByTestId("outlet")).toBeInTheDocument();
  });

  it("ReadOnlyBanner is hidden when there is no read-only error", () => {
    renderLayout({ readOnlyError: null });
    expect(screen.queryByRole("button", { name: /dismiss/i })).not.toBeInTheDocument();
  });

  it("ReadOnlyBanner is visible when readOnlyError is set in ui state", () => {
    renderLayout({ readOnlyError: "Studio is in grace period — read-only mode." });
    expect(screen.getByText(/read-only mode/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /dismiss/i })).toBeInTheDocument();
  });

  it("PlanLimitBanner is hidden when there is no plan limit error", () => {
    renderLayout({ planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false });
    expect(screen.queryByText(/upgrade the plan/i)).not.toBeInTheDocument();
  });

  it("PlanLimitBanner is visible when planLimitError is set in ui state", () => {
    renderLayout({ planLimitError: "This studio's plan allows up to 6 artists. Upgrade the plan to continue.", impersonationScopeError: null, impersonationSessionExpired: false });
    expect(screen.getByText(/allows up to 6 artists/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /manage subscription/i })).toBeInTheDocument();
  });

  it("SuspensionBanner is hidden when the studio is active", async () => {
    renderLayout();
    // Wait for the getMyStudio query to settle, then assert banner absent
    await screen.findByTestId("outlet");
    expect(screen.queryByText(/studio has been suspended/i)).not.toBeInTheDocument();
  });

  it("SuspensionBanner is visible when the studio is suspended", async () => {
    server.use(
      http.get("http://localhost/api/v1/studios/me", () =>
        HttpResponse.json(SUSPENDED_STUDIO),
      ),
    );

    renderLayout();

    expect(await screen.findByText(/studio has been suspended/i)).toBeInTheDocument();
  });

  it("SuspensionBanner stays hidden when the studios/me query fails", async () => {
    server.use(
      http.get("http://localhost/api/v1/studios/me", () =>
        HttpResponse.json({ message: "Server error" }, { status: 500 }),
      ),
    );

    renderLayout();
    await screen.findByTestId("outlet");

    expect(screen.queryByText(/studio has been suspended/i)).not.toBeInTheDocument();
  });

  it("SuspensionBanner stays hidden when isActive is absent from the response", async () => {
    // Simulates a partial/unexpected API response shape — isActive omitted
    server.use(
      http.get("http://localhost/api/v1/studios/me", () =>
        HttpResponse.json({ id: "stud-0001", name: "Ink Soul" }),
      ),
    );

    renderLayout();
    await screen.findByTestId("outlet");

    expect(screen.queryByText(/studio has been suspended/i)).not.toBeInTheDocument();
  });

  it("active nav link gets the primary highlight class", () => {
    renderLayout({}, "/dashboard");
    const dashboardLink = screen.getByRole("link", { name: /^dashboard$/i });
    expect(dashboardLink.className).toMatch(/bg-primary/);
    const scheduleLink = screen.getByRole("link", { name: /^schedule$/i });
    expect(scheduleLink.className).not.toMatch(/bg-primary/);
  });

  it("opens the category holding the active route on load, leaving the others collapsed", () => {
    renderLayout({}, "/artists");
    expect(screen.getByRole("button", { name: /^people$/i })).toHaveAttribute("aria-expanded", "true");
    expect(screen.getByRole("link", { name: /^artists$/i }).className).toMatch(/bg-primary/);
    expect(screen.getByRole("button", { name: /^manage studio$/i })).toHaveAttribute("aria-expanded", "false");
  });

  it("the sidebar collapses to an icon rail", async () => {
    const user = userEvent.setup();
    renderLayout();
    await user.click(screen.getByRole("button", { name: /collapse sidebar/i }));
    expect(screen.queryByText("Operations")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /expand sidebar/i })).toBeInTheDocument();
  });

  it("renders a mobile nav drawer trigger", () => {
    renderLayout();
    expect(screen.getByRole("button", { name: /open navigation menu/i })).toBeInTheDocument();
  });

  it("opening the drawer and clicking a nav item navigates and closes it", async () => {
    const user = userEvent.setup();
    renderLayout({}, "/dashboard");
    await user.click(screen.getByRole("button", { name: /open navigation menu/i }));

    // The drawer renders the same groups: expand People inside it, then follow Artists.
    const drawer = await screen.findByRole("dialog");
    await user.click(within(drawer).getByRole("button", { name: /^people$/i }));
    await user.click(within(drawer).getByRole("link", { name: /^artists$/i }));

    await screen.findByTestId("outlet");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  // ── Owner/Artist mode switcher (2026-09-17) ──────────────────────────────────

  it("does not render the Owner/Artist switcher when the owner has no linked artist profile", async () => {
    renderLayout();
    await screen.findByTestId("outlet");
    expect(screen.queryByRole("tablist", { name: /switch between owner and artist/i })).not.toBeInTheDocument();
  });

  it("renders the Owner/Artist switcher once the owner has a linked artist profile", async () => {
    server.use(
      http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json(MY_ARTIST_PROFILE)),
    );

    renderLayout();

    expect(await screen.findByRole("tab", { name: /artist/i })).toBeInTheDocument();
    expect(screen.getByRole("tab", { name: /owner/i })).toBeInTheDocument();
  });

  it("clicking Artist in the switcher navigates to the owner's own artist profile", async () => {
    server.use(
      http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json(MY_ARTIST_PROFILE)),
    );
    const user = userEvent.setup();
    renderLayout();

    await user.click(await screen.findByRole("tab", { name: /artist/i }));

    expect(await screen.findByTestId("artist-outlet")).toBeInTheDocument();
  });

  it("clicking Owner in the switcher navigates back to the dashboard", async () => {
    server.use(
      http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json(MY_ARTIST_PROFILE)),
    );
    const user = userEvent.setup();
    renderLayout({}, "/artists/art-owner-1");
    await screen.findByTestId("artist-outlet");

    await user.click(await screen.findByRole("tab", { name: /owner/i }));

    expect(await screen.findByTestId("outlet")).toBeInTheDocument();
  });

  // ── The switch on a phone (owner phone-navigation patch, 2026-11-12) ───────────
  // Below sm the header switch is hidden (hidden sm:flex) and the nav drawer is the only navigation,
  // so the drawer carries the same switch. jsdom applies no CSS, so these assert what the drawer holds;
  // e2e/owner-phone-navigation.spec.ts checks it at a real 390px width.

  it("the nav drawer carries the Owner/Artist switch for an owner with an artist profile", async () => {
    server.use(
      http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json(MY_ARTIST_PROFILE)),
    );
    const user = userEvent.setup();
    renderLayout();
    await screen.findByRole("tab", { name: /artist/i }); // the header copy, once the profile has loaded

    await user.click(screen.getByRole("button", { name: /open navigation menu/i }));
    const drawer = await screen.findByRole("dialog");
    const drawerSwitch = within(drawer).getByRole("tablist", { name: /switch between owner and artist/i });
    expect(within(drawerSwitch).getByRole("tab", { name: /owner/i })).toHaveAttribute("aria-selected", "true");
    expect(within(drawerSwitch).getByRole("tab", { name: /artist/i })).toHaveAttribute("aria-selected", "false");
  });

  it("Artist in the drawer switch enters artist mode, closes the drawer and swaps the menu", async () => {
    server.use(
      http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json(MY_ARTIST_PROFILE)),
    );
    const user = userEvent.setup();
    renderLayout();
    await screen.findByRole("tab", { name: /artist/i });

    await user.click(screen.getByRole("button", { name: /open navigation menu/i }));
    await user.click(within(await screen.findByRole("dialog")).getByRole("tab", { name: /artist/i }));

    expect(await screen.findByTestId("artist-outlet")).toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();

    // Reopened, the drawer shows the artist menu with Today, and the switch now says Artist.
    await user.click(screen.getByRole("button", { name: /open navigation menu/i }));
    const drawer = await screen.findByRole("dialog");
    expect(within(drawer).getByRole("link", { name: /^today$/i })).toHaveAttribute("href", "/today");
    expect(within(drawer).getByRole("tab", { name: /artist/i })).toHaveAttribute("aria-selected", "true");
  });

  it("Owner in the drawer switch returns to the dashboard and closes the drawer", async () => {
    server.use(
      http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json(MY_ARTIST_PROFILE)),
    );
    const user = userEvent.setup();
    renderLayout({}, "/artists/art-owner-1");
    await screen.findByTestId("artist-outlet");
    await screen.findByRole("tab", { name: /owner/i });

    await user.click(screen.getByRole("button", { name: /open navigation menu/i }));
    await user.click(within(await screen.findByRole("dialog")).getByRole("tab", { name: /owner/i }));

    expect(await screen.findByTestId("outlet")).toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("the drawer switch is reachable and works from the keyboard", async () => {
    server.use(
      http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json(MY_ARTIST_PROFILE)),
    );
    const user = userEvent.setup();
    renderLayout();
    await screen.findByRole("tab", { name: /artist/i });

    await user.click(screen.getByRole("button", { name: /open navigation menu/i }));
    const drawer = await screen.findByRole("dialog");
    const artistTab = within(drawer).getByRole("tab", { name: /artist/i });

    // Tab through the drawer until focus lands on the switch's Artist button, then activate it.
    for (let i = 0; i < 10 && document.activeElement !== artistTab; i++) await user.tab();
    expect(artistTab).toHaveFocus();
    await user.keyboard("{Enter}");

    expect(await screen.findByTestId("artist-outlet")).toBeInTheDocument();
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("the drawer has no Owner/Artist switch for an owner without an artist profile", async () => {
    const user = userEvent.setup();
    renderLayout();
    await screen.findByTestId("outlet");

    await user.click(screen.getByRole("button", { name: /open navigation menu/i }));
    const drawer = await screen.findByRole("dialog");
    expect(within(drawer).queryByRole("tablist", { name: /switch between owner and artist/i })).not.toBeInTheDocument();
    // Nor in the header, at any width.
    expect(screen.queryAllByRole("tablist", { name: /switch between owner and artist/i })).toHaveLength(0);
  });

  // ── Context-scoped nav: owner vs artist menu (2026-09-17) ────────────────────
  // The owner and their own dual-role artist identity must each see only their own specific
  // menu — the artist context must not be cluttered with owner-only studio-management items,
  // and vice versa.

  it("owner mode shows only owner-management nav items, not artist-only ones", async () => {
    server.use(
      http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json(MY_ARTIST_PROFILE)),
    );
    renderLayout({}, "/dashboard");
    await screen.findByTestId("outlet");

    const user = userEvent.setup();
    await expandGroup(user, /^manage studio/i);
    expect(screen.getByRole("link", { name: /^billing$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /studio settings/i })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /forms & rules/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /consent forms/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /^owner dashboard$/i })).not.toBeInTheDocument();
    // Artist-mode links are the only ones scoped with ?artistId= — none may leak into owner mode.
    expect(document.querySelector('a[href*="artistId="]')).toBeNull();
  });

  it("artist mode (on the owner's own artist profile) shows only artist-relevant nav items", async () => {
    server.use(
      http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json(MY_ARTIST_PROFILE)),
    );
    renderLayout({}, "/artists/art-owner-1");
    await screen.findByTestId("artist-outlet");

    const user = userEvent.setup();
    await user.click(await screen.findByRole("button", { name: /forms & rules/i }));
    expect(screen.getByRole("link", { name: /consent forms/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /intake forms/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /conduct reports/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^owner dashboard$/i })).toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /^billing$/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /studio settings/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /promo codes/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /booth rent/i })).not.toBeInTheDocument();
  });

  it("artist mode's Schedule and Conduct Reports links carry the owner's own artistId", async () => {
    server.use(
      http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json(MY_ARTIST_PROFILE)),
    );
    renderLayout({}, "/artists/art-owner-1");
    await screen.findByTestId("artist-outlet");
    // "Schedule" exists in both nav modes (different href) — wait for an artist-mode-only
    // marker first so this doesn't resolve against the owner nav's stale pre-fetch render.
    await screen.findByRole("link", { name: /^owner dashboard$/i });

    const scheduleLink = screen.getByRole("link", { name: /^schedule$/i });
    expect(scheduleLink).toHaveAttribute("href", "/schedule?artistId=art-owner-1");
    const reportsLink = screen.getByRole("link", { name: /conduct reports/i });
    expect(reportsLink).toHaveAttribute("href", "/conduct-reports?artistId=art-owner-1");
  });

  it("clicking 'Owner Dashboard' from artist mode returns to the owner nav", async () => {
    server.use(
      http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json(MY_ARTIST_PROFILE)),
    );
    const user = userEvent.setup();
    renderLayout({}, "/artists/art-owner-1");
    await screen.findByTestId("artist-outlet");

    await user.click(await screen.findByRole("link", { name: /^owner dashboard$/i }));

    await screen.findByTestId("outlet");
    await expandGroup(user, /^manage studio/i);
    expect(screen.getByRole("link", { name: /^billing$/i })).toBeInTheDocument();
  });
});

// The owner tour is told which conditional steps apply by the same values that render their targets (the
// Owner/Artist switch, the solo publish banner, the join-invite bell). These read the tour's own "1 / N"
// counter, so a fact computed differently from its target shows up as a wrong N. 20 steps in all (the quick-search
// step made it one more, PB4); an owner without an artist profile never gets the switch step.
describe("OwnerLayout: the onboarding tour's conditional steps", () => {
  const SOLO_UNPUBLISHED: StudioResponse = { ...ACTIVE_STUDIO, isSolo: true, isPublished: false };
  const INVITE = { id: "inv-1", studioId: "stud-9", studioName: "Other", studioSlug: "other", studioCity: "Tirana", expiresAt: "2099-01-01T00:00:00Z" };

  function tourPending(studio: StudioResponse, invites: unknown[] = []) {
    server.use(
      http.get("http://localhost/api/v1/onboarding/tour-status", () => HttpResponse.json({ hasCompletedTour: false })),
      http.get("http://localhost/api/v1/studios/me", () => HttpResponse.json(studio)),
      http.get("http://localhost/api/v1/auth/join-invites", () => HttpResponse.json(invites)),
    );
  }

  it("the ordinary owner (not solo, no invite) gets neither the banner step nor the bell step: 17", async () => {
    tourPending(ACTIVE_STUDIO);
    renderLayout();
    expect(await screen.findByText("1 / 17", {}, { timeout: 3000 })).toBeInTheDocument();
  });

  it("a solo, unpublished studio's owner gets the banner step: 18", async () => {
    tourPending(SOLO_UNPUBLISHED);
    renderLayout();
    expect(await screen.findByText("1 / 18", {}, { timeout: 3000 })).toBeInTheDocument();
  });

  // Without the wait, the tour would start on 17 steps while the studio is still loading (banner not known),
  // then change length under the owner's feet when it arrives.
  it("waits for the studio before starting, instead of starting on a guess", async () => {
    tourPending(SOLO_UNPUBLISHED);
    server.use(http.get("http://localhost/api/v1/studios/me", async () => {
      await delay(600);
      return HttpResponse.json(SOLO_UNPUBLISHED);
    }));
    renderLayout();

    await new Promise((r) => setTimeout(r, 300));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(await screen.findByText("1 / 18", {}, { timeout: 3000 })).toBeInTheDocument();
  });

  it("waits for the join invites too: the second query in the chain, only asked once the studio is solo", async () => {
    tourPending(SOLO_UNPUBLISHED);
    server.use(http.get("http://localhost/api/v1/auth/join-invites", async () => {
      await delay(600);
      return HttpResponse.json([INVITE]);
    }));
    renderLayout();

    await new Promise((r) => setTimeout(r, 300));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(await screen.findByText("1 / 19", {}, { timeout: 3000 })).toBeInTheDocument();
  });

  it("with a pending join invite, the bell step too: 19", async () => {
    tourPending(SOLO_UNPUBLISHED, [INVITE]);
    renderLayout();
    expect(await screen.findByText("1 / 19", {}, { timeout: 3000 })).toBeInTheDocument();
  });
});
