import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import { ClientRegisterPage } from "@/features/auth/components/ClientRegisterPage";
import { LoginPage } from "@/features/auth/components/LoginPage";

// Clients and Google (ACCOUNT-PAGES step 2, 23 Dec 2026): useClientOAuth, through the two pages that use it.

const GOOGLE_TOKEN = "fake-google-id-token";

vi.mock("@/shared/components/GoogleSignInButton", () => ({
  GoogleSignInButton: ({ onCredential, disabled }: { onCredential: (credential: string) => void; disabled?: boolean }) => (
    <button type="button" disabled={disabled} onClick={() => onCredential(GOOGLE_TOKEN)}>Continue with Google</button>
  ),
}));

const ROLE_CLAIM = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role";
const base64Url = (value: object) => btoa(JSON.stringify(value)).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
const jwt = (role: string) =>
  `${base64Url({ alg: "HS256" })}.${base64Url({ sub: "u-1", email: "ana@example.com", [ROLE_CLAIM]: role, exp: 9_999_999_999 })}.sig`;

const NO_ACCOUNT = { status: 422, message: "No account found with this email. Please register first.", code: "OAUTH_NO_ACCOUNT" };
const TAKEN = { status: 422, message: "Username 'ana@example.com' is already taken.; Email 'ana@example.com' is already taken." };

/** What the server knows and is asked. `limit` answers 429 to that many sign-ins once the account exists. */
let account: { role: string } | null;
let limit: number;
let calls: string[];
let registered: unknown[];

