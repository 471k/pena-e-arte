import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import { LoginPage } from "@/features/auth/components/LoginPage";

// ── Fake JWT ───────────────────────────────────────────────────────────────────

const ROLE_CLAIM = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role";

function toBase64Url(s: string) {
  return btoa(s).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
}

function makeFakeJwt(role: string, email = "owner@test.com") {
  const header  = toBase64Url(JSON.stringify({ alg: "HS256", typ: "JWT" }));
  const payload = toBase64Url(JSON.stringify({
    sub:         "u-login-test",
    email,
    [ROLE_CLAIM]: role,
    tenant_id:   "t-test",
    exp:          9_999_999_999,
  }));
  return `${header}.${payload}.fake-sig`;
}

// ── Mocked OAuth SDK hooks ─────────────────────────────────────────────────────

vi.mock("@/shared/components/GoogleSignInButton", () => ({
  GoogleSignInButton: ({ onCredential }: { onCredential: (credential: string) => void }) => (
    <button type="button" onClick={() => onCredential("fake-google-id-token")}>
      Continue with Google
    </button>
  ),
}));

vi.mock("@/shared/hooks/useAppleSignIn", () => ({
  useAppleSignIn: () => () => Promise.resolve("fake-apple-id-token"),
}));

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  http.post("http://localhost/api/v1/auth/login", () =>
    HttpResponse.json({ accessToken: makeFakeJwt("owner"), refreshToken: "fake-refresh-token", tokenType: "Bearer" }),
  ),
  http.post("http://localhost/api/v1/auth/oauth/login", () =>
    HttpResponse.json({ accessToken: makeFakeJwt("owner"), refreshToken: "fake-refresh-token", tokenType: "Bearer" }),
  ),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); localStorage.clear(); cleanup(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore(preloadedRole: string | null = null) {
  return configureStore({
    reducer: {
      auth:                   authReducer,
      [authApi.reducerPath]:  authApi.reducer,
    },
    middleware: (gd) => gd().concat(authApi.middleware),
    preloadedState: preloadedRole
      ? {
          // eslint-disable-next-line @typescript-eslint/no-explicit-any
          auth: { user: { id: "u1", email: "owner@test.com" }, token: "fake", tenantId: "t1", role: preloadedRole, pendingReferralCode: null, impersonation: null } as any,
        }
      : undefined,
  });
}

function renderPage(initialPath = "/login") {
  const store = makeStore();
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[initialPath]}>
        <Routes>
          <Route path="/login"    element={<LoginPage />} />
          <Route path="/my-appointments" element={<div data-testid="client-home" />} />
          <Route path="/today"    element={<div data-testid="artist-home" />} />
          <Route path="/dashboard" element={<div data-testid="owner-home" />} />
          <Route path="/platform" element={<div data-testid="admin-home" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

function renderLoggedIn(role: string) {
  const store = makeStore(role);
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/login"]}>
        <Routes>
          <Route path="/login"     element={<LoginPage />} />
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

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("LoginPage", () => {
  it("A11Y2: the card title is the page's one h1", () => {
    renderPage();
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Sign in");
  });

  it("A11Y2: the session-expired banner adds no second h1", () => {
    renderPage("/login?reason=session_expired");
    expect(screen.getAllByRole("heading", { level: 1 })).toHaveLength(1);
  });

  it("renders the sign-in form", () => {
    renderPage();
    expect(screen.getByRole("heading", { name: /sign in/i })).toBeInTheDocument();
    expect(screen.getByLabelText(/email/i)).toBeInTheDocument();
    expect(screen.getByLabelText("Password")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /sign in/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /forgot password/i })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Start your free trial" })).toBeInTheDocument();
    // Boilerplate CardDescription must be gone
    expect(
      screen.queryByText(/enter your credentials to access your account/i)
    ).not.toBeInTheDocument();
  });

  it("shows the session-expired banner when ?reason=session_expired is in the URL", () => {
    renderPage("/login?reason=session_expired");
    expect(screen.getByText(/your session expired/i)).toBeInTheDocument();
  });

  it("does not show session-expired banner without the query param", () => {
    renderPage();
    expect(screen.queryByText(/your session expired/i)).not.toBeInTheDocument();
  });

  it("shows email-required validation error when submitting empty form", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole("button", { name: /sign in/i }));

    expect(await screen.findByText(/email is required/i)).toBeInTheDocument();
  });

  it("shows invalid-email validation error on bad email format", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "not-an-email");
    await user.click(screen.getByRole("button", { name: /sign in/i }));

    expect(await screen.findByText(/enter a valid email/i)).toBeInTheDocument();
  });

  it("shows password-required validation error when password is empty", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.click(screen.getByRole("button", { name: /sign in/i }));

    expect(await screen.findByText(/password is required/i)).toBeInTheDocument();
  });

  it("successful login dispatches credentials and navigates to the role home", async () => {
    const user  = userEvent.setup();
    const store = renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "secret123");
    await user.click(screen.getByRole("button", { name: /sign in/i }));

    await screen.findByTestId("owner-home");

    expect(store.getState().auth.role).toBe("owner");
    expect(store.getState().auth.token).toBeTruthy();
  });

  // A missing refresh token here silently breaks every downstream flow that expects one —
  // e.g. VerifyEmailPage's post-confirmation token refresh, and normal silent-refresh on
  // access-token expiry — so this is asserted explicitly rather than left implicit.
  it("successful login stores the refresh token from the response, not null", async () => {
    const user  = userEvent.setup();
    const store = renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "secret123");
    await user.click(screen.getByRole("button", { name: /sign in/i }));

    await screen.findByTestId("owner-home");

    expect(store.getState().auth.refreshToken).toBe("fake-refresh-token");
    expect(localStorage.getItem("auth_refresh_token")).toBe("fake-refresh-token");
  });

  it("successful client login lands on their bookings, /my-appointments (C01)", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/login", () =>
        HttpResponse.json({ accessToken: makeFakeJwt("client", "client@test.com"), tokenType: "Bearer" }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "client@test.com");
    await user.type(screen.getByLabelText("Password"), "secret123");
    await user.click(screen.getByRole("button", { name: /sign in/i }));

    await screen.findByTestId("client-home");
  });

  it("shows server error message on 401 with body", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/login", () =>
        HttpResponse.json({ message: "Invalid credentials." }, { status: 401 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "wrongpass");
    await user.click(screen.getByRole("button", { name: /sign in/i }));

    expect(await screen.findByText("Invalid credentials.")).toBeInTheDocument();
  });

  it("falls back to generic message when 401 body has no message", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/login", () =>
        HttpResponse.json({}, { status: 401 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "wrongpass");
    await user.click(screen.getByRole("button", { name: /sign in/i }));

    expect(await screen.findByText("Invalid email or password.")).toBeInTheDocument();
  });

  it("shows network-error message when fetch fails", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/login", () => HttpResponse.error()),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "secret123");
    await user.click(screen.getByRole("button", { name: /sign in/i }));

    expect(await screen.findByText(/unable to reach the server/i)).toBeInTheDocument();
  });

  it("redirects to role home when user is already logged in", async () => {
    renderLoggedIn("artist");

    await screen.findByTestId("artist-home");
  });

  it("renders the TattooOS brand mark once in the hero, as an image named TattooOS", () => {
    renderPage();
    const heroSection = screen.getByText(/run your studio\. book clients\. manage your team\./i).parentElement!;
    expect(within(heroSection).getAllByRole("img", { name: "TattooOS" })).toHaveLength(1);
    // Brand master 1.0.0 header lockup, and no second "TattooOS" text beside it.
    expect(within(heroSection).getByRole("img", { name: "TattooOS" }).getAttribute("src"))
      .toBe("/brand/after-hours/1.0.0/lockups/header-on-light.svg");
    expect(within(heroSection).queryByText("TattooOS")).not.toBeInTheDocument();
  });

  it("does not render the generic credential subtitle", () => {
    renderPage();
    expect(
      screen.queryByText(/enter your credentials to access your account/i)
    ).not.toBeInTheDocument();
  });

  it("shows rate-limit message on 429 response", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/login", () =>
        HttpResponse.json({ message: "Rate limit exceeded." }, { status: 429 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "wrongpass");
    await user.click(screen.getByRole("button", { name: /sign in/i }));

    expect(
      await screen.findByText(/too many sign-in attempts/i)
    ).toBeInTheDocument();
  });

  it("server error is rendered inside an Alert with role=alert", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/login", () =>
        HttpResponse.json({ message: "Invalid credentials." }, { status: 401 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "wrongpass");
    await user.click(screen.getByRole("button", { name: /sign in/i }));

    const alertEl = await screen.findByRole("alert");
    expect(alertEl).toHaveTextContent("Invalid credentials.");
  });

  it("email field gets aria-invalid=true and aria-describedby on validation error", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole("button", { name: /sign in/i }));
    await screen.findByText(/email is required/i);

    const emailInput = screen.getByLabelText(/email/i);
    expect(emailInput).toHaveAttribute("aria-invalid", "true");
    expect(emailInput).toHaveAttribute("aria-describedby", "email-error");
  });

  it("password field gets aria-invalid=true and aria-describedby on validation error", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.click(screen.getByRole("button", { name: /sign in/i }));
    await screen.findByText(/password is required/i);

    const passwordInput = screen.getByLabelText("Password");
    expect(passwordInput).toHaveAttribute("aria-invalid", "true");
    expect(passwordInput).toHaveAttribute("aria-describedby", "password-error");
  });

  it("field validation error paragraphs have role=alert for screen reader announcement", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole("button", { name: /sign in/i }));

    const errorEl = await screen.findByText(/email is required/i);
    expect(errorEl).toHaveAttribute("role", "alert");
  });

  it("the studio line's link reads 'Start your free trial' and goes to /register", () => {
    renderPage();
    const link = screen.getByRole("link", { name: "Start your free trial" });
    expect(link).toHaveAttribute("href", "/register");
    expect(link.parentElement).toHaveTextContent(/^Registering a studio instead\? Start your free trial$/);
  });

  it("always shows a generic 'Sign up' link to /client-register (studio-less signup)", () => {
    renderPage();
    expect(screen.getByRole("link", { name: /^sign up$/i })).toHaveAttribute(
      "href", "/client-register",
    );
  });

  it("'Sign up' link carries studioId when present in the URL", () => {
    renderPage("/login?studioId=studio-1");
    expect(screen.getByRole("link", { name: /^sign up$/i })).toHaveAttribute(
      "href", "/client-register?studioId=studio-1",
    );
  });

  it("renders the updated subtitle copy", () => {
    renderPage();
    expect(
      screen.getByText("Run your studio. Book clients. Manage your team.")
    ).toBeInTheDocument();
  });

  it("does NOT render the old subtitle", () => {
    renderPage();
    expect(
      screen.queryByText("Tattoo Studio Management")
    ).not.toBeInTheDocument();
  });

  it("renders the registration prompt with updated copy", () => {
    renderPage();
    expect(screen.getByText(/don't have an account/i)).toBeInTheDocument();
  });

  it("does NOT render the old 'New studio?' copy", () => {
    renderPage();
    expect(screen.queryByText(/new studio\?/i)).not.toBeInTheDocument();
  });

  it("renders the legal footer with Privacy Policy link", () => {
    renderPage();
    expect(screen.getByRole("link", { name: /privacy policy/i })).toBeInTheDocument();
  });

  it("renders the legal footer's four links, each to its own document", () => {
    renderPage();
    const footer = screen.getByRole("contentinfo");
    const links = within(footer).getAllByRole("link");
    expect(links.map((a) => [a.textContent?.trim(), a.getAttribute("href")])).toEqual([
      ["Privacy Policy", "/privacy"],
      ["Studio Terms", "/terms"],
      ["Client Terms", "/client-terms"],
      ["Contact support", "mailto:support@tattooos.co"],
    ]);
  });

  // Regression guard (27 Nov 2026): this page is the sign-in for EVERY role, and its only terms link
  // used to be "Terms of Service" pointing at /terms, the studio B2B contract that tells its reader
  // "You are not a consumer for these terms". A client signing in had no link to their own terms.
  it("offers clients their own terms: the sign-in footer links /client-terms", () => {
    renderPage();
    const footer = screen.getByRole("contentinfo");
    expect(within(footer).getByRole("link", { name: "Client Terms" })).toHaveAttribute("href", "/client-terms");
    expect(within(footer).queryByRole("link", { name: /terms of service/i })).not.toBeInTheDocument();
  });

  it("renders the Contact support link in the footer", () => {
    renderPage();
    expect(screen.getByRole("link", { name: /contact support/i })).toBeInTheDocument();
  });

  // jsdom has no layout, so each link's line is stubbed: a link named in `secondLine` sits on a second line.
  function stubFooterLines(secondLine: string[]) {
    return vi.spyOn(HTMLElement.prototype, "getBoundingClientRect").mockImplementation(function (this: HTMLElement) {
      const below = this.tagName === "A" && secondLine.includes(this.textContent?.trim() ?? "");
      const top = below ? 22 : 0;
      return { top, bottom: top + 16, left: 0, right: 80, width: 80, height: 16, x: 0, y: top, toJSON: () => ({}) } as DOMRect;
    });
  }

  function footerDots(): string[] {
    const footer = screen.getByRole("contentinfo");
    return Array.from(footer.querySelectorAll<HTMLElement>("span[aria-hidden='true']")).map((d) => d.style.visibility || "shown");
  }

  it("a wrapped footer hides the dot left dangling at the line break, and keeps the others", () => {
    const spy = stubFooterLines(["Contact support"]);
    renderPage();
    // Privacy · Studio Terms · Client Terms [·] / Contact support
    expect(footerDots()).toEqual(["shown", "shown", "hidden"]);
    spy.mockRestore();
  });

  it("a footer on one line shows every dot, and the links and their order are unchanged", () => {
    const spy = stubFooterLines([]);
    renderPage();
    expect(footerDots()).toEqual(["shown", "shown", "shown"]);
    const footer = screen.getByRole("contentinfo");
    expect(within(footer).getAllByRole("link").map((a) => a.textContent?.trim()))
      .toEqual(["Privacy Policy", "Studio Terms", "Client Terms", "Contact support"]);
    spy.mockRestore();
  });

  it("the hero brand adds no tab stop", () => {
    renderPage();
    const heroSection = screen.getByText(/run your studio\. book clients\. manage your team\./i).parentElement!;
    expect(heroSection.querySelectorAll("a, button, input, [tabindex]")).toHaveLength(0);
  });

  it("honours ?redirect= after successful login instead of going to role home", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/login", () =>
        HttpResponse.json({ accessToken: makeFakeJwt("client", "client@test.com"), tokenType: "Bearer" }),
      ),
    );

    const store = makeStore();
    render(
      <Provider store={store}>
        <MemoryRouter initialEntries={["/login?redirect=%2Fs%2Fmy-studio"]}>
          <Routes>
            <Route path="/login"    element={<LoginPage />} />
            <Route path="/s/:slug"  element={<div data-testid="studio-profile" />} />
            <Route path="/my-appointments" element={<div data-testid="client-home" />} />
          </Routes>
        </MemoryRouter>
      </Provider>,
    );

    const user = userEvent.setup();
    await user.type(screen.getByLabelText(/email/i), "client@test.com");
    await user.type(screen.getByLabelText("Password"), "secret123");
    await user.click(screen.getByRole("button", { name: /sign in/i }));

    await screen.findByTestId("studio-profile");
    expect(screen.queryByTestId("client-home")).not.toBeInTheDocument();
  });

  it("password field has a placeholder", () => {
    renderPage();
    const passwordInput = screen.getByLabelText("Password");
    expect(passwordInput).toHaveAttribute("placeholder", "••••••••");
  });

  it("Forgot password link has accessible touch target (py-2 class applied)", () => {
    renderPage();
    const forgotLink = screen.getByRole("link", { name: /forgot password/i });
    expect(forgotLink).toBeInTheDocument();
    expect(forgotLink).toHaveClass("py-2");
  });
});

