import { describe, it, expect, beforeAll, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup, within, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { authApi } from "@/features/auth/authApi";
import { clientsApi } from "@/features/clients/clientsApi";
import { MyStudiosPage } from "@/features/auth/components/MyStudiosPage";
import { DeleteAccountSection } from "@/features/clients/components/DeleteAccountSection";
import { RoleGuard } from "@/app/router";
import { Role } from "@/shared/types/roles";

// LEAVE-LANDS-ON-DISCOVER (21 Dec 2026). Deleting an account, or leaving the studio a client is signed in to, ends on
// Discover; it used to end on the sign-in page. The cause: since PAGES-ON-DEMAND a page's code loads when the page is
// opened, so a move to Discover waits for it, and signing out before the move ended let the page's own role guard
// (router.tsx, RoleGuard) send the visitor to /login?redirect=… instead. These tests use the app's kind of router
// (a data router, Discover's code loading on demand) and the real guard, the two things the old tests left out.

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

const ROLE_CLAIM = "http://schemas.microsoft.com/ws/2008/06/identity/claims/role";
const toBase64Url = (s: string): string => btoa(s).replace(/\+/g, "-").replace(/\//g, "_").replace(/=+$/, "");
const tokenFor = (tenantId: string | null): string =>
  `${toBase64Url(JSON.stringify({ alg: "HS256", typ: "JWT" }))}.${toBase64Url(JSON.stringify({
    sub: "u-1", email: "client@test.com", [ROLE_CLAIM]: "client", exp: Math.floor(Date.now() / 1000) + 3_600,
    ...(tenantId ? { tenant_id: tenantId } : {}),
  }))}.sig`;

const STUDIOS = [
  { studioId: "studio-aaa", name: "Alpha Ink", slug: "alpha-ink", city: "Tirana", coverImageUrl: null, isStudioActive: true },
  { studioId: "studio-bbb", name: "Beta Art", slug: "beta-art", city: "Durrës", coverImageUrl: null, isStudioActive: true },
];

let refreshAnswer: () => Response = () =>
  HttpResponse.json({ accessToken: tokenFor("studio-bbb"), refreshToken: "rt-2", tokenType: "Bearer" });

const server = setupServer(
  http.get("*/api/v1/auth/my-studios", () => HttpResponse.json(STUDIOS)),
  http.delete("*/api/v1/auth/my-studios/:studioId", () => HttpResponse.json({ isLeavingActiveTenant: true })),
  http.post("*/api/v1/auth/refresh", () => refreshAnswer()),
  http.post("*/api/v1/clients/me/erase-data", () => new HttpResponse(null, { status: 204 })),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  server.resetHandlers();
  cleanup();
  localStorage.clear();
  sessionStorage.clear();
  refreshAnswer = () => HttpResponse.json({ accessToken: tokenFor("studio-bbb"), refreshToken: "rt-2", tokenType: "Bearer" });
});
afterAll(() => server.close());

function renderApp(start: "/my-studios" | "/settings") {
  const store = configureStore({
    reducer: {
      auth: authReducer, ui: uiReducer,
      [authApi.reducerPath]: authApi.reducer,
      [clientsApi.reducerPath]: clientsApi.reducer,
    },
    middleware: (gd) => gd().concat(authApi.middleware, clientsApi.middleware),
    preloadedState: {
      auth: {
        ...authReducer(undefined, { type: "init" }),
        user: { id: "u-1", email: "client@test.com" }, token: tokenFor("studio-aaa"), refreshToken: "rt-1",
        tenantId: "studio-aaa", role: Role.Client,
      },
    },
  });
  const router = createMemoryRouter(
    [
      {
        element: <RoleGuard allowedRoles={[Role.Client]} />,
        children: [
          { path: "/my-studios", element: <MyStudiosPage /> },
          { path: "/settings", element: <DeleteAccountSection /> },
        ],
      },
      {
        path: "/discover",
        // As in the app: Discover's code arrives a moment after the move starts.
        lazy: async () => {
          await new Promise((resolve) => { setTimeout(resolve, 30); });
          return { Component: () => <p>Discover page</p> };
        },
      },
      { path: "/login", element: <p>Sign-in page</p> },
    ],
    { initialEntries: [start] },
  );
  const visited: string[] = [];
  router.subscribe((state) => { visited.push(state.location.pathname); });
  render(
    <Provider store={store}>
      <RouterProvider router={router} />
    </Provider>,
  );
  return { store, router, visited };
}

async function leaveAlpha() {
  const user = userEvent.setup();
  await screen.findByText("Alpha Ink");
  await user.click(screen.getAllByRole("button", { name: /more options/i })[0]);
  await user.click(screen.getByRole("menuitem", { name: /leave studio/i }));
  await user.click(screen.getByRole("button", { name: /^leave studio$/i }));
}

describe("leaving the studio a client is signed in to", () => {
  it("ends on Discover, still signed in, with a token for another of their studios", async () => {
    const { store, router, visited } = renderApp("/my-studios");
    await leaveAlpha();

    expect(await screen.findByText("Discover page")).toBeInTheDocument();
    await waitFor(() => expect(store.getState().auth.tenantId).toBe("studio-bbb"));
    expect(store.getState().auth.role).toBe(Role.Client);
    expect(store.getState().auth.refreshToken).toBe("rt-2");
    expect(router.state.location.pathname).toBe("/discover");
    expect(router.state.location.search).toBe("");
    expect(visited).not.toContain("/login");
  });

  it("a renewal the server refuses signs out, still on Discover", async () => {
    refreshAnswer = () => HttpResponse.json({ message: "Invalid refresh token." }, { status: 422 });
    const { store, router, visited } = renderApp("/my-studios");
    await leaveAlpha();

    expect(await screen.findByText("Discover page")).toBeInTheDocument();
    await waitFor(() => expect(store.getState().auth.role).toBeNull());
    expect(router.state.location.pathname).toBe("/discover");
    expect(visited).not.toContain("/login");
  });

  it("a renewed token that still names the studio just left signs out, still on Discover", async () => {
    refreshAnswer = () => HttpResponse.json({ accessToken: tokenFor("studio-aaa"), refreshToken: "rt-2", tokenType: "Bearer" });
    const { store, router, visited } = renderApp("/my-studios");
    await leaveAlpha();

    await waitFor(() => expect(store.getState().auth.role).toBeNull());
    expect(router.state.location.pathname).toBe("/discover");
    expect(visited).not.toContain("/login");
  });
});

describe("deleting an account", () => {
  it("ends on Discover, signed out, with no redirect back", async () => {
    const { store, router, visited } = renderApp("/settings");
    const user = userEvent.setup();

    await user.click(screen.getByRole("button", { name: /delete my account/i }));
    const dialog = await screen.findByRole("dialog");
    await user.type(within(dialog).getByLabelText(/type .* to confirm/i), "DELETE");
    await user.click(within(dialog).getByRole("button", { name: /delete my account/i }));

    expect(await screen.findByText("Discover page")).toBeInTheDocument();
    await waitFor(() => expect(store.getState().auth.role).toBeNull());
    expect(store.getState().auth.token).toBeNull();
    expect(router.state.location.pathname).toBe("/discover");
    expect(router.state.location.search).toBe("");
    expect(visited).not.toContain("/login");
  });
});
