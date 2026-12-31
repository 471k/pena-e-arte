import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup, fireEvent, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { createMemoryRouter, MemoryRouter, Route, RouterProvider, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import { ACCOUNT_COPY } from "@/features/auth/components/account/accountCopy";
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

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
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

const REFUSED = "Email or password is wrong. Check both, or reset your password. Signed up with Google? Use the Google button.";

function refuseWith(status: number, body: object = {}) {
  server.use(http.post("http://localhost/api/v1/auth/login", () => HttpResponse.json(body, { status })));
}

async function submit(user: ReturnType<typeof userEvent.setup>, email = "owner@test.com") {
  await user.type(screen.getByLabelText(/email/i), email);
  await user.type(screen.getByLabelText("Password"), "wrongpass");
  await user.click(screen.getByRole("button", { name: /^sign in$/i }));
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
    // Two ways on, of equal weight: a client account and a studio.
    expect(screen.getByRole("link", { name: /^Create a client account/ })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^Register your studio/ })).toBeInTheDocument();
    // Boilerplate CardDescription must be gone
    expect(
      screen.queryByText(/enter your credentials to access your account/i)
    ).not.toBeInTheDocument();
  });

  it("shows the session-expired banner when ?reason=session_expired is in the URL", () => {
    renderPage("/login?reason=session_expired");
    expect(screen.getByText("You were signed out. Sign in again to go on.")).toBeInTheDocument();
  });

  it("does not show session-expired banner without the query param", () => {
    renderPage();
    expect(screen.queryByText(/you were signed out/i)).not.toBeInTheDocument();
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

  // The same words for an unknown email, a wrong password and a closed account, whatever the API says: they must not
  // tell which emails have an account.
  it("a refused sign-in says the page's own words, not the API's", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/login", () =>
        HttpResponse.json({ status: 422, message: "Invalid credentials." }, { status: 422 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "wrongpass");
    await user.click(screen.getByRole("button", { name: /sign in/i }));

    expect(await screen.findByRole("alert")).toHaveTextContent(REFUSED);
    expect(screen.queryByText("Invalid credentials.")).not.toBeInTheDocument();
  });

  it("says the same when the refusal has no message", async () => {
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

    expect(await screen.findByRole("alert")).toHaveTextContent(REFUSED);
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

    expect(await screen.findByText("We can't reach TattooOS. Check your connection, then try again.")).toBeInTheDocument();
  });

  it("an answer without a token it can read signs nobody in, and says that something went wrong", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/login", () => HttpResponse.json({ somethingNew: true })),
    );
    const user = userEvent.setup();
    const store = renderPage();

    await submit(user);

    const message = await screen.findByText(ACCOUNT_COPY.serverFault);
    await waitFor(() => expect(message.closest("[tabindex='-1']")).toHaveFocus());
    expect(store.getState().auth.token).toBeNull();
    expect(localStorage.length + sessionStorage.length).toBe(0);
  });

  it("redirects to role home when user is already logged in", async () => {
    renderLoggedIn("artist");

    await screen.findByTestId("artist-home");
  });

  it("the header's logo is the only TattooOS mark: it goes home, in the file for a dark ground", () => {
    renderPage();
    const header = screen.getByRole("banner");
    const logo = within(header).getByRole("link", { name: "TattooOS — Home" });
    expect(logo).toHaveAttribute("href", "/");
    // Brand master 1.0.0. The page is dark on every device, so the logo never follows the device's setting.
    expect(Array.from(logo.querySelectorAll("img")).map((img) => img.getAttribute("src"))).toEqual([
      "/brand/after-hours/1.0.0/lockups/small-on-dark.svg",
      "/brand/after-hours/1.0.0/marks/cartridge-micro-on-dark.svg",
    ]);
    expect(logo.querySelector("source")).toBeNull();
    expect(within(screen.getByRole("main")).queryByRole("img")).not.toBeInTheDocument();
  });

  it("does not render the generic credential subtitle", () => {
    renderPage();
    expect(
      screen.queryByText(/enter your credentials to access your account/i)
    ).not.toBeInTheDocument();
  });

  it("after wrong passwords, says how long to wait and links to the reset page", async () => {
    server.use(
      http.post("http://localhost/api/v1/auth/login", () =>
        HttpResponse.json({
          status: 429, code: "SIGN_IN_TOO_SOON", retryAfterSeconds: 120,
          message: "Too many wrong tries. Wait 2 minutes, then try again, or reset your password.",
        }, { status: 429 }),
      ),
    );
    const user = userEvent.setup();
    renderPage();
    await user.type(screen.getByLabelText(/email/i), "ana@example.com");
    await user.type(screen.getByLabelText("Password"), "Password1!");
    await user.click(screen.getByRole("button", { name: "Sign in" }));

    expect(await screen.findByText(/Too many wrong tries\. Wait 2 minutes/)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "reset your password" })).toHaveAttribute("href", "/forgot-password");
    expect(screen.getByLabelText(/email/i)).toHaveValue("ana@example.com");
    expect(screen.getByRole("button", { name: "Sign in" })).toBeEnabled();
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
      await screen.findByText("Too many tries. Wait a minute, then try again.")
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
    expect(alertEl).toHaveTextContent(REFUSED);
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

  it("the studio choice goes to /register and names the trial", () => {
    renderPage();
    const link = screen.getByRole("link", { name: /^Register your studio/ });
    expect(link).toHaveAttribute("href", "/register");
    expect(link).toHaveTextContent("14 days free, no card needed");
  });

  it("always offers a client account at /client-register (studio-less signup)", () => {
    renderPage();
    expect(screen.getByRole("link", { name: /^Create a client account/ })).toHaveAttribute(
      "href", "/client-register",
    );
  });

  it("the client choice carries studioId when present in the URL", () => {
    renderPage("/login?studioId=studio-1");
    expect(screen.getByRole("link", { name: /^Create a client account/ })).toHaveAttribute(
      "href", "/client-register?studioId=studio-1",
    );
  });

  it("does NOT render the old subtitle", () => {
    renderPage();
    expect(
      screen.queryByText("Tattoo Studio Management")
    ).not.toBeInTheDocument();
  });

  it("offers newcomers a heading above the two choices", () => {
    renderPage();
    expect(screen.getByRole("heading", { level: 2, name: "New to TattooOS?" })).toBeInTheDocument();
  });

  it("does NOT render the old 'New studio?' copy", () => {
    renderPage();
    expect(screen.queryByText(/new studio\?/i)).not.toBeInTheDocument();
  });

  it("the footer has the policy links and Contact, each to its own page", () => {
    renderPage();
    const footer = screen.getByRole("contentinfo");
    expect(within(footer).getAllByRole("link").map((a) => [a.textContent?.trim(), a.getAttribute("href")])).toEqual([
      ["Privacy Policy", "/privacy"],
      ["Studio Terms", "/terms"],
      ["Client Terms", "/client-terms"],
      ["Refund Policy", "/refund-policy"],
      ["Contact", "/contact"],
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

  it("the empty password field shows no dots, which read as a password already typed", () => {
    renderPage();
    expect(screen.getByLabelText("Password")).not.toHaveAttribute("placeholder");
  });

  it("the 'Forgot password?' link is a 44px target", () => {
    renderPage();
    const forgotLink = screen.getByRole("link", { name: /forgot password/i });
    expect(forgotLink).toBeInTheDocument();
    expect(forgotLink).toHaveClass("min-h-11");
  });
});

describe("LoginPage — Keep me signed in", () => {
  beforeEach(() => {
    localStorage.clear();
    sessionStorage.clear();
  });

  it("renders a 'Keep me signed in' checkbox, checked by default, with its help line", () => {
    renderPage();
    const checkbox = screen.getByRole("checkbox", { name: "Keep me signed in" });
    expect(checkbox).toBeChecked();
    expect(checkbox).toHaveAccessibleDescription("Turn this off on a shared tablet or computer.");
  });

  it("stores token in localStorage when 'Keep me signed in' is checked (default)", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "secret123");
    await user.click(screen.getByRole("button", { name: /sign in/i }));
    await screen.findByTestId("owner-home");

    expect(localStorage.getItem("auth_token")).not.toBeNull();
    expect(sessionStorage.getItem("auth_token")).toBeNull();
  });

  it("stores token in sessionStorage when 'Keep me signed in' is unchecked", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(screen.getByRole("checkbox", { name: "Keep me signed in" }));

    await user.type(screen.getByLabelText(/email/i), "owner@test.com");
    await user.type(screen.getByLabelText("Password"), "secret123");
    await user.click(screen.getByRole("button", { name: /sign in/i }));
    await screen.findByTestId("owner-home");

    expect(sessionStorage.getItem("auth_token")).not.toBeNull();
    expect(localStorage.getItem("auth_token")).toBeNull();
  });

  it("'Forgot password?' and 'Keep me signed in' are on the same row", () => {
    renderPage();
    const forgotLink = screen.getByRole("link", { name: /forgot password/i });
    const checkbox   = screen.getByRole("checkbox", { name: "Keep me signed in" });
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
  it("no account (OAUTH_NO_ACCOUNT): the question, then a client account and a studio, once each", async () => {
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

    expect(await screen.findByText("No TattooOS account uses this Google email yet. What do you want to create?")).toBeInTheDocument();
    // The two choices already on the page answer it: they get short names, and the heading above them goes.
    // The client one makes the account itself (clientGoogleSignUp.test.tsx).
    expect(screen.getByRole("button", { name: /^Client account\s?Uses the same Google email/ })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /^Studio\s?14 days free/ })).toHaveAttribute("href", "/register");
    expect(screen.queryByRole("heading", { level: 2 })).not.toBeInTheDocument();
    expect(screen.queryByRole("link", { name: /^(Create a client account|Register your studio)/ })).not.toBeInTheDocument();
  });
});

