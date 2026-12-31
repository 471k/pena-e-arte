import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { authApi, type UserSessionResponse } from "@/features/auth/authApi";
import { SignedInDevicesPage } from "@/features/auth/components/SignedInDevicesPage";
import { Role } from "@/shared/types/roles";

// PB3: the "Signed-in devices" page. The server decides which devices are the caller's and which one is this one;
// the page shows them, signs one out, or signs out all the others after a confirmation.

const SESSIONS = "http://localhost/api/v1/auth/sessions";
const hoursAgo = (h: number) => new Date(Date.now() - h * 3_600_000).toISOString();

const LAPTOP: UserSessionResponse = { id: "s-laptop", device: "Chrome on Windows", signedInAt: hoursAgo(72), lastActiveAt: hoursAgo(0), current: true };
const PHONE: UserSessionResponse = { id: "s-phone", device: "Safari on iOS", signedInAt: hoursAgo(48), lastActiveAt: hoursAgo(3), current: false };
const TABLET: UserSessionResponse = { id: "s-tablet", device: "Chrome on Android", signedInAt: hoursAgo(240), lastActiveAt: hoursAgo(50), current: false };

let live: UserSessionResponse[] = [];
let deleted: string[] = [];
let revokeOthersCalls = 0;

const server = setupServer(
  http.get(SESSIONS, () => HttpResponse.json(live)),
  // A client isn't offered two-step sign-in: TwoStepSection.test.tsx is about who is.
  http.get("http://localhost/api/v1/auth/two-step", () =>
    HttpResponse.json({ isOffered: false, on: false, since: null, recoveryCodesLeft: 0, canTurnOff: false, hasPassword: true, isRequired: false })),
  http.delete(`${SESSIONS}/:id`, ({ params }) => {
    deleted.push(String(params.id));
    live = live.filter((s) => s.id !== params.id);
    return new HttpResponse(null, { status: 204 });
  }),
  http.post(`${SESSIONS}/revoke-others`, () => {
    revokeOthersCalls++;
    const signedOut = live.filter((s) => !s.current).length;
    live = live.filter((s) => s.current);
    return HttpResponse.json({ signedOut });
  }),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => {
  server.resetHandlers();
  cleanup();
  deleted = [];
  revokeOthersCalls = 0;
});
afterAll(() => server.close());

function renderPage(sessions: UserSessionResponse[]) {
  live = [...sessions];
  const store = configureStore({
    reducer: { auth: authReducer, ui: uiReducer, [authApi.reducerPath]: authApi.reducer },
    middleware: (gd) => gd().concat(authApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u-001", email: "test@test.com" }, token: "fake-token", tenantId: "s-001", role: Role.Client, pendingReferralCode: null, impersonation: null } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/account/devices"]}>
        <SignedInDevicesPage />
      </MemoryRouter>
    </Provider>,
  );
}

const list = () => screen.findByRole("list", { name: "Signed-in devices" });

