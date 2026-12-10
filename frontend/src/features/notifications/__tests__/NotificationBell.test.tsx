import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import notificationsReducer from "@/features/notifications/notificationsSlice";
import { notificationsApi } from "@/features/notifications/notificationsApi";
import { NotificationBell } from "@/features/notifications/components/NotificationBell";
import type { NotificationLogResponse } from "@/features/notifications/notification.types";

// ── Seed data ──────────────────────────────────────────────────────────────────

const LOGS: NotificationLogResponse[] = Array.from({ length: 7 }, (_, i) => ({
  id:            `log-${i}`,
  recipientId:   "11111111-2222-3333-4444-555555555555",
  recipientName: "Ana Silva",
  channel:       i % 2 === 0 ? "Email" : "Sms",
  subject:       i % 2 === 0 ? `Subject ${i}` : null,
  body:          `Body ${i}`,
  sentAt:        `2026-06-${String(10 - i).padStart(2, "0")}T10:00:00Z`,
  isSuccess:     true,
  createdAt:     `2026-06-${String(10 - i).padStart(2, "0")}T10:00:00Z`,
}));

// ── MSW server ─────────────────────────────────────────────────────────────────

const UNREAD_URL = "http://localhost/api/v1/notifications/unread-count";
const SEEN_URL   = "http://localhost/api/v1/notifications/seen";

const server = setupServer(
  http.get("http://localhost/api/v1/notifications", () => HttpResponse.json(LOGS)),
  http.get(UNREAD_URL, () => HttpResponse.json({ count: 0 })),
  http.post(SEEN_URL, () => new HttpResponse(null, { status: 204 })),
);

/** The server's unread count for this test (RT3: the badge shows the server's number). */
function serverUnreadCount(count: number) {
  server.use(http.get(UNREAD_URL, () => HttpResponse.json({ count })));
}

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore(impersonation: unknown = null) {
  return configureStore({
    reducer: {
      auth:                            authReducer,
      notifications:                   notificationsReducer,
      [notificationsApi.reducerPath]:  notificationsApi.reducer,
    },
    middleware: (gd) => gd().concat(notificationsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "owner@test.com" }, token: "fake-token", tenantId: "s-001", role: "owner", pendingReferralCode: null, impersonation } as any,
    },
  });
}

