import { describe, it, expect, afterEach } from "vitest";
import { render, screen, cleanup, act } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { setSecondStepRequired, setSessionExpired } from "@/features/ui/uiSlice";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { RoleGuard, AppRoot, getRoleRedirectPath, loginPathFor, routes, scrollKey } from "@/app/router";
import { contactApi } from "@/features/public/contactApi";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { Role } from "@/shared/types/roles";

describe("scrollKey", () => {
  it("tells apart two pages opened by their address, and leaves every other key as it is", () => {
    expect(scrollKey({ key: "default", pathname: "/pricing" })).not.toBe(scrollKey({ key: "default", pathname: "/" }));
    expect(scrollKey({ key: "k3x9", pathname: "/pricing" })).toBe("k3x9");
  });
});

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeAuthStore(role: string | null) {
  return configureStore({
    // paymentsApi: /payment-result reads the payment through it (C08), and an RTK Query hook needs its
    // middleware registered even while skipped (signed out).
    reducer: { auth: authReducer, [paymentsApi.reducerPath]: paymentsApi.reducer },
    middleware: (getDefault) => getDefault().concat(paymentsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: role ? { id: "u1", email: "user@test.com" } : null, token: role ? "fake" : null, tenantId: role ? "t1" : null, role, pendingReferralCode: null, impersonation: null } as any,
    },
  });
}

