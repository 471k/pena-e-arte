import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import authReducer from "@/features/auth/authSlice";
import { authApi } from "@/features/auth/authApi";
import { feedbackApi } from "@/features/feedback/feedbackApi";
import { helpApi } from "@/features/help/helpApi";
import { onboardingApi } from "@/features/help/onboardingApi";
import { openHelpArticle, openHelpSearch } from "@/features/help/openHelpArticle";
import * as helpText from "@/features/help/helpContent";
import { loadHelpContent, resetHelpContentForTests } from "@/features/help/loadHelpContent";
import { supportApi } from "../supportApi";
import supportChatReducer from "../supportChatSlice";
import { AssistantHost } from "../components/AssistantHost";
import { closeAssistant } from "../assistantWindow";
import { asSheet } from "./asSheet";
import { act } from "@testing-library/react";
import type { Role } from "@/shared/types/roles";

const server = setupServer(
  http.post("http://localhost/api/v1/help/search-log", () => new HttpResponse(null, { status: 204 })),
  // Tour already completed by default — keeps it out of the way of unrelated assertions.
  http.get("http://localhost/api/v1/onboarding/tour-status", () => HttpResponse.json({ hasCompletedTour: true })),
  http.post("http://localhost/api/v1/onboarding/tour-complete", () => new HttpResponse(null, { status: 204 })),
  http.get("http://localhost/api/v1/auth/my-studios", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/feedback/mine", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/support/requests/new-answers", () => HttpResponse.json({ count: 0 })),
  // The assistant is off here: this file is about the articles and the request. AssistantChat.test.tsx has the chat.
  http.get("http://localhost/api/v1/support/config", () =>
    HttpResponse.json({ assistantEnabled: false, screenshotsEnabled: false, guestRequestsEnabled: false })),
);

beforeAll(async () => {
  server.listen({ onUnhandledFrame: "error" });
  // Loaded beforehand, so no test pays for the first import.
  await Promise.all([import("../components/AssistantWindow"), loadHelpContent()]);
});
afterEach(() => {
  server.resetHandlers();
  act(() => closeAssistant());
});
afterAll(() => server.close());

function makeStore(role: Role) {
  return configureStore({
    reducer: {
      auth: authReducer,
      [helpApi.reducerPath]: helpApi.reducer,
      [onboardingApi.reducerPath]: onboardingApi.reducer,
      [authApi.reducerPath]: authApi.reducer,
      [feedbackApi.reducerPath]: feedbackApi.reducer,
      [supportApi.reducerPath]: supportApi.reducer,
      supportChat: supportChatReducer,
    },
    middleware: (gd) => gd().concat(helpApi.middleware, onboardingApi.middleware, authApi.middleware, feedbackApi.middleware, supportApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "test@test.com" }, token: "fake", tenantId: "t1", role } as any,
    },
  });
}

function Address() {
  const { pathname, search } = useLocation();
  return <p data-testid="address">{pathname + search}</p>;
}

function renderMenu(role: Role = "client" as Role) {
  const store = makeStore(role);
  return render(
    <Provider store={store}>
      <MemoryRouter>
        {/* As OwnerLayout does once GET /artists/me has answered; the owner tour waits for it (other roles ignore it). */}
        <AssistantHost ownerTourFacts={{ hasArtistProfile: true, showsPublishBanner: false, hasJoinInvite: false }} />
        <Address />
      </MemoryRouter>
    </Provider>,
  );
}