function renderBell(store = makeStore()) {
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/dashboard"]}>
        <Routes>
          <Route path="/dashboard" element={<NotificationBell />} />
          <Route path="/notifications" element={<div data-testid="notifications-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("NotificationBell", () => {
  it("does not show a badge when the server's unread count is 0", async () => {
    let asked = false;
    server.use(http.get(UNREAD_URL, () => { asked = true; return HttpResponse.json({ count: 0 }); }));
    renderBell();
    await waitFor(() => expect(asked).toBe(true));
    expect(screen.queryByText(/^[0-9]+\+?$/)).not.toBeInTheDocument();
  });

  it("shows the server's unread count as the badge", async () => {
    serverUnreadCount(3);
    renderBell();
    expect(await screen.findByText("3")).toBeInTheDocument();
  });

  it("caps the badge display at '9+' for large counts", async () => {
    serverUnreadCount(42);
    renderBell();
    expect(await screen.findByText("9+")).toBeInTheDocument();
  });

  it("uses a plain accessible name when there are no unread notifications", () => {
    renderBell();
    expect(screen.getByRole("button", { name: "View notifications" })).toBeInTheDocument();
  });

  it("includes the unread count in the accessible name, not just the visual badge", async () => {
    serverUnreadCount(4);
    renderBell();
    // The visual badge text alone isn't enough — a screen reader only hears the
    // accessible name (aria-label), so the count must be embedded in it too.
    expect(await screen.findByRole("button", { name: "View notifications, 4 unread" })).toBeInTheDocument();
  });

  it("a realtime push makes the badge read the server again (it does not count pushes)", async () => {
    serverUnreadCount(1);
    const store = renderBell();
    expect(await screen.findByText("1")).toBeInTheDocument();

    serverUnreadCount(2);
    store.dispatch(notificationsApi.util.invalidateTags(["NotificationUnreadCount"]));

    expect(await screen.findByText("2")).toBeInTheDocument();
  });

  it("accessible name is distinct from a page's own literal 'Notifications' link", () => {
    renderBell();
    expect(screen.queryByRole("button", { name: "Notifications" })).not.toBeInTheDocument();
  });

  it("does not fetch notifications until the panel is opened", () => {
    let called = false;
    server.use(
      http.get("http://localhost/api/v1/notifications", () => {
        called = true;
        return HttpResponse.json(LOGS);
      }),
    );
    renderBell();
    expect(called).toBe(false);
  });

  it("panel is closed by default", () => {
    renderBell();
    expect(screen.queryByText("View all")).not.toBeInTheDocument();
  });

  it("clicking the bell opens the panel and fetches notifications", async () => {
    const user = userEvent.setup();
    renderBell();
    await user.click(screen.getByRole("button", { name: /notifications/i }));
    expect(await screen.findByText("View all")).toBeInTheDocument();
  });

  it("below sm the open panel is pinned inside the header's edges, not to the bell (it ran 416px off a 320px phone)", async () => {
    // Where it lands is real layout and is checked in e2e/mobile-header.spec.ts; here: the classes that put it there.
    const user = userEvent.setup();
    renderBell();
    const bell = screen.getByRole("button", { name: /notifications/i });
    await user.click(bell);
    await screen.findByText("View all");
    const panel = bell.parentElement!.querySelector(":scope > div")!;
    for (const cls of ["max-sm:fixed", "max-sm:top-auto", "max-sm:left-[16px]", "max-sm:right-[16px]", "max-sm:ml-auto", "max-sm:w-auto", "max-sm:max-w-80"]) {
      expect(panel).toHaveClass(cls);
    }
    // From sm up it is unchanged: anchored to the bell's right edge.
    expect(panel).toHaveClass("absolute", "right-0", "w-80");
  });

  it("shows at most 5 recent notifications even when more exist", async () => {
    const user = userEvent.setup();
    renderBell();
    await user.click(screen.getByRole("button", { name: /notifications/i }));
    // "View all" renders immediately regardless of fetch state, so it isn't a reliable
    // signal that the notification list has loaded — wait on the actual data instead,
    // otherwise this assertion can race ahead of the mocked fetch under load.
    expect(await screen.findAllByText(/^Body \d$/)).toHaveLength(5);
  });

  it("opening the panel tells the server the notifications were seen and clears the badge", async () => {
    let seen = 0;
    serverUnreadCount(4);
    server.use(http.post(SEEN_URL, () => {
      seen += 1;
      serverUnreadCount(0);
      return new HttpResponse(null, { status: 204 });
    }));
    const user = userEvent.setup();
    renderBell();

    expect(await screen.findByText("4")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /notifications/i }));

    await waitFor(() => expect(seen).toBe(1));
    await waitFor(() => expect(screen.queryByText("4")).not.toBeInTheDocument());
  });

  it("does not mark the notifications seen while support staff impersonate the studio", async () => {
    let seen = 0;
    server.use(http.post(SEEN_URL, () => { seen += 1; return new HttpResponse(null, { status: 204 }); }));
    const user = userEvent.setup();
    renderBell(makeStore({ studioId: "s-001", sessionId: "imp-1" }));

    await user.click(screen.getByRole("button", { name: /notifications/i }));
    await screen.findByText("View all");

    expect(seen).toBe(0);
  });

  it("clicking the bell again closes the panel", async () => {
    const user = userEvent.setup();
    renderBell();
    const button = screen.getByRole("button", { name: /notifications/i });

    await user.click(button);
    await screen.findByText("View all");

    await user.click(button);
    expect(screen.queryByText("View all")).not.toBeInTheDocument();
  });

  it("clicking outside the panel closes it", async () => {
    const user = userEvent.setup();
    render(
      <Provider store={makeStore()}>
        <MemoryRouter initialEntries={["/dashboard"]}>
          <div>
            <button>Outside</button>
            <Routes>
              <Route path="/dashboard" element={<NotificationBell />} />
            </Routes>
          </div>
        </MemoryRouter>
      </Provider>,
    );

    await user.click(screen.getByRole("button", { name: /notifications/i }));
    await screen.findByText("View all");

    await user.click(screen.getByRole("button", { name: "Outside" }));
    expect(screen.queryByText("View all")).not.toBeInTheDocument();
  });

  it("shows an empty state when there are no notifications", async () => {
    server.use(
      http.get("http://localhost/api/v1/notifications", () => HttpResponse.json([])),
    );
    const user = userEvent.setup();
    renderBell();
    await user.click(screen.getByRole("button", { name: /notifications/i }));
    expect(await screen.findByText("No notifications yet.")).toBeInTheDocument();
  });

  it("shows an error state when the fetch fails", async () => {
    server.use(
      http.get("http://localhost/api/v1/notifications", () =>
        HttpResponse.json({ message: "error" }, { status: 500 }),
      ),
    );
    const user = userEvent.setup();
    renderBell();
    await user.click(screen.getByRole("button", { name: /notifications/i }));
    expect(await screen.findByText("Failed to load notifications.")).toBeInTheDocument();
  });

  it("'View all' link navigates to the full notification log and closes the panel", async () => {
    const user = userEvent.setup();
    renderBell();
    await user.click(screen.getByRole("button", { name: /notifications/i }));
    await user.click(await screen.findByText("View all"));

    expect(screen.getByTestId("notifications-page")).toBeInTheDocument();
  });

  it("clicking a notification item in the panel opens the detail modal", async () => {
    const user = userEvent.setup();
    renderBell();
    await user.click(screen.getByRole("button", { name: /notifications/i }));
    // LOGS[0] is Email, has subject "Subject 0" — wait for data to load
    const itemBtn = await screen.findByRole("button", { name: /view notification.*subject 0/i });
    await user.click(itemBtn);
    const dialog = await screen.findByRole("dialog");
    expect(within(dialog).getByText("Subject 0")).toBeInTheDocument();
  });

  it("bell panel notification preview strips HTML from email body", async () => {
    server.use(
      http.get("http://localhost/api/v1/notifications", () =>
        HttpResponse.json([{
          id:            "html-log",
          recipientId:   "11111111-2222-3333-4444-555555555555",
          recipientName: "Ana Silva",
          channel:       "Email",
          subject:       "HTML Email Subject",
          body:          "<p>Hello <strong>world</strong></p>",
          sentAt:        "2026-06-10T10:00:00Z",
          isSuccess:     true,
          createdAt:     "2026-06-10T10:00:00Z",
        }]),
      ),
    );
    const user = userEvent.setup();
    renderBell();
    await user.click(screen.getByRole("button", { name: /notifications/i }));
    await screen.findByText("HTML Email Subject");
    expect(screen.getByText("Hello world")).toBeInTheDocument();
    expect(screen.queryByText(/<p>/)).not.toBeInTheDocument();
  });

  it("notification dropdown has z-[1100] class to render above Leaflet controls", async () => {
    const user = userEvent.setup();
    renderBell();
    await user.click(screen.getByRole("button", { name: /notifications/i }));
    await screen.findByText("View all");
    const dropdown = document.querySelector("[class*='z-\\[1100\\]']");
    expect(dropdown).not.toBeNull();
  });

  it("dropdown closes when a notification item is clicked", async () => {
    const user = userEvent.setup();
    renderBell();
    await user.click(screen.getByRole("button", { name: /notifications/i }));
    const itemBtn = await screen.findByRole("button", { name: /view notification.*subject 0/i });
    await user.click(itemBtn);
    expect(screen.queryByText("View all")).not.toBeInTheDocument();
  });

  it("closing the detail modal removes the dialog from the DOM", async () => {
    const user = userEvent.setup();
    renderBell();
    await user.click(screen.getByRole("button", { name: /notifications/i }));
    const itemBtn = await screen.findByRole("button", { name: /view notification.*subject 0/i });
    await user.click(itemBtn);
    await screen.findByRole("dialog");
    await user.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
  });

  it("closes notification panel on Escape key", async () => {
    const user = userEvent.setup();
    renderBell();
    await user.click(screen.getByRole("button", { name: /notifications/i }));
    expect(await screen.findByText("View all")).toBeInTheDocument();
    await user.keyboard("{Escape}");
    expect(screen.queryByText("View all")).not.toBeInTheDocument();
  });

  it("bell button has title='Notifications' for mouse hover affordance", () => {
    renderBell();
    const bellBtn = screen.getByRole("button", { name: /view notifications/i });
    expect(bellBtn).toHaveAttribute("title", "Notifications");
  });
});