const server = setupServer(
  http.post("http://localhost/api/v1/auth/oauth/login", async ({ request }) => {
    calls.push("login");
    expect(await request.json()).toEqual({ provider: "google", idToken: GOOGLE_TOKEN });
    if (!account) return HttpResponse.json(NO_ACCOUNT, { status: 422 });
    if (limit > 0) { limit -= 1; return HttpResponse.json({ status: 429, message: "Too Many Requests" }, { status: 429 }); }
    return HttpResponse.json({ accessToken: jwt(account.role), refreshToken: "r", tokenType: "Bearer" });
  }),
  http.post("http://localhost/api/v1/auth/oauth/register", async ({ request }) => {
    calls.push("register");
    registered.push(await request.json());
    if (account) return HttpResponse.json(TAKEN, { status: 422 });
    account = { role: "client" };
    return new HttpResponse(null, { status: 204 });
  }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
beforeEach(() => { account = null; limit = 0; calls = []; registered = []; });
afterEach(() => { server.resetHandlers(); localStorage.clear(); sessionStorage.clear(); cleanup(); });
afterAll(() => server.close());

const PAGES = ["/book", "/discover", "/dashboard", "/my-appointments", "/artist/ana"];

function open(path: string) {
  const store = configureStore({
    reducer: { auth: authReducer, [authApi.reducerPath]: authApi.reducer },
    middleware: (gd) => gd().concat(authApi.middleware),
  });
  const router = createMemoryRouter(
    [
      { path: "/client-register", element: <ClientRegisterPage /> },
      { path: "/login", element: <LoginPage /> },
      ...PAGES.map((page) => ({ path: page, element: <div>{page}</div> })),
    ],
    { initialEntries: [path] },
  );
  render(<Provider store={store}><RouterProvider router={router} /></Provider>);
  return { store, router, user: userEvent.setup() };
}

const google = () => screen.getByRole("button", { name: "Continue with Google" });
const clientChoice = () => screen.findByRole("button", { name: /^Client account/ });

function expectTokenNowhere({ store, router }: ReturnType<typeof open>) {
  const places = [store.getState(), { ...localStorage }, { ...sessionStorage }, router.state.location, router.state.navigation, history.state, location.href];
  expect(JSON.stringify(places)).not.toContain(GOOGLE_TOKEN);
}

describe("/client-register with Google", () => {
  it.each([
    ["/client-register", { provider: "google", idToken: GOOGLE_TOKEN, role: "client" }, "/discover"],
    ["/client-register?studioId=studio-1", { provider: "google", idToken: GOOGLE_TOKEN, role: "client", studioId: "studio-1" }, "/book"],
    ["/client-register?redirect=%2Fartist%2Fana", { provider: "google", idToken: GOOGLE_TOKEN, role: "client" }, "/artist/ana"],
  ])("%s, a new email: the account is made, then signed in with the same token", async (path, body, home) => {
    const page = open(path);
    await page.user.click(google());

    expect(await screen.findByText(home)).toBeInTheDocument();
    expect(calls).toEqual(["login", "register", "login"]);
    expect(registered).toEqual([body]);
    expect(page.store.getState().auth.role).toBe("client");
    expectTokenNowhere(page);
  });

  it.each([["client", "/discover"], ["owner", "/dashboard"]])("an email with a %s account is signed in, and goes to %s", async (role, home) => {
    account = { role };
    const { user } = open("/client-register");
    await user.click(google());

    expect(await screen.findByText(home)).toBeInTheDocument();
    expect(calls).toEqual(["login"]);
  });

  it("a 429 half way says to wait; pressing again signs in to the account made before", async () => {
    limit = 1;
    const page = open("/client-register");
    await page.user.click(google());

    expect(await screen.findByText("Too many tries. Wait a minute, then try again.")).toBeInTheDocument();
    expect(page.store.getState().auth.role).toBeNull();
    expectTokenNowhere(page);

    await waitFor(() => expect(google()).toBeEnabled());
    await page.user.click(google());
    expect(await screen.findByText("/discover")).toBeInTheDocument();
    expect(calls).toEqual(["login", "register", "login", "login"]);
  });

  it("the server's no is shown in its own words, and nobody is signed in", async () => {
    const words = "Google hasn't confirmed this email address. Create your account with a password instead.";
    server.use(http.post("http://localhost/api/v1/auth/oauth/register", () => HttpResponse.json({ status: 422, message: words }, { status: 422 })));
    const { store, user } = open("/client-register");
    await user.click(google());

    expect(await screen.findByRole("alert")).toHaveTextContent(words);
    expect(store.getState().auth.role).toBeNull();
  });

  it("an email whose account can't sign in isn't sent round in circles", async () => {
    server.use(http.post("http://localhost/api/v1/auth/oauth/register", () => HttpResponse.json(TAKEN, { status: 422 })));
    const { user } = open("/client-register");
    await user.click(google());

    expect(await screen.findByRole("alert")).toHaveTextContent("This email already has an account. Sign in, or use another email.");
    expect(calls).toEqual(["login", "login"]);
  });

  it("pressing Google's button doesn't complain about the empty form: nothing above it may move", async () => {
    server.use(http.post("http://localhost/api/v1/auth/oauth/login", () => HttpResponse.json({ status: 429 }, { status: 429 })));
    const { user } = open("/client-register");
    expect(screen.getByLabelText("First name")).toHaveFocus();
    await user.click(google());

    expect(await screen.findByText("Too many tries. Wait a minute, then try again.")).toBeInTheDocument();
    expect(screen.queryByText(/is required/)).not.toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("the terms name both ways of signing up", () => {
    open("/client-register");
    expect(screen.getByText(/^By creating an account, with a password or with Google, you agree to our/)).toBeInTheDocument();
  });
});

describe("/login, an email Google knows and TattooOS doesn't", () => {
  it("nothing is created until the choice is made; it then uses the token Google just gave", async () => {
    const page = open("/login?studioId=studio-1");
    await page.user.click(google());
    const choice = await clientChoice();

    expect(choice).toHaveTextContent("Uses the same Google email");
    expect(screen.getByText(/^By creating a client account you agree to our/)).toBeInTheDocument();
    expect(calls).toEqual(["login"]);
    expectTokenNowhere(page);

    await page.user.click(choice);
    expect(await screen.findByText("/book")).toBeInTheDocument();
    expect(calls).toEqual(["login", "register", "login"]);
    expect(registered).toEqual([{ provider: "google", idToken: GOOGLE_TOKEN, role: "client", studioId: "studio-1" }]);
    expectTokenNowhere(page);
  });

  it.each([["/login", "/discover"], ["/login?redirect=%2Fartist%2Fana", "/artist/ana"]])("%s leads a new client to %s, not to the bookings they don't have yet", async (path, home) => {
    const { user } = open(path);
    await user.click(google());
    await user.click(await clientChoice());
    expect(await screen.findByText(home)).toBeInTheDocument();
  });

  it("\"Keep me signed in\" turned off holds for the new account too", async () => {
    const { user } = open("/login");
    await user.click(screen.getByRole("checkbox", { name: "Keep me signed in" }));
    await user.click(google());
    await user.click(await clientChoice());
    await screen.findByText("/discover");
    expect(JSON.stringify({ ...sessionStorage })).toContain(jwt("client"));
    expect(JSON.stringify({ ...localStorage })).not.toContain(jwt("client"));
  });

  it("a 429 half way: the choice stays, and pressing it again signs in", async () => {
    limit = 1;
    const { user } = open("/login");
    await user.click(google());
    await user.click(await clientChoice());

    const message = await screen.findByText("Too many tries. Wait a minute, then try again.");
    await waitFor(() => expect(message.closest("[role='status']")).toHaveFocus());

    await user.click(await clientChoice());
    expect(await screen.findByText("/discover")).toBeInTheDocument();
    expect(calls).toEqual(["login", "register", "login", "register", "login"]);
  });

  it("refused for good: the reason has the focus, and the choices are links to the forms again", async () => {
    const words = "Your Google sign-in has expired or isn't valid. Use the Google button again.";
    server.use(http.post("http://localhost/api/v1/auth/oauth/register", () => HttpResponse.json({ status: 422, message: words }, { status: 422 })));
    const { user } = open("/login");
    await user.click(google());
    await user.click(await clientChoice());

    const message = await screen.findByText(words);
    await waitFor(() => expect(message.closest("[role='alert']")).toHaveFocus());
    expect(screen.getByRole("link", { name: /^Create a client account/ })).toHaveAttribute("href", "/client-register");
    expect(screen.queryByRole("button", { name: /^Client account/ })).not.toBeInTheDocument();
  });

  it("a second press while the account is being made does nothing", async () => {
    let finish = () => {};
    const held = new Promise<void>((resolve) => { finish = resolve; });
    server.use(http.post("http://localhost/api/v1/auth/oauth/register", async () => {
      calls.push("register");
      await held;
      account = { role: "client" };
      return new HttpResponse(null, { status: 204 });
    }));
    const { user } = open("/login");
    await user.click(google());
    await user.click(await clientChoice());

    expect(await screen.findByText("Creating your account…")).toBeInTheDocument();
    expect(await clientChoice()).toHaveAttribute("aria-disabled", "true");
    await user.click(await clientChoice());
    finish();
    await screen.findByText("/discover");
    expect(calls).toEqual(["login", "register", "login"]);
  });
});
