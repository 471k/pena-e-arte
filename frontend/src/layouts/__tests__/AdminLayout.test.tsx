import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import notificationsReducer from "@/features/notifications/notificationsSlice";
import { notificationsApi } from "@/features/notifications/notificationsApi";
import { feedbackApi } from "@/features/feedback/feedbackApi";
import { authApi } from "@/features/auth/authApi";
import { onboardingApi } from "@/features/help/onboardingApi";
import { conductReportsApi } from "@/features/conduct-reports/conductReportsApi";
import { platformApi } from "@/features/platform/platformApi";
import { AdminLayout } from "@/layouts/AdminLayout";
import { policyNoticeApi } from "@/features/policy-notice/policyNoticeApi";
import { MAIN_CONTENT_ID } from "@/shared/components/SkipToContent";

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  http.get("http://localhost/api/v1/notifications", () =>
    HttpResponse.json([]),
  ),
  http.get("http://localhost/api/v1/notifications/unread-count", () => HttpResponse.json({ count: 0 })),
  // No policy notice by default (PRIVACY-NOTICE).
  http.get("http://localhost/api/v1/policy-notice", () => new HttpResponse(null, { status: 204 })),
  http.get("http://localhost/api/v1/platform/feedback", () =>
    HttpResponse.json([]),
  ),
  http.get("http://localhost/api/v1/platform/conduct-reports", () =>
    HttpResponse.json([]),
  ),
  // RUN17: the "Invoices to issue" badge (none due by default).
  http.get("http://localhost/api/v1/platform/invoices-to-issue/count", () => HttpResponse.json({ open: 0, overdue: 0 })),
  // Onboarding tour: complete by default so it doesn't interfere with unrelated assertions.
  http.get("http://localhost/api/v1/onboarding/tour-status", () =>
    HttpResponse.json({ hasCompletedTour: true }),
  ),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore() {
  return configureStore({
    reducer: {
      auth:                            authReducer,
      notifications:                   notificationsReducer,
      [notificationsApi.reducerPath]:  notificationsApi.reducer,
      [feedbackApi.reducerPath]:       feedbackApi.reducer,
      [onboardingApi.reducerPath]:     onboardingApi.reducer,
      [authApi.reducerPath]:           authApi.reducer,
      [conductReportsApi.reducerPath]: conductReportsApi.reducer,
      [platformApi.reducerPath]:       platformApi.reducer,
      [policyNoticeApi.reducerPath]:   policyNoticeApi.reducer,
    },
    middleware: (gd) => gd().concat(notificationsApi.middleware, feedbackApi.middleware, onboardingApi.middleware, authApi.middleware, conductReportsApi.middleware, platformApi.middleware, policyNoticeApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u4", email: "admin@platform.test" }, token: "fake", tenantId: null, role: "admin", pendingReferralCode: null, impersonation: null } as any,
    },
  });
}

