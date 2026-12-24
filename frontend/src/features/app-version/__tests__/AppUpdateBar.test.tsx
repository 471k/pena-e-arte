import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { act, cleanup, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { combineReducers, configureStore } from "@reduxjs/toolkit";
import { setupListeners } from "@reduxjs/toolkit/query";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer, { setCredentials } from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { baseQuery } from "@/shared/api/baseQuery";
import { AppUpdateBar } from "../components/AppUpdateBar";
import { appVersionApi, VERSION_POLL_MS } from "../appVersionApi";
import appVersionReducer from "../appVersionSlice";
import { buildCommit } from "../buildCommit";
import { buildId } from "../buildId";

// The commit "baked into the bundle". Tests have none (the plugin writes ""), so each test says which build
// it stands in for. "" is local dev.
vi.mock("../buildCommit", () => ({ buildCommit: vi.fn(() => "") }));
// REL2: the build id baked in. "" (the default here) is a bundle from before REL2: the tab compares commits.
vi.mock("../buildId", () => ({ buildId: vi.fn(() => "") }));

const MINE = "82031d19c0ffee0123456789abcdef0123456789";
const NEWER = "9748d5ac00000000111111112222222233333333";
const MESSAGE = "TattooOS has been updated. Reload to get the latest version.";
const VERSION_URL = "http://localhost/version.json";

// What the server answers for /version.json, changed per test (and mid-test, for a deploy).
let answer: () => Response = () => HttpResponse.json({ commit: MINE });
let versionRequests: Request[] = [];

const server = setupServer(
  http.get(VERSION_URL, ({ request }) => {
    versionRequests.push(request);
    return answer();
  }),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterAll(() => server.close());

let stopListening: (() => void) | undefined;
afterEach(() => {
  cleanup();
  stopListening?.();
  stopListening = undefined;
  server.resetHandlers();
  versionRequests = [];
  answer = () => HttpResponse.json({ commit: MINE });
  vi.useRealTimers();
  vi.unstubAllGlobals();
  vi.mocked(buildCommit).mockReturnValue("");
  vi.mocked(buildId).mockReturnValue("");
  setVisibility("visible");
  localStorage.clear();
  sessionStorage.clear();
});

function makeStore() {
  const store = configureStore({
    reducer: combineReducers({
      auth:       authReducer,
      ui:         uiReducer,
      appVersion: appVersionReducer,
      [appVersionApi.reducerPath]: appVersionApi.reducer,
    }),
    middleware: (getDefault) => getDefault().concat(appVersionApi.middleware),
  });
  // As app/store.ts does: without it refetchOnFocus / refetchOnReconnect / skipPollingIfUnfocused do nothing.
  stopListening = setupListeners(store.dispatch);
  return store;
}

type TestStore = ReturnType<typeof makeStore>;

function renderBar(build: string): TestStore {
  vi.mocked(buildCommit).mockReturnValue(build);
  const store = makeStore();
  render(
    <Provider store={store}>
      <AppUpdateBar />
    </Provider>,
  );
  return store;
}

const checkStatus = (store: TestStore) => appVersionApi.endpoints.getLiveVersion.select()(store.getState()).status;

/** Waits until `count` checks have been sent AND the last one has settled, so "no bar" is asserted after the
 *  answer was handled, not before it arrived. */
async function checksSettled(store: TestStore, count: number, status: "fulfilled" | "rejected" = "fulfilled") {
  await waitFor(() => {
    expect(versionRequests).toHaveLength(count);
    expect(checkStatus(store)).toBe(status);
  });
}

function setVisibility(state: "visible" | "hidden") {
  Object.defineProperty(document, "visibilityState", { configurable: true, get: () => state });
}

function expectNoBar() {
  expect(screen.queryByText(MESSAGE)).not.toBeInTheDocument();
  expect(screen.queryByRole("button", { name: "Reload" })).not.toBeInTheDocument();
  // With a commit baked in the empty status region is there; without one there is none (see the no-commit test).
  for (const status of screen.queryAllByRole("status")) expect(status).toBeEmptyDOMElement();
}

// Fake only the clock the poll runs on. Promises, microtasks and the network mock stay real.
function useFakeClock() {
  vi.useFakeTimers({ toFake: ["setTimeout", "clearTimeout", "setInterval", "clearInterval", "Date"] });
}

/** Lets the mocked network answer while the clock is faked (vi.waitFor steps the fake clock between tries). */
async function checksSettledOnFakeClock(store: TestStore, count: number) {
  await vi.waitFor(() => {
    expect(versionRequests).toHaveLength(count);
    expect(checkStatus(store)).toBe("fulfilled");
  });
}

describe("AppUpdateBar — the version check", () => {
  it("shows nothing when the server names the commit this tab was built from", async () => {
    const store = renderBar(MINE);

    await checksSettled(store, 1);

    expectNoBar();
  });

  it("shows the bar, with the exact sentence and a Reload button, when the server names another commit", async () => {
    answer = () => HttpResponse.json({ commit: NEWER });
    renderBar(MINE);

    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Reload" })).toBeInTheDocument();
  });

  it("asks the app's own origin for /version.json, with no credentials of the session and no cached copy", async () => {
    vi.mocked(buildCommit).mockReturnValue(MINE);
    const store = makeStore();
    // A signed-in tab: the shared base query would send both headers. This check must send neither.
    store.dispatch(setCredentials({
      token: "access-token", refreshToken: "refresh-token", tenantId: "studio-0001", role: "owner",
      user: { id: "user-0001", email: "owner@example.test" }, remember: false,
    }));
    expect(store.getState().auth.token).toBe("access-token");
    expect(store.getState().auth.tenantId).toBe("studio-0001");
    const sent = vi.spyOn(globalThis, "fetch");
    render(<Provider store={store}><AppUpdateBar /></Provider>);

    await checksSettled(store, 1);

    const request = versionRequests[0];
    expect(new URL(request.url).pathname).toBe("/version.json");
    expect(request.method).toBe("GET");
    expect(request.headers.get("Authorization")).toBeNull();
    expect(request.headers.get("X-Tenant-Id")).toBeNull();
    // Read from what the app sent: the request msw hands to a handler doesn't carry the cache mode.
    expect(new Request(...sent.mock.calls[0]).cache).toBe("no-store");
    sent.mockRestore();
  });

  it("does not check at all, and shows nothing, when no commit is baked in (local dev)", async () => {
    answer = () => HttpResponse.json({ commit: NEWER });
    useFakeClock();
    const store = renderBar("");

    // Well past two polling intervals, and a window focus on top.
    await act(async () => { await vi.advanceTimersByTimeAsync(VERSION_POLL_MS * 2 + 1000); });
    act(() => { window.dispatchEvent(new Event("focus")); });
    await act(async () => { await vi.advanceTimersByTimeAsync(1000); });

    expect(versionRequests).toHaveLength(0);
    expect(checkStatus(store)).toBe("uninitialized");
    expectNoBar();
    // Not even the empty status region: a page in such a build has no extra role="status" (e2e page-wide queries).
    expect(screen.queryByRole("status")).not.toBeInTheDocument();
  });

  it("shows nothing when the answer is the app shell instead of a version file (200, HTML)", async () => {
    answer = () => new HttpResponse('<!doctype html><html><body><div id="root"></div></body></html>', {
      status: 200, headers: { "Content-Type": "text/html" },
    });
    const store = renderBar(MINE);

    await checksSettled(store, 1);

    expect(store.getState().appVersion.liveCommit).toBeNull();
    expectNoBar();
  });

  it("shows nothing when the file is missing (404)", async () => {
    answer = () => new HttpResponse("<html><body>404 Not Found</body></html>", { status: 404 });
    const store = renderBar(MINE);

    await checksSettled(store, 1, "rejected");

    expectNoBar();
  });

  it("shows nothing when the check fails (offline, server error), and neither signs out nor raises a banner", async () => {
    answer = () => HttpResponse.error();
    const store = renderBar(MINE);
    await checksSettled(store, 1, "rejected");
    expectNoBar();

    cleanup();
    versionRequests = [];
    // 401 on a static file must not be read as "the session ended": this check is outside the session logic.
    answer = () => HttpResponse.json({ message: "Unauthorized" }, { status: 401 });
    const second = renderBar(MINE);
    await checksSettled(second, 1, "rejected");

    expectNoBar();
    expect(second.getState().ui.sessionExpired).toBe(false);
    expect(second.getState().ui.readOnlyError).toBeNull();
  });
});

describe("AppUpdateBar — when it checks", () => {
  it("checks again after 5 minutes, and shows the bar once a newer version is live", async () => {
    useFakeClock();
    const store = renderBar(MINE);
    await checksSettledOnFakeClock(store, 1);
    expectNoBar();

    // A deploy.
    answer = () => HttpResponse.json({ commit: NEWER });
    await act(async () => { await vi.advanceTimersByTimeAsync(VERSION_POLL_MS - 5000); });
    expect(versionRequests).toHaveLength(1);

    await act(async () => { await vi.advanceTimersByTimeAsync(5000); });
    await checksSettledOnFakeClock(store, 2);

    expect(screen.getByText(MESSAGE)).toBeInTheDocument();
    expect(VERSION_POLL_MS).toBe(300_000);
  });

  it("checks again when the window regains focus", async () => {
    const store = renderBar(MINE);
    await checksSettled(store, 1);
    expectNoBar();

    answer = () => HttpResponse.json({ commit: NEWER });
    act(() => { window.dispatchEvent(new Event("focus")); });

    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();
    expect(versionRequests).toHaveLength(2);
  });

  it("checks again when the network comes back", async () => {
    const store = renderBar(MINE);
    await checksSettled(store, 1);

    answer = () => HttpResponse.json({ commit: NEWER });
    act(() => { window.dispatchEvent(new Event("online")); });

    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();
    expect(versionRequests).toHaveLength(2);
  });

  it("does not poll while the tab is hidden, and checks as soon as it is shown again", async () => {
    useFakeClock();
    const store = renderBar(MINE);
    await checksSettledOnFakeClock(store, 1);

    setVisibility("hidden");
    act(() => { document.dispatchEvent(new Event("visibilitychange", { bubbles: true })); });
    answer = () => HttpResponse.json({ commit: NEWER });
    await act(async () => { await vi.advanceTimersByTimeAsync(VERSION_POLL_MS * 3); });
    expect(versionRequests).toHaveLength(1);
    expectNoBar();

    setVisibility("visible");
    act(() => { document.dispatchEvent(new Event("visibilitychange", { bubbles: true })); });
    await checksSettledOnFakeClock(store, 2);

    expect(screen.getByText(MESSAGE)).toBeInTheDocument();
  });
});

describe("AppUpdateBar — once it is shown", () => {
  it("Reload reloads the page, and nothing reloads it before that", async () => {
    answer = () => HttpResponse.json({ commit: NEWER });
    const reload = vi.fn();
    // jsdom's own location.reload cannot be replaced, so the whole object is stood in for (the fields a
    // relative fetch needs are kept).
    const real = window.location;
    vi.stubGlobal("location", {
      href: real.href, origin: real.origin, protocol: real.protocol, host: real.host, hostname: real.hostname,
      port: real.port, pathname: real.pathname, search: real.search, hash: real.hash, reload,
    });
    const store = renderBar(MINE);

    const button = await screen.findByRole("button", { name: "Reload" });
    // The update was found, the bar is up, a second check came back: still no reload.
    act(() => { window.dispatchEvent(new Event("focus")); });
    await checksSettled(store, 2);
    expect(reload).not.toHaveBeenCalled();

    await userEvent.setup().click(button);

    expect(reload).toHaveBeenCalledTimes(1);
    expect(reload).toHaveBeenCalledWith();
  });

  it("never reloads by itself: not when the update is found, not on later checks, not as time passes", async () => {
    const reload = vi.fn();
    const real = window.location;
    vi.stubGlobal("location", {
      href: real.href, origin: real.origin, protocol: real.protocol, host: real.host, hostname: real.hostname,
      port: real.port, pathname: real.pathname, search: real.search, hash: real.hash, reload,
    });
    answer = () => HttpResponse.json({ commit: NEWER });
    useFakeClock();
    const store = renderBar(MINE);
    await checksSettledOnFakeClock(store, 1);
    expect(screen.getByText(MESSAGE)).toBeInTheDocument();

    // An hour with the bar on screen: twelve more checks.
    for (let poll = 2; poll <= 13; poll++) {
      await act(async () => { await vi.advanceTimersByTimeAsync(VERSION_POLL_MS); });
      await checksSettledOnFakeClock(store, poll);
    }

    expect(reload).not.toHaveBeenCalled();
    expect(screen.getByText(MESSAGE)).toBeInTheDocument();
  });

  it("the Reload button is a real button, reachable and operable with the keyboard", async () => {
    answer = () => HttpResponse.json({ commit: NEWER });
    const reload = vi.fn();
    const real = window.location;
    vi.stubGlobal("location", {
      href: real.href, origin: real.origin, protocol: real.protocol, host: real.host, hostname: real.hostname,
      port: real.port, pathname: real.pathname, search: real.search, hash: real.hash, reload,
    });
    renderBar(MINE);
    const button = await screen.findByRole("button", { name: "Reload" });
    const user = userEvent.setup();

    await user.tab();
    expect(button).toHaveFocus();
    expect(button.tagName).toBe("BUTTON");
    expect(button).toHaveAttribute("type", "button");
    await user.keyboard("{Enter}");

    expect(reload).toHaveBeenCalledTimes(1);
  });

  it("stays when a later check fails or cannot be read", async () => {
    answer = () => HttpResponse.json({ commit: NEWER });
    const store = renderBar(MINE);
    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();

    answer = () => HttpResponse.error();
    act(() => { window.dispatchEvent(new Event("focus")); });
    await checksSettled(store, 2, "rejected");
    expect(screen.getByText(MESSAGE)).toBeInTheDocument();

    answer = () => new HttpResponse("<!doctype html><html></html>", { status: 200 });
    act(() => { window.dispatchEvent(new Event("focus")); });
    await checksSettled(store, 3);
    expect(screen.getByText(MESSAGE)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Reload" })).toBeInTheDocument();
  });

  it("goes away without a reload only if the server names this tab's own commit again (a rollback, or a rollout still in progress)", async () => {
    answer = () => HttpResponse.json({ commit: NEWER });
    const store = renderBar(MINE);
    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();

    answer = () => HttpResponse.json({ commit: MINE });
    act(() => { window.dispatchEvent(new Event("focus")); });
    await checksSettled(store, 2);

    expectNoBar();
  });
});

// REL2 (9 Dec 2026): the tab compares build ids, a hash of the built frontend files, so a deploy that changed
// only the API or the docs (same files, new commit) does not ask open tabs to reload.
describe("AppUpdateBar — build ids (REL2)", () => {
  const MY_BUILD = "0123456789abcdef";
  const NEW_BUILD = "fedcba9876543210";

  function renderBuild(build: string) {
    vi.mocked(buildId).mockReturnValue(build);
    return renderBar(MINE);
  }

  it("same build, another commit (an API-only or docs-only deploy): no bar", async () => {
    answer = () => HttpResponse.json({ commit: NEWER, build: MY_BUILD });
    const store = renderBuild(MY_BUILD);

    await checksSettled(store, 1);

    expectNoBar();
  });

  it("another build: the bar", async () => {
    answer = () => HttpResponse.json({ commit: NEWER, build: NEW_BUILD });
    renderBuild(MY_BUILD);

    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Reload" })).toBeInTheDocument();
  });

  it("another build under the same commit (a rebuilt image): the bar, the build decides", async () => {
    answer = () => HttpResponse.json({ commit: MINE, build: NEW_BUILD });
    renderBuild(MY_BUILD);

    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();
  });

  it("a version file with no build field (from before REL2): the commits decide", async () => {
    answer = () => HttpResponse.json({ commit: NEWER });
    const store = renderBuild(MY_BUILD);
    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();

    // The same commit again, still without a build: no bar.
    answer = () => HttpResponse.json({ commit: MINE });
    act(() => { window.dispatchEvent(new Event("focus")); });
    await checksSettled(store, 2);
    expectNoBar();
  });

  it("a bundle with no build id (from before REL2) reading a new file: the commits decide", async () => {
    answer = () => HttpResponse.json({ commit: NEWER, build: MY_BUILD });
    renderBuild("");

    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();
  });

  it("a build field that is not a build id counts as none: the commits decide", async () => {
    answer = () => HttpResponse.json({ commit: MINE, build: "<html>" });
    const store = renderBuild(MY_BUILD);

    await checksSettled(store, 1);

    expectNoBar();
  });

  it("goes away without a reload when a later answer names this tab's build again (a rollback, or a rollout in progress)", async () => {
    answer = () => HttpResponse.json({ commit: NEWER, build: NEW_BUILD });
    const store = renderBuild(MY_BUILD);
    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();

    // A later answer names this tab's build again: the stale build of the earlier answer is not kept.
    answer = () => HttpResponse.json({ commit: NEWER, build: MY_BUILD });
    act(() => { window.dispatchEvent(new Event("focus")); });
    await checksSettled(store, 2);
    expectNoBar();
  });
});

describe("AppUpdateBar — for a screen reader", () => {
  it("the sentence is a polite status that exists before the update is found, so it is read once", async () => {
    const store = renderBar(MINE);
    // Mounted and empty from the start: a live region that appears together with its text is often not read.
    const status = screen.getByRole("status");
    expect(status).toBeEmptyDOMElement();
    expect(status).toHaveAttribute("aria-live", "polite");
    expect(status).toHaveAttribute("aria-atomic", "true");
    await checksSettled(store, 1);

    answer = () => HttpResponse.json({ commit: NEWER });
    act(() => { window.dispatchEvent(new Event("focus")); });
    await screen.findByText(MESSAGE);

    // The same element, now with the sentence and nothing else; there is one status region, not two.
    expect(screen.getAllByRole("status")).toEqual([status]);
    expect(status).toHaveTextContent(MESSAGE, { normalizeWhitespace: false });
    // The button is beside the region, not in it, so "Reload" is not read out as part of the sentence.
    expect(within(status).queryByRole("button")).not.toBeInTheDocument();

    // Later checks that say the same do not touch the region, so nothing is read again.
    const textNode = status.firstChild;
    act(() => { window.dispatchEvent(new Event("focus")); });
    await checksSettled(store, 3);
    expect(status.firstChild).toBe(textNode);
    expect(status.childNodes).toHaveLength(1);
  });
});

describe("AppUpdateBar — an API answer that asks for a reload", () => {
  const PRESIGN_URL = "http://localhost/api/v1/files/presign";

  function fakeApi(store: TestStore) {
    return {
      signal: new AbortController().signal, abort: () => {}, dispatch: store.dispatch, getState: store.getState,
      extra: undefined, endpoint: "presignUpload", type: "mutation" as const, forced: false,
    };
  }

  it("shows the same bar when the API refuses an old tab's request with CLIENT_RELOAD_REQUIRED", async () => {
    server.use(http.post(PRESIGN_URL, () => HttpResponse.json(
      { status: 422, message: "Please reload this page, then choose the file again.", code: "CLIENT_RELOAD_REQUIRED" },
      { status: 422 },
    )));
    // No commit baked in: this path does not depend on the version check.
    const store = renderBar("");
    expectNoBar();

    let result: Awaited<ReturnType<typeof baseQuery>> | undefined;
    await act(async () => {
      result = await baseQuery({ url: "files/presign", method: "POST", body: { contentType: "image/png" } }, fakeApi(store), {});
    });

    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Reload" })).toBeInTheDocument();
    // The sentence is still in a polite status region, which here comes with the bar.
    expect(screen.getByRole("status")).toHaveTextContent(MESSAGE);
    // The caller still gets the API's own answer, to show its sentence beside the upload.
    expect(result?.error).toMatchObject({
      status: 422, data: { message: "Please reload this page, then choose the file again." },
    });
    expect(versionRequests).toHaveLength(0);
  });

  it("does not show it for any other refused request, even one whose sentence says 'reload'", async () => {
    server.use(http.post(PRESIGN_URL, () => HttpResponse.json(
      { status: 422, message: "Please reload this page, then choose the file again." },
      { status: 422 },
    )));
    const store = renderBar("");

    await act(async () => {
      await baseQuery({ url: "files/presign", method: "POST", body: { contentType: "image/png" } }, fakeApi(store), {});
    });

    expect(store.getState().appVersion.reloadRequiredByApi).toBe(false);
    expectNoBar();
  });

  it("stays whatever the version check says afterwards: only a reload gets this tab a newer app", async () => {
    server.use(http.post(PRESIGN_URL, () => HttpResponse.json(
      { status: 422, message: "Please reload this page, then choose the file again.", code: "CLIENT_RELOAD_REQUIRED" },
      { status: 422 },
    )));
    const store = renderBar(MINE);
    await checksSettled(store, 1);
    expectNoBar();

    await act(async () => {
      await baseQuery({ url: "files/presign", method: "POST", body: { contentType: "image/png" } }, fakeApi(store), {});
    });
    expect(await screen.findByText(MESSAGE)).toBeInTheDocument();

    act(() => { window.dispatchEvent(new Event("focus")); });
    await checksSettled(store, 2);

    expect(screen.getByText(MESSAGE)).toBeInTheDocument();
  });
});