describe("the help window (it was HelpMenu until 24 Dec 2026)", () => {
  it("opens at an article when something outside asks (the quick search does, PB4)", async () => {
    renderMenu("owner" as Role);
    expect(screen.queryByRole("heading", { name: /help/i })).not.toBeInTheDocument();

    act(() => openHelpArticle("staff-quick-search"));

    expect(await screen.findByRole("heading", { name: "Find a client, appointment or page with quick search" })).toBeInTheDocument();
  });

  it("asked for an article this role doesn't have, it opens Help's home instead of a blank sheet", async () => {
    renderMenu("client" as Role);

    act(() => openHelpArticle("staff-quick-search"));

    expect(await screen.findByRole("tab", { name: "All articles" })).toBeInTheDocument();
    expect(screen.queryByText("Find a client, appointment or page with quick search")).not.toBeInTheDocument();
  });

  it("opens on a search when something outside asks (the quick search's See all help articles row)", async () => {
    renderMenu("owner" as Role);
    expect(screen.queryByRole("heading", { name: /help/i })).not.toBeInTheDocument();

    act(() => openHelpSearch("quick search"));

    // The text is in Help's own search box, and its results are listed: the article is one of them.
    expect(await screen.findByDisplayValue("quick search")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Find a client, appointment or page with quick search/ })).toBeInTheDocument();
    expect(screen.queryByRole("tab", { name: "All articles" })).not.toBeInTheDocument();
  });

  it("a text handed over by the quick search is searched but never sent to the Help search log", async () => {
    // The staff search is where client names are typed. What is typed into Help itself is still logged.
    const user = userEvent.setup();
    const captured: unknown[] = [];
    server.use(
      http.post("http://localhost/api/v1/help/search-log", async ({ request }) => {
        captured.push(await request.json());
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderMenu("owner" as Role);

    act(() => openHelpSearch("Ana Kola"));
    expect(await screen.findByDisplayValue("Ana Kola")).toBeInTheDocument();
    // Longer than the log's 800 ms debounce.
    await new Promise((r) => setTimeout(r, 1200));
    expect(captured).toEqual([]);

    await user.clear(screen.getByLabelText(/search help/i));
    await user.type(screen.getByLabelText(/search help/i), "deposit");
    await waitFor(() => expect(captured).toHaveLength(1), { timeout: 3000 });
    expect(captured[0]).toMatchObject({ query: "deposit" });
  }, 10000);

  it("a search asked for while an article is open replaces the article", async () => {
    renderMenu("owner" as Role);
    act(() => openHelpArticle("staff-quick-search"));
    await screen.findByRole("heading", { name: "Find a client, appointment or page with quick search" });

    act(() => openHelpSearch("dashboard"));

    expect(await screen.findByDisplayValue("dashboard")).toBeInTheDocument();
    expect(screen.queryByRole("heading", { name: "Find a client, appointment or page with quick search" })).not.toBeInTheDocument();
  });

  it("opens the sheet when the help button is clicked", async () => {
    const user = userEvent.setup();
    renderMenu();

    await user.click(screen.getByRole("button", { name: /open help/i }));

    expect(await screen.findByRole("heading", { name: /help/i })).toBeInTheDocument();
  });

  it("opens the sheet on Shift+? when no input is focused", async () => {
    const user = userEvent.setup();
    renderMenu();

    document.body.focus();
    await user.keyboard("{Shift>}?{/Shift}");

    expect(await screen.findByRole("heading", { name: /help/i })).toBeInTheDocument();
  });

  it("does not open on Shift+? while typing in a text field", async () => {
    const user = userEvent.setup();
    render(
      <Provider store={makeStore("client" as Role)}>
        <MemoryRouter>
          <input aria-label="some other field" />
          <AssistantHost />
        </MemoryRouter>
      </Provider>,
    );

    await user.click(screen.getByLabelText(/some other field/i));
    await user.keyboard("{Shift>}?{/Shift}");

    expect(screen.queryByRole("heading", { name: /^help$/i })).not.toBeInTheDocument();
  });

  it("only shows articles matching the current role", async () => {
    const user = userEvent.setup();
    renderMenu("client" as Role);

    await user.click(screen.getByRole("button", { name: /open help/i }));

    const all = await screen.findByRole("tabpanel", { name: "All articles" });
    expect(within(all).getByText(/book an appointment/i)).toBeInTheDocument();
    expect(screen.queryByText(/manage subscription plans/i)).not.toBeInTheDocument();
  });

  it("shows the all-roles toggle only for admin", async () => {
    const user = userEvent.setup();
    renderMenu("admin" as Role);

    await user.click(screen.getByRole("button", { name: /open help/i }));

    expect(await screen.findByRole("button", { name: /show all roles' guides/i })).toBeInTheDocument();
  });

  it("does not show the all-roles toggle for non-admin roles", async () => {
    const user = userEvent.setup();
    renderMenu("owner" as Role);

    await user.click(screen.getByRole("button", { name: /open help/i }));

    expect(await screen.findByRole("tab", { name: "All articles" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /show all roles' guides/i })).not.toBeInTheDocument();
  });

  it("Go to this page goes there: beside the page the window stays with the steps in view, as a sheet it closes", async () => {
    const user = userEvent.setup();
    for (const isSheet of [false, true]) {
      const media = asSheet(isSheet);
      const { unmount } = renderMenu("client" as Role);

      await user.click(screen.getByRole("button", { name: /open help/i }));
      await user.click(within(await screen.findByRole("tabpanel", { name: "All articles" })).getByText(/book an appointment/i));
      await user.click(screen.getByRole("button", { name: /go to this page/i }));

      expect(screen.getByTestId("address")).toHaveTextContent("/book");
      if (isSheet) expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
      else expect(screen.getByRole("heading", { name: /book an appointment/i })).toBeInTheDocument();
      unmount();
      act(() => closeAssistant());
      media.mockRestore();
    }
  });

  it("narrows results as the user searches", async () => {
    const user = userEvent.setup();
    renderMenu("client" as Role);

    await user.click(screen.getByRole("button", { name: /open help/i }));
    await user.type(await screen.findByLabelText(/search help/i), "body map");

    // "body map" now legitimately matches both the profile article and the booking article
    // (which added a desired-placement body-map picker, 2026-08-31) — narrowing is still
    // exercised by confirming an unrelated article is excluded.
    expect(screen.getByText(/update your profile and body map/i)).toBeInTheDocument();
    expect(screen.queryByText(/leave a review/i)).not.toBeInTheDocument();
  });

  it("logs the search exactly once after the debounce delay for a distinct query", async () => {
    const user = userEvent.setup();
    const captured: unknown[] = [];
    server.use(
      http.post("http://localhost/api/v1/help/search-log", async ({ request }) => {
        captured.push(await request.json());
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderMenu("client" as Role);

    await user.click(screen.getByRole("button", { name: /open help/i }));
    await user.type(await screen.findByLabelText(/search help/i), "password");

    await waitFor(() => expect(captured).toHaveLength(1), { timeout: 3000 });
    expect(captured[0]).toMatchObject({ query: "password" });
  }, 10000);

  it("does not log the same distinct query twice in one open session", async () => {
    const user = userEvent.setup();
    let callCount = 0;
    server.use(
      http.post("http://localhost/api/v1/help/search-log", () => {
        callCount++;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderMenu("client" as Role);

    await user.click(screen.getByRole("button", { name: /open help/i }));
    await user.type(await screen.findByLabelText(/search help/i), "password");
    await waitFor(() => expect(callCount).toBe(1), { timeout: 3000 });

    // Clear and retype the same query — still within the same open session.
    await user.clear(screen.getByLabelText(/search help/i));
    await user.type(screen.getByLabelText(/search help/i), "password");
    await new Promise((r) => setTimeout(r, 1000));

    expect(callCount).toBe(1);
  }, 10000);

  it("'Take the tour again' closes the sheet and relaunches the tour even though it was already completed", async () => {
    // The owner tour's earlier steps (11 of them, as of the owner-services-nav step added
    // alongside the Service Catalog feature, 2026-09-16 — previously 10, before that step
    // existed) target nav elements that this isolated render doesn't include, so the tour
    // auto-skips through them before reaching the last step, "owner-help-button" — the
    // button AssistantHost itself renders, which does resolve. Each skip polls up to
    // MAX_POLL_ATTEMPTS (20) x POLL_INTERVAL_MS (50) = ~1s (OnboardingTour.tsx) before
    // giving up, so 11 steps is a ~11s floor before real overhead (RAF double-buffering,
    // React commit time) on top — timeouts below carry a large margin above that (not just
    // the bare theoretical floor) since the previous 9-step budget (16000/22000) was already
    // observed to fail outright, not just flake, once a 10th step landed — the true per-step
    // cost in this environment runs higher than the nominal best-case poll math suggests.
    const user = userEvent.setup();
    renderMenu("owner" as Role);

    await user.click(screen.getByRole("button", { name: /open help/i }));
    await user.click(await screen.findByRole("button", { name: /take the tour again/i }));

    expect(screen.queryByRole("heading", { name: /^help$/i })).not.toBeInTheDocument();
    expect(await screen.findByRole("dialog", {}, { timeout: 25000 })).toBeInTheDocument();
  }, 32000);

  it("Talk to a person shows the request form when there is no open ticket", async () => {
    const user = userEvent.setup();
    renderMenu("client" as Role);

    await user.click(screen.getByRole("button", { name: /open help/i }));
    await user.click(await screen.findByRole("button", { name: "Talk to a person" }));

    expect(await screen.findByLabelText("What's it about?")).toBeInTheDocument();
  });

  // Platform Terms §16 promises studios in-app support, so the panel must reach the owner too,
  // not only the client the test above uses (checked 26 Nov 2026 for the legal-pages PR).
  it("Talk to a person shows the request form to a studio owner", async () => {
    const user = userEvent.setup();
    renderMenu("owner" as Role);

    await user.click(screen.getByRole("button", { name: /open help/i }));
    await user.click(await screen.findByRole("button", { name: "Talk to a person" }));

    expect(await screen.findByLabelText("What's it about?")).toBeInTheDocument();
  });

  it("Talk to a person shows the ticket thread when an open ticket exists", async () => {
    server.use(
      http.get("http://localhost/api/v1/feedback/mine", () => HttpResponse.json([{
        id: "fb-1", type: "SupportRequest", title: "Need help", body: "Can't find billing.",
        status: "Open", studioName: "Ink Soul", submitterRole: "client",
        createdAt: "2026-07-21T00:00:00.000Z", resolvedAt: null,
      }])),
      http.get("http://localhost/api/v1/feedback/fb-1/messages", () => HttpResponse.json([])),
    );
    const user = userEvent.setup();
    renderMenu("client" as Role);

    await user.click(screen.getByRole("button", { name: /open help/i }));
    await user.click(await screen.findByRole("button", { name: "Talk to a person" }));

    expect(await screen.findByText("Need help")).toBeInTheDocument();
    expect(screen.queryByLabelText("What's it about?")).not.toBeInTheDocument();
  });

  // The email about a reply can arrive after the request was closed: its answer must still be readable (24 Dec 2026).
  it("Talk to a person keeps a closed request readable under the form", async () => {
    server.use(
      http.get("http://localhost/api/v1/feedback/mine", () => HttpResponse.json([{
        id: "1a2b3c4d-0000-0000-0000-000000000000", type: "SupportRequest", title: "Need help", body: "Can't find billing.",
        status: "Resolved", studioName: "Ink Soul", submitterRole: "client",
        createdAt: "2026-07-21T00:00:00.000Z", resolvedAt: "2026-07-22T00:00:00.000Z",
      }])),
      http.get("http://localhost/api/v1/feedback/1a2b3c4d-0000-0000-0000-000000000000/messages", () => HttpResponse.json([{
        id: "m1", feedbackReportId: "1a2b3c4d-0000-0000-0000-000000000000", authorUserId: "a1", authorRole: "admin",
        body: "It is under Settings.", createdAt: "2026-07-22T00:00:00.000Z",
      }])),
    );
    const user = userEvent.setup();
    renderMenu("client" as Role);
    await user.click(screen.getByRole("button", { name: /open help/i }));
    await user.click(await screen.findByRole("button", { name: "Talk to a person" }));

    expect(await screen.findByLabelText("What's it about?")).toBeInTheDocument();
    const earlier = await screen.findByRole("button", { name: /need help SR-1A2B3C4D/i });
    expect(earlier).toHaveAttribute("aria-expanded", "false");
    await user.click(earlier);

    expect(earlier).toHaveAttribute("aria-expanded", "true");
    expect(await screen.findByText("It is under Settings.")).toBeInTheDocument();
    expect(screen.getByPlaceholderText(/type a reply/i)).toBeInTheDocument();
  });
});

// HELP-TEXT-ON-DEMAND (21 Dec 2026): the articles and FAQ load the first time Help opens. Each test here holds that
// load open, so what shows before the text arrives can be seen.
describe("the help window: the Help text, loaded on demand", () => {
  let loads = 0;
  let release: () => void = () => undefined;
  let fail: () => void = () => undefined;

  beforeEach(() => {
    loads = 0;
    // A browser keeps a failed module failed: every later try fails too.
    let hasFailed = false;
    const failure = () => new TypeError("Failed to fetch dynamically imported module");
    resetHelpContentForTests(() => {
      loads += 1;
      return hasFailed ? Promise.reject(failure()) : new Promise((resolve, reject) => {
        release = () => resolve(helpText);
        fail = () => { hasFailed = true; reject(failure()); };
      });
    });
  });
  afterEach(() => resetHelpContentForTests());

  it("nothing is fetched until Help opens; then Loading help…, then the guides", async () => {
    renderMenu("client" as Role);
    expect(loads).toBe(0);

    await userEvent.click(screen.getByRole("button", { name: "Open help" }));

    expect(await screen.findByRole("status")).toHaveTextContent("Loading help…");
    expect(loads).toBe(1);
    act(() => release());
    expect(await screen.findByRole("tab", { name: "All articles" })).toBeInTheDocument();
    expect(screen.queryByText("Loading help…")).toBeNull();
  });

  it("an article asked for from outside shows Loading help…, then the article", async () => {
    renderMenu("owner" as Role);

    act(() => openHelpArticle("staff-quick-search"));

    expect(await screen.findByText("Loading help…")).toBeInTheDocument();
    act(() => release());
    expect(await screen.findByRole("heading", { name: "Find a client, appointment or page with quick search" })).toBeInTheDocument();
  });

  it("a failed load says a new version is out and offers a reload", async () => {
    renderMenu("client" as Role);
    await userEvent.click(screen.getByRole("button", { name: "Open help" }));
    await waitFor(() => expect(loads).toBe(1));
    act(() => fail());

    expect(await screen.findByRole("alert")).toHaveTextContent("A new version of TattooOS is out.");
    expect(screen.getByRole("button", { name: "Reload" })).toBeInTheDocument();
    expect(screen.queryByRole("tab", { name: "All articles" })).toBeNull();
  });

  it("offline, the failure says so", async () => {
    const online = Object.getOwnPropertyDescriptor(window.navigator, "onLine");
    Object.defineProperty(window.navigator, "onLine", { configurable: true, get: () => false });
    try {
      renderMenu("client" as Role);
      await userEvent.click(screen.getByRole("button", { name: "Open help" }));
      await waitFor(() => expect(loads).toBe(1));
      act(() => fail());

      expect(await screen.findByRole("alert")).toHaveTextContent("Looks like you're offline. I'll be here when you're back.");
    } finally {
      if (online) Object.defineProperty(window.navigator, "onLine", online);
      else delete (window.navigator as { onLine?: boolean }).onLine;
    }
  });

  it("a search asked for while the text loads is answered once it arrives", async () => {
    renderMenu("owner" as Role);
    act(() => openHelpSearch("quick search"));
    expect(await screen.findByText("Loading help…")).toBeInTheDocument();

    act(() => release());

    expect(await screen.findByText("Find a client, appointment or page with quick search")).toBeInTheDocument();
  });
});