describe("SignedInDevicesPage", () => {
  // AUTH-SECOND-STEP: the page an admin is led to while the second step is required and not set up.
  it.each([
    { on: false, asks: true },
    { on: true, asks: false },
  ])("says at the top what an admin still has to do, and leads to it (two-step sign-in on: $on)", async ({ on, asks }) => {
    server.use(http.get("http://localhost/api/v1/auth/two-step", () => HttpResponse.json({
      isOffered: true, on, since: on ? hoursAgo(5) : null, recoveryCodesLeft: on ? 10 : 0, canTurnOff: false, hasPassword: true, isRequired: true,
    })));
    renderPage([LAPTOP]);
    await screen.findByRole("heading", { name: "Two-step sign-in" });

    const sentence = screen.queryByText("Admins need two-step sign-in. It takes about two minutes.");
    if (!asks) {
      expect(sentence).not.toBeInTheDocument();
      return;
    }
    expect(sentence).toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Set it up" }));
    expect(screen.getByRole("button", { name: "Turn on" })).toHaveFocus();
  });

  it("lists each device with when it was last active, and marks this one", async () => {
    renderPage([LAPTOP, PHONE, TABLET]);

    const items = within(await list()).getAllByRole("listitem");
    expect(items).toHaveLength(3);
    expect(items[0]).toHaveTextContent("Chrome on Windows");
    expect(items[0]).toHaveTextContent("This device");
    expect(items[0]).toHaveTextContent("Active now");
    expect(items[1]).toHaveTextContent("Safari on iOS");
    expect(items[1]).toHaveTextContent("Last active 3h ago");
    expect(items[2]).toHaveTextContent("Last active 2d ago");
    expect(screen.getByRole("heading", { level: 1, name: "Signed-in devices" })).toBeInTheDocument();
  });

  it("this device has no Sign out button of its own; the others each have one that names the device", async () => {
    renderPage([LAPTOP, PHONE, TABLET]);
    await list();

    expect(screen.getByRole("button", { name: "Sign out Safari on iOS, last active 3h ago" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Sign out Chrome on Android, last active 2d ago" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^Sign out Chrome on Windows/ })).toBeNull();
  });

  it("signing one device out asks the server for that one, says so, and takes it off the list", async () => {
    renderPage([LAPTOP, PHONE, TABLET]);
    await list();

    await userEvent.click(screen.getByRole("button", { name: /^Sign out Safari on iOS/ }));

    expect(await screen.findByRole("status")).toHaveTextContent("Safari on iOS was signed out.");
    expect(deleted).toEqual(["s-phone"]);
    // The message comes with the answer; the list is loaded again after it.
    await waitFor(async () => expect(within(await list()).getAllByRole("listitem")).toHaveLength(2));
    expect(screen.queryByText("Safari on iOS")).toBeNull();
  });

  it("signing out the others asks first, and Cancel sends nothing", async () => {
    renderPage([LAPTOP, PHONE, TABLET]);
    await list();

    await userEvent.click(screen.getByRole("button", { name: "Sign out of all other devices" }));
    const dialog = await screen.findByRole("alertdialog");
    expect(dialog).toHaveTextContent("2 other devices will have to sign in again. This device stays signed in.");
    await userEvent.click(within(dialog).getByRole("button", { name: "Cancel" }));

    expect(revokeOthersCalls).toBe(0);
    expect(within(await list()).getAllByRole("listitem")).toHaveLength(3);
  });

  it("confirming signs the others out, says how many, and leaves only this device", async () => {
    renderPage([LAPTOP, PHONE, TABLET]);
    await list();

    await userEvent.click(screen.getByRole("button", { name: "Sign out of all other devices" }));
    await userEvent.click(within(await screen.findByRole("alertdialog")).getByRole("button", { name: "Sign out the others" }));

    expect(await screen.findByRole("status")).toHaveTextContent("2 other devices were signed out.");
    expect(revokeOthersCalls).toBe(1);
    await waitFor(async () => expect(within(await list()).getAllByRole("listitem")).toHaveLength(1));
    expect(screen.queryByRole("button", { name: "Sign out of all other devices" })).toBeNull();
  });

  it("with only this device signed in there is nothing to sign out", async () => {
    renderPage([LAPTOP]);
    await list();

    expect(screen.queryByRole("button", { name: /Sign out/ })).toBeNull();
  });

  it("when the server refuses, its reason is shown and the list stays", async () => {
    server.use(http.delete(`${SESSIONS}/:id`, () =>
      HttpResponse.json({ message: "This device is no longer signed in, so it can't sign other devices out. Sign in again and try again." }, { status: 403 })));
    renderPage([LAPTOP, PHONE]);
    await list();

    await userEvent.click(screen.getByRole("button", { name: /^Sign out Safari on iOS/ }));

    expect(await screen.findByRole("alert")).toHaveTextContent("This device is no longer signed in");
    expect(within(await list()).getAllByRole("listitem")).toHaveLength(2);
  });

  it("a list that can't be loaded says so and offers another try", async () => {
    let fail = true;
    server.use(http.get(SESSIONS, () => (fail ? HttpResponse.json({ message: "boom" }, { status: 500 }) : HttpResponse.json([LAPTOP]))));
    renderPage([LAPTOP]);

    expect(await screen.findByRole("alert")).toHaveTextContent("Your devices couldn't be loaded.");

    fail = false;
    await userEvent.click(screen.getByRole("button", { name: "Try again" }));

    expect(within(await list()).getAllByRole("listitem")).toHaveLength(1);
  });

  it("a sign-in older than this feature shows no device yet, and says how to fix that", async () => {
    renderPage([]);

    expect(await screen.findByText(/No devices to show yet\. Sign out and sign in again/)).toBeInTheDocument();
  });

  it("when no device is marked as this one, it says so", async () => {
    renderPage([PHONE]);
    await list();

    expect(screen.getByText(/This device isn't marked yet/)).toBeInTheDocument();
  });
});
