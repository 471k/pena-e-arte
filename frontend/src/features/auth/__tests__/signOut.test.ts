import { describe, it, expect, beforeAll, afterEach, afterAll, vi } from "vitest";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { signOut } from "@/features/auth/signOut";

// PB3: signing out forgets the tokens here at once and, in the background, ends this device's session on the server.

const ROLE_CLAIM = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role";
const b64url = (s: string) => btoa(s).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
function jwt(expOffsetSeconds: number, sub: string): string {
  const claims = { sub, email: "owner@test.com", [ROLE_CLAIM]: "owner", exp: Math.floor(Date.now() / 1000) + expOffsetSeconds };
  return `${b64url(JSON.stringify({ alg: "HS256", typ: "JWT" }))}.${b64url(JSON.stringify(claims))}.sig`;
}

const FRESH = jwt(600, "fresh");
const EXPIRED = jwt(-600, "expired");
const RENEWED = jwt(600, "renewed");

let signOutAuth: (string | null)[] = [];
let refreshBodies: unknown[] = [];

const server = setupServer(
  http.post("http://localhost/api/v1/auth/sign-out", ({ request }) => {
    signOutAuth.push(request.headers.get("Authorization"));
    return new HttpResponse(null, { status: 204 });
  }),
  http.post("http://localhost/api/v1/auth/refresh", async ({ request }) => {
    refreshBodies.push(await request.json());
    return HttpResponse.json({ accessToken: RENEWED, refreshToken: "rt-new", tokenType: "Bearer" });
  }),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => {
  server.resetHandlers();
  signOutAuth = [];
  refreshBodies = [];
  localStorage.clear();
  sessionStorage.clear();
});
afterAll(() => server.close());

function makeStore(token: string | null, refreshToken: string | null, impersonation: unknown = null) {
  return configureStore({
    reducer: { auth: authReducer, ui: uiReducer },
    preloadedState: {
      auth: {
        user: token ? { id: "user-0001", email: "owner@test.com" } : null,
        token, refreshToken, tenantId: null, role: "owner", pendingReferralCode: null, impersonation,
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      } as any,
    },
  });
}

const served = () => vi.waitFor(() => expect(signOutAuth).toHaveLength(1));

describe("signOut", () => {
  it("forgets the tokens on this device before the server has answered", async () => {
    localStorage.setItem("auth_token", FRESH);
    localStorage.setItem("auth_refresh_token", "rt-1");
    const store = makeStore(FRESH, "rt-1");

    store.dispatch(signOut());

    expect(store.getState().auth.token).toBeNull();
    expect(store.getState().auth.refreshToken).toBeNull();
    expect(localStorage.getItem("auth_refresh_token")).toBeNull();
    await served(); // so the request doesn't arrive in the next test
  });

  it("tells the server, with the token this device had", async () => {
    const store = makeStore(FRESH, "rt-1");

    store.dispatch(signOut());
    await served();

    expect(signOutAuth).toEqual([`Bearer ${FRESH}`]);
    expect(refreshBodies).toEqual([]);
  });

  it("renews an access token that has run out first, so a tab left open for hours still ends its session", async () => {
    const store = makeStore(EXPIRED, "rt-1");

    store.dispatch(signOut());
    await served();

    expect(refreshBodies).toEqual([{ refreshToken: "rt-1" }]);
    expect(signOutAuth).toEqual([`Bearer ${RENEWED}`]);
    // The renewed tokens are used for that one call only: this device stays signed out.
    expect(store.getState().auth.token).toBeNull();
    expect(localStorage.getItem("auth_token")).toBeNull();
  });

  it("a server that can't be reached doesn't stop the sign-out here", async () => {
    server.use(http.post("http://localhost/api/v1/auth/sign-out", () => HttpResponse.error()));
    const store = makeStore(FRESH, "rt-1");

    expect(() => store.dispatch(signOut())).not.toThrow();
    await new Promise((resolve) => setTimeout(resolve, 20));

    expect(store.getState().auth.token).toBeNull();
  });

  it("sends nothing when nobody is signed in, or while acting as a studio", async () => {
    makeStore(null, null).dispatch(signOut());
    makeStore(FRESH, null, { sessionId: "imp-1" }).dispatch(signOut());
    await new Promise((resolve) => setTimeout(resolve, 20));

    expect(signOutAuth).toEqual([]);
    expect(refreshBodies).toEqual([]);
  });
});