describe("LoginPage — after a refusal (ACCOUNT-PAGES)", () => {
  it("the message has the focus and describes both fields, which are marked invalid", async () => {
    refuseWith(422, { status: 422, message: "Invalid credentials." });
    renderPage();
    await submit(userEvent.setup());

    const message = await screen.findByRole("alert");
    await waitFor(() => expect(message).toHaveFocus());
    for (const field of [screen.getByLabelText(/email/i), screen.getByLabelText("Password")]) {
      expect(field).toHaveAttribute("aria-invalid", "true");
      expect(field).toHaveAccessibleDescription(REFUSED);
    }
  });

  it.each([
    [429, "Too many tries. Wait a minute, then try again.", "status"],
    [500, "Something went wrong on our side. Try again in a moment.", "alert"],
  ])("a %i isn't the fields' fault: they stay valid", async (status, words, role) => {
    refuseWith(status, { status, message: "x" });
    renderPage();
    await submit(userEvent.setup());

    const message = await screen.findByText(words);
    expect(message.closest(`[role="${role}"]`)).toHaveFocus();
    for (const field of [screen.getByLabelText(/email/i), screen.getByLabelText("Password")]) {
      expect(field).toHaveAttribute("aria-invalid", "false");
      expect(field).not.toHaveAccessibleDescription();
    }
  });

  it("the next try takes the message of the last arrival away", async () => {
    refuseWith(422);
    renderPage("/login?reason=session_expired");
    await submit(userEvent.setup());
    expect(await screen.findByRole("alert")).toHaveTextContent(REFUSED);
    expect(screen.queryByText(/you were signed out/i)).not.toBeInTheDocument();
  });

  it("both ways to the reset page carry the typed email in the history entry, never in the address", async () => {
    refuseWith(422);
    const router = createMemoryRouter(
      [{ path: "/login", element: <LoginPage /> }, { path: "/forgot-password", element: <div data-testid="forgot" /> }],
      { initialEntries: ["/login"] },
    );
    render(<Provider store={makeStore()}><RouterProvider router={router} /></Provider>);
    const user = userEvent.setup();
    await submit(user, "ana@test.com");
    await screen.findByRole("alert");

    for (const name of ["Forgot password?", "reset your password"]) {
      expect(screen.getByRole("link", { name })).toHaveAttribute("href", "/forgot-password");
    }
    await user.click(screen.getByRole("link", { name: "reset your password" }));
    await screen.findByTestId("forgot");
    expect(router.state.location.state).toEqual({ email: "ana@test.com" });
    expect(router.state.location.search + router.state.location.hash).toBe("");
  });
});

