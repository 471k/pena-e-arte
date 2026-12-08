import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { act, cleanup, render, screen, waitFor } from "@testing-library/react";
import { Provider } from "react-redux";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import { store } from "@/app/store";
import { logout, setCredentials } from "@/features/auth/authSlice";
import { artistsApi } from "@/features/artists/artistsApi";
import { AppUpdateBar } from "../components/AppUpdateBar";
import { appVersionApi } from "../appVersionApi";
import { reloadRequiredByApi } from "../appVersionSlice";

// The REAL store (app/store.ts), not a stand-in: what is tested here is its wiring. AppUpdateBar is mounted
// above the router and never remounts, and the store wipes every slice on sign-out and on a studio switch.
// RTK Query stops polling, and stops refetching on focus, a query whose cache entry was wiped from under it,
// so without store.ts carrying the version slices over, the check would die at the first sign-out.

const build = vi.hoisted(() => ({ commit: "" }));
vi.mock("../buildCommit", () => ({ buildCommit: () => build.commit }));

const MINE = "82031d19c0ffee0123456789abcdef0123456789";
const NEWER = "9748d5ac00000000111111112222222233333333";
const MESSAGE = "TattooOS has been updated. Reload to get the latest version.";
const FIVE_MINUTES = 5 * 60 * 1000;

let liveCommit = MINE;
let versionRequests = 0;
const server = setupServer(
  http.get("http://localhost/version.json", () => {
    versionRequests++;
    return HttpResponse.json({ commit: liveCommit });
  }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterAll(() => server.close());
afterEach(() => {
  cleanup();
  vi.useRealTimers();
  liveCommit = MINE;
  versionRequests = 0;
  build.commit = "";
  localStorage.clear();
  sessionStorage.clear();
});

// The store is the app's one instance, shared by the tests of this file (a fresh copy of the whole app per
// test costs seconds each). Every test therefore starts from the same place: signed out, the check's cache
// dropped, and one fresh check answered by the server. The last test sets the one flag nothing can clear
// (reloadRequiredByApi: in the app only a page reload does), which is why it is the last.
async function mountOnTheRealStore() {
  build.commit = MINE;
  store.dispatch(logout());
  store.dispatch(appVersionApi.util.resetApiState());
  render(
    <Provider store={store}>
      <AppUpdateBar />
    </Provider>,
  );
  const signIn = (tenantId: string) => store.dispatch(setCredentials({
    token: `token-${tenantId}`, refreshToken: `refresh-${tenantId}`, tenantId, role: "client",
    user: { id: "user-0001", email: "client@example.test" }, remember: false,
  }));
  const checkStatus = () => appVersionApi.endpoints.getLiveVersion.select()(store.getState()).status;
  return { store, signIn, signOut: () => store.dispatch(logout()), checkStatus };
}

async function checksSettled(count: number, checkStatus: () => string) {
  await waitFor(() => {
    expect(versionRequests).toBe(count);
    expect(checkStatus()).toBe("fulfilled");
  });
}

describe("the version check on the app's real store", () => {
  it("checks on window focus (the store has RTK Query's listeners set up)", async () => {
    const { checkStatus } = await mountOnTheRealStore();
    await checksSettled(1, checkStatus);
    expect(screen.queryByText(MESSAGE)).not.toBeInTheDocument();

    liveCommit = NEWER;
    act(() => { window.dispatchEvent(new Event("focus")); });

    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();
    expect(versionRequests).toBe(2);
  });

  it("keeps checking after sign-out, on focus and on the 5-minute poll", async () => {
    vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "setInterval", "clearInterval", "Date"] });
    const { signIn, signOut, checkStatus } = await mountOnTheRealStore();
    const settled = (count: number) => vi.waitFor(() => {
      expect(versionRequests).toBe(count);
      expect(checkStatus()).toBe("fulfilled");
    });
    await settled(1);

    act(() => { signIn("studio-a"); });
    act(() => { signOut(); });
    expect(store.getState().auth.token).toBeNull();
    // The check's cache entry is still there: that is what keeps the poll and the focus refetch alive.
    expect(checkStatus()).toBe("fulfilled");

    act(() => { window.dispatchEvent(new Event("focus")); });
    await settled(2);

    liveCommit = NEWER;
    await act(async () => { await vi.advanceTimersByTimeAsync(FIVE_MINUTES); });
    await settled(3);

    expect(screen.getByText(MESSAGE)).toBeInTheDocument();
  });

  it("keeps checking after a studio switch", async () => {
    const { signIn, checkStatus } = await mountOnTheRealStore();
    await checksSettled(1, checkStatus);

    act(() => { signIn("studio-a"); });
    act(() => { signIn("studio-b"); });
    expect(store.getState().auth.tenantId).toBe("studio-b");
    expect(checkStatus()).toBe("fulfilled");

    liveCommit = NEWER;
    act(() => { window.dispatchEvent(new Event("focus")); });

    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();
  });

  it("a bar already on screen stays through sign-out and a studio switch", async () => {
    liveCommit = NEWER;
    const { signIn, signOut } = await mountOnTheRealStore();
    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();

    act(() => { signIn("studio-a"); });
    act(() => { signIn("studio-b"); });
    expect(screen.getByText(MESSAGE)).toBeInTheDocument();

    act(() => { signOut(); });
    expect(screen.getByText(MESSAGE)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Reload" })).toBeInTheDocument();
  });

  it("sign-out still wipes everything else (the control: only the version slices are carried over)", async () => {
    const { signIn, signOut, checkStatus } = await mountOnTheRealStore();
    await checksSettled(1, checkStatus);
    act(() => { signIn("studio-a"); });
    act(() => { store.dispatch({ type: "ui/setReadOnlyError", payload: "Your studio is in read-only mode." }); });
    await act(async () => {
      await store.dispatch(artistsApi.util.upsertQueryData("getArtists", undefined, []));
    });
    expect(Object.keys(store.getState().artistsApi.queries)).not.toHaveLength(0);

    act(() => { signOut(); });

    const after = store.getState();
    expect(after.auth.token).toBeNull();
    expect(after.auth.tenantId).toBeNull();
    expect(after.ui.readOnlyError).toBeNull();
    expect(Object.keys(after.artistsApi.queries)).toHaveLength(0);
    expect(after.appVersion.liveCommit).toBe(MINE);
  });

  // Last on purpose: see mountOnTheRealStore.
  it("a bar raised by an API answer stays through sign-out too", async () => {
    const { signIn, signOut, checkStatus } = await mountOnTheRealStore();
    await checksSettled(1, checkStatus);
    expect(screen.queryByText(MESSAGE)).not.toBeInTheDocument();

    act(() => { signIn("studio-a"); });
    act(() => { store.dispatch(reloadRequiredByApi()); });
    expect(screen.getByText(MESSAGE)).toBeInTheDocument();

    act(() => { signOut(); });

    expect(screen.getByText(MESSAGE)).toBeInTheDocument();
  });
});