describe("LoginPage — Remember me", () => {
  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
  });

  it("renders a 'Remember me' checkbox checked by default", () => {
    renderPage();
    const checkbox = screen.getByRole("checkbox", { name: /remember me/i });
    expect(checkbox).toBeInTheDocument();
    expect(checkbox).toBeChecked();
  });

  it("stores token in localStorage when 'Remember me' is checked (default)", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "secret123");
    await user.click(screen.getByRole("button", { name: /sign in/i }));
    await screen.findByTestId("owner-home");

    expect(localStorage.getItem("auth_token")).not.toBeNull();
    expect(sessionStorage.getItem("auth_token")).toBeNull();
  });

  it("stores token in sessionStorage when 'Remember me' is unchecked", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole("checkbox", { name: /remember me/i }));

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "secret123");
    await user.click(screen.getByRole("button", { name: /sign in/i }));
    await screen.findByTestId("owner-home");

    expect(sessionStorage.getItem("auth_token")).not.toBeNull();
    expect(localStorage.getItem("auth_token")).toBeNull();
  });

  it("'Forgot password?' and 'Remember me' are on the same row", () => {
    renderPage();
    const forgotLink = screen.getByRole("link", { name: /forgot password/i });
    const checkbox   = screen.getByRole("checkbox", { name: /remember me/i });
    expect(forgotLink.closest("div")).toBe(checkbox.closest("label")?.closest("div"));
  });
});