describe("LoginPage — while it signs in (ACCOUNT-PAGES)", () => {
  it("a second press, by click or Enter, sends nothing, and the button keeps its place in the Tab order", async () => {
    let requests = 0;
    let answer = () => {};
    const answered = new Promise<void>((resolve) => { answer = resolve; });
    server.use(
      http.post("http://localhost/api/v1/auth/login", async () => {
        requests += 1;
        await answered;
        return HttpResponse.json({}, { status: 422 });
      }),
    );
    const user = userEvent.setup();
    renderPage();
    await submit(user);

    const busy = await screen.findByRole("button", { name: /signing in/i });
    expect(busy).not.toBeDisabled();
    expect(busy).toHaveAttribute("aria-disabled", "true");
    await user.click(busy);
    await user.type(screen.getByLabelText("Password"), "{Enter}");
    answer();

    await screen.findByRole("alert");
    expect(requests).toBe(1);
  });
});

describe("LoginPage — why someone is here (ACCOUNT-PAGES)", () => {
  it.each([
    ["?reason=password_changed", "Your password is changed. Sign in with the new one."],
    ["?verified=true", "Your email is confirmed. You can sign in."],
    ["?email-changed=true", "Your email is changed. Sign in with the new one."],
  ])("%s says so, without interrupting a screen reader", (search, words) => {
    renderPage(`/login${search}`);
    expect(screen.getByText(words).closest("[role='status']")).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("the title names what they came for, and a sign-up keeps it", () => {
    renderPage("/login?redirect=%2Fbook%3Fstudio%3Dink");
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent("Sign in to book");
    expect(screen.getByRole("link", { name: /^Create a client account/ }))
      .toHaveAttribute("href", "/client-register?redirect=%2Fbook%3Fstudio%3Dink");
  });

  it("a redirect to another site is dropped: plain title, plain link, and the role's own home after signing in", async () => {
    renderPage("/login?redirect=%2F%2Fevil.example%2Fbook");
    expect(screen.getByRole("heading", { level: 1 })).toHaveTextContent(/^Sign in$/);
    expect(screen.getByRole("link", { name: /^Create a client account/ })).toHaveAttribute("href", "/client-register");
    await submit(userEvent.setup());
    expect(await screen.findByTestId("owner-home")).toBeInTheDocument();
  });
});

describe("LoginPage — Caps Lock (ACCOUNT-PAGES)", () => {
  it("says so while it is on in the password field, and stops when it is off or the field is left", () => {
    renderPage();
    const password = screen.getByLabelText("Password");

    fireEvent.keyDown(password, { key: "A", modifierCapsLock: true });
    expect(screen.getByText("Caps Lock is on.")).toBeInTheDocument();
    fireEvent.keyUp(password, { key: "CapsLock", modifierCapsLock: false });
    expect(screen.queryByText("Caps Lock is on.")).not.toBeInTheDocument();

    fireEvent.keyDown(password, { key: "A", modifierCapsLock: true });
    fireEvent.blur(password);
    expect(screen.queryByText("Caps Lock is on.")).not.toBeInTheDocument();
  });
});