function renderLayout(initialPath = "/platform") {
  const store = makeStore();
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[initialPath]}>
        <Routes>
          <Route element={<AdminLayout />}>
            <Route path="/platform"                element={<div data-testid="outlet" />} />
            <Route path="/platform/studios"        element={<div data-testid="outlet" />} />
            <Route path="/platform/plans"          element={<div data-testid="outlet" />} />
            <Route path="/platform/subscriptions"  element={<div data-testid="outlet" />} />
            <Route path="/platform/referrals"      element={<div data-testid="outlet" />} />
            <Route path="/platform/reports"        element={<div data-testid="outlet" />} />
            <Route path="/platform/feedback"       element={<div data-testid="outlet" />} />
            <Route path="/platform/conduct-reports" element={<div data-testid="outlet" />} />
            <Route path="/notifications"           element={<div data-testid="outlet" />} />
          </Route>
          <Route path="/login" element={<div data-testid="login-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("AdminLayout", () => {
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

  it("renders 'Platform Admin' as the header title (not the studio brand)", () => {
    renderLayout();
    // Now appears only once — the UserChip role label is "Admin" (a shorter,
    // separate string), not "Platform Admin".
    expect(screen.getAllByText("Platform Admin")).toHaveLength(1);
  });

  it("does not render the studio brand name 'TattooOS'", () => {
    renderLayout();
    expect(screen.queryByText("TattooOS")).not.toBeInTheDocument();
  });

  it("shows the TattooOS micro mark beside Platform Admin, decorative, so the label stays the only name", () => {
    renderLayout();
    const banner = screen.getByRole("banner");
    const mark = banner.querySelector('img[src$="/brand/after-hours/1.0.0/marks/cartridge-micro-on-light.svg"]');
    expect(mark).not.toBeNull();
    expect(mark?.getAttribute("alt")).toBe("");
    expect(within(banner).queryByRole("img", { name: "TattooOS" })).not.toBeInTheDocument();
    expect(within(banner).getByText("Platform Admin")).toBeInTheDocument();
  });

  it("renders all admin nav links, categorised (Notifications moved to bell icon)", async () => {
    const user = userEvent.setup();
    renderLayout();
    for (const heading of ["Observe", "Customers", "Support"]) {
      expect(screen.getByText(heading)).toBeInTheDocument();
    }
    expect(screen.getByRole("link", { name: /^dashboard$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^live traffic$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^studios$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^referrals$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^reports$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^audit log$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^feedback$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^help insights$/i })).toBeInTheDocument();

    // Plans + Subscriptions live in the collapsed "Billing" group until it is expanded.
    expect(screen.queryByRole("link", { name: /^plans$/i })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /^billing$/i }));
    expect(screen.getByRole("link", { name: /^plans$/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^subscriptions$/i })).toBeInTheDocument();
  });

  it("does not render a 'Notifications' text link in the nav", () => {
    renderLayout();
    // NotificationBell renders a bell icon, not a "Notifications" text nav link
    expect(screen.queryByRole("link", { name: /^notifications$/i })).not.toBeInTheDocument();
  });

  it("renders the NotificationBell", () => {
    renderLayout();
    expect(screen.getByRole("button", { name: /view notifications/i })).toBeInTheDocument();
  });

  it("renders the UserChip with the admin's identifier and 'Admin' role label", () => {
    renderLayout();
    // email prefix: "admin"
    expect(screen.getByText("admin")).toBeInTheDocument();
    // ROLE_LABELS["admin"] = "Admin"
    expect(screen.getByText("Admin")).toBeInTheDocument();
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
    renderLayout("/platform");
    expect(screen.getByTestId("outlet")).toBeInTheDocument();
  });

  it("Dashboard link is active at exact /platform path", () => {
    renderLayout("/platform");
    const dashboardLink = screen.getByRole("link", { name: /^dashboard$/i });
    expect(dashboardLink.className).toMatch(/bg-primary/);
  });

  it("Dashboard link is NOT active when on a sub-path like /platform/studios (end prop)", () => {
    renderLayout("/platform/studios");
    const dashboardLink = screen.getByRole("link", { name: /^dashboard$/i });
    expect(dashboardLink.className).not.toMatch(/bg-primary/);
    // Studios link should be active instead
    const studiosLink = screen.getByRole("link", { name: /^studios$/i });
    expect(studiosLink.className).toMatch(/bg-primary/);
  });

  it("does not render a ReadOnlyBanner (AdminLayout has no banner)", () => {
    renderLayout();
    expect(screen.queryByRole("button", { name: /dismiss/i })).not.toBeInTheDocument();
  });

  it("renders a mobile nav drawer trigger", () => {
    renderLayout();
    expect(screen.getByRole("button", { name: /open navigation menu/i })).toBeInTheDocument();
  });

  it("opening the drawer and clicking a nav item navigates and closes it", async () => {
    const user = userEvent.setup();
    renderLayout("/platform");
    await user.click(screen.getByRole("button", { name: /open navigation menu/i }));

    const studiosLinks = await screen.findAllByRole("link", { name: /^studios$/i });
    await user.click(studiosLinks[studiosLinks.length - 1]);

    await screen.findByTestId("outlet");
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("shows the open-feedback badge count on both the desktop nav's and the drawer's Feedback item", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/feedback", () =>
        HttpResponse.json([{ id: "fb-1" }, { id: "fb-2" }]),
      ),
    );
    const user = userEvent.setup();
    renderLayout();

    const desktopFeedbackLink = await screen.findByRole("link", { name: /^feedback/i });
    expect(await within(desktopFeedbackLink).findByText("2")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /open navigation menu/i }));
    // Radix marks background content aria-hidden while the sheet is open, so
    // only the drawer's own Feedback link is queryable by role at this point.
    const drawerFeedbackLink = await screen.findByRole("link", { name: /^feedback/i });
    expect(within(drawerFeedbackLink).getByText("2")).toBeInTheDocument();
  });

  it("SUPPORT-ASSISTANT 17.2: the badge counts what the TattooOS team has to answer, and Support figures has its link", async () => {
    let asked: URL | null = null;
    server.use(http.get("http://localhost/api/v1/platform/feedback", ({ request }) => {
      asked = new URL(request.url);
      return HttpResponse.json([]);
    }));
    renderLayout();
    expect(await screen.findByRole("link", { name: "Support figures" })).toHaveAttribute("href", "/platform/support-figures");
    await waitFor(() => expect(asked?.search).toBe("?status=Open&reader=PlatformAdmin"));
  });

  it("PRIVACY-NOTICE: Support has Policy notices, last", async () => {
    renderLayout();
    const link = await screen.findByRole("link", { name: "Policy notices" });
    expect(link).toHaveAttribute("href", "/platform/policy-notices");
    expect(screen.getByRole("link", { name: "Help Insights" }).compareDocumentPosition(link) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
  });

  it("RUN17: Billing has Invoices to issue, badged with the items due or overdue", async () => {
    server.use(
      http.get("http://localhost/api/v1/platform/invoices-to-issue/count", () => HttpResponse.json({ open: 3, overdue: 1 })),
    );
    const user = userEvent.setup();
    renderLayout();

    await screen.findByTestId("outlet");
    if (!screen.queryByRole("link", { name: /^invoices to issue/i })) {
      await user.click(screen.getAllByRole("button", { name: /^billing/i })[0]);
    }
    const link = await screen.findByRole("link", { name: /^invoices to issue/i });
    expect(link).toHaveAttribute("href", "/platform/invoices");
    expect(await within(link).findByText("3")).toBeInTheDocument();
  });
});