describe("LoginPage — OAuth", () => {
  afterEach(() => vi.unstubAllEnvs());

  it("renders the Continue with Google button", () => {
    renderPage();
    expect(screen.getByRole("button", { name: /continue with google/i })).toBeInTheDocument();
  });

  // Apple Sign-In has no real client ID configured anywhere yet (deferred pending
  // Apple Developer Program setup) — OAuthButtons hides the button rather than
  // shipping one that renders normally and only fails when clicked.
  it("hides the Continue with Apple button when VITE_APPLE_CLIENT_ID is not configured", () => {
    vi.stubEnv("VITE_APPLE_CLIENT_ID", "");
    renderPage();
    expect(screen.queryByRole("button", { name: /continue with apple/i })).not.toBeInTheDocument();
  });

  it("renders the Continue with Apple button once VITE_APPLE_CLIENT_ID is configured", () => {
    vi.stubEnv("VITE_APPLE_CLIENT_ID", "fake-apple-client-id");
    renderPage();
    expect(screen.getByRole("button", { name: /continue with apple/i })).toBeInTheDocument();
  });

  it("Google OAuth success dispatches credentials and navigates to role home", async () => {
    const user  = userEvent.setup();
    const store = renderPage();

    await user.click(screen.getByRole("button", { name: /continue with google/i }));

    await screen.findByTestId("owner-home");
    expect(store.getState().auth.role).toBe("owner");
    expect(store.getState().auth.token).toBeTruthy();
  });

  it("Google OAuth success stores the refresh token from the response, not null", async () => {
    const user  = userEvent.setup();
    const store = renderPage();

    await user.click(screen.getByRole("button", { name: /continue with google/i }));

    await screen.findByTestId("owner-home");
    expect(store.getState().auth.refreshToken).toBe("fake-refresh-token");
  });

  it("shows the server's message when the OAuth login request fails", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/oauth/login", () =>
        HttpResponse.json({ message: "No account found. Please register first." }, { status: 400 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole("button", { name: /continue with google/i }));

    // OAUTH-ERROR-HIDDEN (21 Dec): an alert alone isn't enough; it used to say "Sign-in failed. Please try again."
    expect(await screen.findByRole("alert")).toHaveTextContent("No account found. Please register first.");
  });

  // OAUTH-ERROR-HIDDEN (21 Dec): the API's real answer for a Google account with no TattooOS account.
  it("no account (OAUTH_NO_ACCOUNT): the message, then Sign up (keeping studioId) and Start your free trial", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/oauth/login", () =>
        HttpResponse.json(
          { status: 422, message: "No account found with this email. Please register first.", code: "OAUTH_NO_ACCOUNT" },
          { status: 422 },
        ),
      ),
    );

    const user = userEvent.setup();
    renderPage("/login?studioId=studio-1");

    await user.click(screen.getByRole("button", { name: /continue with google/i }));

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("No account found with this email. Please register first.");
    const signUps = screen.getAllByRole("link", { name: "Sign up" });
    expect(signUps).toHaveLength(2); // the alert's, then the footer's
    expect(signUps[0]).toHaveAttribute("href", "/client-register?studioId=studio-1");
    const trials = screen.getAllByRole("link", { name: "Start your free trial" });
    expect(trials).toHaveLength(2);
    expect(trials[0]).toHaveAttribute("href", "/register");
  });
});