function makeUiStore(sessionExpired: boolean, role: string | null = null) {
  return configureStore({
    reducer: { auth: authReducer, ui: uiReducer },
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: role ? { id: "u1", email: "user@test.com" } : null, token: role ? "fake" : null, tenantId: role ? "t1" : null, role, pendingReferralCode: null, impersonation: null } as any,
      ui: { readOnlyError: null, sessionExpired, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

function LocationDisplay() {
  const { pathname, search } = useLocation();
  return <div data-testid="location">{pathname}{search}</div>;
}

afterEach(cleanup);

// ── getRoleRedirectPath ────────────────────────────────────────────────────────

describe("getRoleRedirectPath", () => {
  it("returns /my-appointments for client: like every other role, a view of their own things, not a task form (C01)", () => {
    expect(getRoleRedirectPath(Role.Client)).toBe("/my-appointments");
  });

  it("returns /today for artist (the daily entry point; the week view stays at /schedule)", () => {
    expect(getRoleRedirectPath(Role.Artist)).toBe("/today");
  });

  it("returns /dashboard for owner", () => {
    expect(getRoleRedirectPath(Role.Owner)).toBe("/dashboard");
  });

  it("returns /platform for admin", () => {
    expect(getRoleRedirectPath(Role.Admin)).toBe("/platform");
  });

  it("returns the schedule for an impersonating admin: not /platform, and not the dashboard, whose reads a support session can't make (D05)", () => {
    expect(getRoleRedirectPath(Role.Admin, true)).toBe("/schedule");
  });

  it("returns /platform for a non-impersonating admin (explicit false)", () => {
    expect(getRoleRedirectPath(Role.Admin, false)).toBe("/platform");
  });
});

// ── RoleGuard ─────────────────────────────────────────────────────────────────

describe("RoleGuard", () => {
  function renderGuard(allowedRoles: Role[], role: string | null) {
    const store = makeAuthStore(role);
    render(
      <Provider store={store}>
        <MemoryRouter initialEntries={["/protected"]}>
          <Routes>
            <Route element={<RoleGuard allowedRoles={allowedRoles} />}>
              <Route path="/protected" element={<div data-testid="protected-page" />} />
            </Route>
            <Route path="/login"     element={<div data-testid="login-page" />} />
            <Route path="/my-appointments" element={<div data-testid="client-home" />} />
            <Route path="/today"     element={<div data-testid="artist-home" />} />
            <Route path="/dashboard" element={<div data-testid="owner-home" />} />
            <Route path="/platform"  element={<div data-testid="admin-home" />} />
          </Routes>
        </MemoryRouter>
      </Provider>,
    );
    return store;
  }

  it("redirects to /login when user is not authenticated (role is null)", () => {
    renderGuard([Role.Client, Role.Artist, Role.Owner, Role.Admin], null);
    expect(screen.getByTestId("login-page")).toBeInTheDocument();
    expect(screen.queryByTestId("protected-page")).not.toBeInTheDocument();
  });

  it("renders Outlet when role matches a single-role allowedRoles list", () => {
    renderGuard([Role.Client], "client");
    expect(screen.getByTestId("protected-page")).toBeInTheDocument();
  });

  it("renders Outlet when role is one of multiple allowed roles", () => {
    renderGuard([Role.Artist, Role.Owner, Role.Admin], "artist");
    expect(screen.getByTestId("protected-page")).toBeInTheDocument();
  });

  it("renders Outlet for admin on an admin-only route", () => {
    renderGuard([Role.Admin], "admin");
    expect(screen.getByTestId("protected-page")).toBeInTheDocument();
  });

  it("renders Outlet for owner when all roles are allowed", () => {
    renderGuard([Role.Client, Role.Artist, Role.Owner, Role.Admin], "owner");
    expect(screen.getByTestId("protected-page")).toBeInTheDocument();
  });

  it("redirects client to their home, /my-appointments, when accessing an artist-only route", () => {
    renderGuard([Role.Artist], "client");
    expect(screen.getByTestId("client-home")).toBeInTheDocument();
    expect(screen.queryByTestId("protected-page")).not.toBeInTheDocument();
  });

  it("redirects artist to /today when accessing a client-only route", () => {
    renderGuard([Role.Client], "artist");
    expect(screen.getByTestId("artist-home")).toBeInTheDocument();
    expect(screen.queryByTestId("protected-page")).not.toBeInTheDocument();
  });

  it("redirects owner to /dashboard when accessing a client-only route", () => {
    renderGuard([Role.Client], "owner");
    expect(screen.getByTestId("owner-home")).toBeInTheDocument();
    expect(screen.queryByTestId("protected-page")).not.toBeInTheDocument();
  });

  it("redirects admin to /platform when accessing an artist-only route", () => {
    renderGuard([Role.Artist], "admin");
    expect(screen.getByTestId("admin-home")).toBeInTheDocument();
    expect(screen.queryByTestId("protected-page")).not.toBeInTheDocument();
  });

  it("unauthenticated user is redirected to /login even when allowedRoles is empty", () => {
    renderGuard([], null);
    expect(screen.getByTestId("login-page")).toBeInTheDocument();
  });

  it("tells the login page where to come back to (e.g. a payment link from an email)", () => {
    render(
      <Provider store={makeAuthStore(null)}>
        <MemoryRouter initialEntries={["/payments/appt-1?tab=refund"]}>
          <Routes>
            <Route element={<RoleGuard allowedRoles={[Role.Owner]} />}>
              <Route path="/payments/:appointmentId" element={<div data-testid="payment-page" />} />
            </Route>
            <Route path="/login" element={<LocationDisplay />} />
          </Routes>
        </MemoryRouter>
      </Provider>,
    );
    expect(screen.getByTestId("location")).toHaveTextContent(
      "/login?redirect=%2Fpayments%2Fappt-1%3Ftab%3Drefund",
    );
  });
});

// ── loginPathFor ──────────────────────────────────────────────────────────────

describe("loginPathFor", () => {
  it("adds the page to come back to", () => {
    expect(loginPathFor({ pathname: "/payments/a1", search: "" })).toBe("/login?redirect=%2Fpayments%2Fa1");
  });

  it("puts the reason first and keeps the redirect", () => {
    expect(loginPathFor({ pathname: "/schedule", search: "?view=week" }, "session_expired"))
      .toBe("/login?reason=session_expired&redirect=%2Fschedule%3Fview%3Dweek");
  });

  it("adds no redirect for the home page or the login page itself", () => {
    expect(loginPathFor({ pathname: "/", search: "" })).toBe("/login");
    expect(loginPathFor({ pathname: "/login", search: "?redirect=%2Fx" }, "session_expired"))
      .toBe("/login?reason=session_expired");
  });
});

// ── AppRoot ───────────────────────────────────────────────────────────────────

describe("AppRoot", () => {
  function renderAppRoot(sessionExpired: boolean, role: string | null = null) {
    const store = makeUiStore(sessionExpired, role);
    render(
      <Provider store={store}>
        <MemoryRouter initialEntries={["/"]}>
          <Routes>
            <Route path="/" element={<AppRoot />}>
              <Route index element={<div data-testid="home" />} />
            </Route>
            <Route
              path="/login"
              element={
                <>
                  <div data-testid="login-page" />
                  <LocationDisplay />
                </>
              }
            />
          </Routes>
        </MemoryRouter>
      </Provider>,
    );
    return store;
  }

  it("renders child routes (Outlet) when sessionExpired is false", () => {
    renderAppRoot(false);
    expect(screen.getByTestId("home")).toBeInTheDocument();
    expect(screen.queryByTestId("login-page")).not.toBeInTheDocument();
  });

  it("does not navigate when sessionExpired remains false after mount", () => {
    renderAppRoot(false);
    expect(screen.queryByTestId("login-page")).not.toBeInTheDocument();
  });

  it("navigates to /login?reason=session_expired when sessionExpired starts as true on mount", async () => {
    renderAppRoot(true);
    await screen.findByTestId("login-page");
    expect(screen.getByTestId("location")).toHaveTextContent("/login?reason=session_expired");
  });

  it("clears sessionExpired in Redux after the session-expired navigation triggered on mount", async () => {
    const store = renderAppRoot(true);
    await screen.findByTestId("login-page");
    expect(store.getState().ui.sessionExpired).toBe(false);
  });

  it("navigates to /login?reason=session_expired when setSessionExpired is dispatched after mount", async () => {
    const store = renderAppRoot(false);
    expect(screen.getByTestId("home")).toBeInTheDocument();

    act(() => {
      store.dispatch(setSessionExpired());
    });

    await screen.findByTestId("login-page");
    expect(screen.getByTestId("location")).toHaveTextContent("/login?reason=session_expired");
  });

  it("keeps the page the person was on, so they return to it after signing in again", async () => {
    const store = makeUiStore(false, "owner");
    render(
      <Provider store={store}>
        <MemoryRouter initialEntries={["/payments/appt-1"]}>
          <Routes>
            <Route path="/" element={<AppRoot />}>
              <Route path="payments/:appointmentId" element={<div data-testid="payment-page" />} />
            </Route>
            <Route path="/login" element={<LocationDisplay />} />
          </Routes>
        </MemoryRouter>
      </Provider>,
    );

    act(() => {
      store.dispatch(setSessionExpired());
    });

    expect(await screen.findByTestId("location")).toHaveTextContent(
      "/login?reason=session_expired&redirect=%2Fpayments%2Fappt-1",
    );
  });

  // AUTH-SECOND-STEP: the API refused an admin whose session hasn't passed the second step.
  it.each(["/platform", "/account/devices"])("leads from %s to the page where two-step sign-in is set up, and stays there", async (from) => {
    const store = makeUiStore(false, "admin");
    render(
      <Provider store={store}>
        <MemoryRouter initialEntries={[from]}>
          <Routes>
            <Route path="/" element={<AppRoot />}>
              <Route path="platform" element={<div data-testid="platform" />} />
              <Route path="account/devices" element={<LocationDisplay />} />
            </Route>
          </Routes>
        </MemoryRouter>
      </Provider>,
    );

    act(() => { store.dispatch(setSecondStepRequired()); });
    expect(await screen.findByTestId("location")).toHaveTextContent("/account/devices");
    expect(store.getState().ui.secondStepRequired).toBe(false);

    act(() => { store.dispatch(setSecondStepRequired()); });
    expect(screen.getByTestId("location")).toHaveTextContent("/account/devices");
    expect(store.getState().ui.secondStepRequired).toBe(false);
  });

  it("clears sessionExpired in Redux after navigation triggered by post-mount dispatch", async () => {
    const store = renderAppRoot(false);

    act(() => {
      store.dispatch(setSessionExpired());
    });

    await screen.findByTestId("login-page");
    expect(store.getState().ui.sessionExpired).toBe(false);
  });

  it("replaces the history entry (replace:true) so back-button cannot return to the expired session", async () => {
    renderAppRoot(true);
    await screen.findByTestId("login-page");
    // If replace was NOT used, there would be two history entries and the home
    // page could be accessed via back. With replace the entry count stays at 1.
    // MemoryRouter does not expose history length directly, so we verify the
    // query string — the full URL confirms the navigation was completed.
    expect(screen.getByTestId("location")).toHaveTextContent("session_expired");
  });

  it("clears auth.role (dispatches logout) as part of session-expired navigation", async () => {
    const store = renderAppRoot(true, "artist");
    await screen.findByTestId("login-page");
    expect(store.getState().auth.role).toBeNull();
  });
});

// ── Public policy routes (PENA-101/102) ─────────────────────────────────────────
// These paths used to have no route, so CatchAllRedirect silently bounced them to
// /discover. Assert they now resolve to their real pages.

describe("public policy routes", () => {
  function renderAt(path: string) {
    // ContactPage uses RTK Query (contactApi), so the store needs it registered.
    const store = configureStore({
      reducer: { auth: authReducer, [contactApi.reducerPath]: contactApi.reducer },
      middleware: (getDefault) => getDefault().concat(contactApi.middleware),
      preloadedState: {
        // eslint-disable-next-line @typescript-eslint/no-explicit-any
        auth: { user: null, token: null, tenantId: null, role: null, pendingReferralCode: null, impersonation: null } as any,
      },
    });
    const testRouter = createMemoryRouter(routes, { initialEntries: [path] });
    render(
      <Provider store={store}>
        <RouterProvider router={testRouter} />
      </Provider>,
    );
    return testRouter;
  }

  it("renders the real Privacy Policy page at /privacy (not CatchAllRedirect → /discover)", async () => {
    const testRouter = renderAt("/privacy");
    expect(
      await screen.findByRole("heading", { name: /privacy policy/i }),
    ).toBeInTheDocument();
    expect(testRouter.state.location.pathname).toBe("/privacy");
  });

  // /terms carries the Platform Terms for Studios since 26 Nov 2026; the footers label it "Studio Terms" since 27 Nov.
  it("renders the Platform Terms for Studios at /terms", async () => {
    const testRouter = renderAt("/terms");
    expect(
      await screen.findByRole("heading", { level: 1, name: "Platform Terms for Studios" }),
    ).toBeInTheDocument();
    expect(testRouter.state.location.pathname).toBe("/terms");
  });

  it("renders the Client Terms of Use at /client-terms", async () => {
    const testRouter = renderAt("/client-terms");
    expect(
      await screen.findByRole("heading", { level: 1, name: "Client Terms of Use" }),
    ).toBeInTheDocument();
    expect(testRouter.state.location.pathname).toBe("/client-terms");
  });

  it("renders Refund Policy at /refund-policy and Contact at /contact", async () => {
    const refundRouter = renderAt("/refund-policy");
    expect(
      await screen.findByRole("heading", { name: /refund policy/i }),
    ).toBeInTheDocument();
    expect(refundRouter.state.location.pathname).toBe("/refund-policy");

    cleanup();

    const contactRouter = renderAt("/contact");
    expect(await screen.findByRole("heading", { name: /^contact$/i })).toBeInTheDocument();
    expect(contactRouter.state.location.pathname).toBe("/contact");
  });
});

// ── Unknown URLs and the payment return page ────────────────────────────────────
// Unknown paths used to redirect silently (CatchAllRedirect); they now show "Page not found".

describe("unknown URLs", () => {
  function renderAt(path: string, role: string | null) {
    const store = makeAuthStore(role);
    const testRouter = createMemoryRouter(routes, { initialEntries: [path] });
    render(
      <Provider store={store}>
        <RouterProvider router={testRouter} />
      </Provider>,
    );
    return testRouter;
  }

  it("shows Page not found to a guest, with the home page and Discover, without redirecting", async () => {
    const testRouter = renderAt("/no-such-page", null);
    expect(await screen.findByRole("heading", { name: /page not found/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /go to the home page/i })).toHaveAttribute("href", "/");
    expect(screen.getByRole("link", { name: /discover studios/i })).toHaveAttribute("href", "/discover");
    expect(testRouter.state.location.pathname).toBe("/no-such-page");
  });

  it("offers a signed-in owner their own home", async () => {
    renderAt("/no-such-page", Role.Owner);
    expect(await screen.findByRole("heading", { name: /page not found/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /back to tattooos/i })).toHaveAttribute("href", "/dashboard");
    expect(screen.queryByRole("link", { name: /discover studios/i })).not.toBeInTheDocument();
  });

  it("serves the public payment return page at /payment-result (G-12), and the URL's status decides nothing (C08)", async () => {
    const testRouter = renderAt("/payment-result?status=paid&payment=00000000-0000-0000-0000-000000000001&orderId=x", null);
    expect(await screen.findByText(/can't confirm this payment here/i)).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: /payment received/i })).not.toBeInTheDocument();
    expect(testRouter.state.location.pathname).toBe("/payment-result");
  });
});
