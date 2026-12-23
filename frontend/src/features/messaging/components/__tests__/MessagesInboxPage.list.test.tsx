import { describe, it, expect, vi, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { studiosApi } from "@/features/studios/studiosApi";
import { Role } from "@/shared/types/roles";
import { messagingApi } from "../../messagingApi";
import outboxReducer from "../../outboxSlice";
import type { ConversationResponse } from "../../messaging.types";
import { MessagesInboxPage } from "../MessagesInboxPage";

// 15:30 on Tuesday 22 December 2026, the reader's own time. Only Date is faked.
const NOW = new Date(2026, 11, 22, 15, 30);
const conv = (id: string, name: string, extra: Partial<ConversationResponse> = {}): ConversationResponse => ({
  id, otherUserId: `u-${id}`, otherRole: "client", otherDisplayName: name, otherAvatarUrl: null,
  lastMessageAt: new Date(2026, 11, 22, 9, 5).toISOString(), lastMessagePreview: "Hello", lastMessageFromMe: false,
  unreadCount: 0, createdAt: new Date(2026, 10, 1).toISOString(), ...extra,
});

let conversations: ConversationResponse[] = [];
const server = setupServer(
  http.get("http://localhost/api/v1/conversations/settings", () => HttpResponse.json({ photosEnabled: false })),
  http.get("http://localhost/api/v1/conversations", () => HttpResponse.json(conversations)),
  http.get("http://localhost/api/v1/conversations/contacts", () => HttpResponse.json([
    { userId: "u-new", role: "artist", displayName: "Marco Ink", avatarUrl: null, existingConversationId: null },
  ])),
  http.get("http://localhost/api/v1/conversations/:id/messages", () => HttpResponse.json([])),
);
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
beforeEach(() => { conversations = []; vi.useFakeTimers({ toFake: ["Date"], now: NOW }); });
afterEach(() => { server.resetHandlers(); cleanup(); vi.useRealTimers(); });
afterAll(() => server.close());

function renderInbox(at = "/messages", role: Role = Role.Owner) {
  const store = configureStore({
    reducer: { auth: authReducer, outbox: outboxReducer, [messagingApi.reducerPath]: messagingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer },
    middleware: (gd) => gd().concat(messagingApi.middleware, studiosApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "me", email: "a@test.com" }, token: "fake", tenantId: "t1", role } as any,
    },
  });
  const router = createMemoryRouter(
    [{ path: "/messages", element: <MessagesInboxPage /> }, { path: "/before", element: <p>The page before</p> }],
    { initialEntries: ["/before", at], initialIndex: 1 },
  );
  render(<Provider store={store}><RouterProvider router={router} /></Provider>);
  return router;
}
const address = (router: ReturnType<typeof renderInbox>) => router.state.location.pathname + router.state.location.search;

describe("MessagesInboxPage: the rows", () => {
  it("names a row by everything on it: person, role, message, date and unread count", async () => {
    conversations = [
      conv("c1", "Ana Hoxha", { unreadCount: 12, lastMessagePreview: "Can we move it?" }),
      conv("c2", "Marco Ink", { otherRole: "artist", lastMessageFromMe: true, lastMessageAt: new Date(2026, 11, 21, 9, 5).toISOString() }),
      conv("c3", "Besa Koçi", { lastMessageAt: new Date(2025, 11, 21, 9, 5).toISOString() }),
    ];
    renderInbox();

    expect(await screen.findByRole("button", { name: "Ana Hoxha Client Can we move it? 09:05 12 unread" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Marco Ink Artist You: Hello 21 Dec" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Besa Koçi Client Hello 21 Dec 2025" })).toBeInTheDocument();
    // The badge is a picture of the count; the words beside it say the real one.
    expect(screen.getByText("9+")).toHaveAttribute("aria-hidden", "true");
  });

  it("says how many photos there are when the last message has no text", async () => {
    conversations = [
      conv("c1", "Ana Demo", { lastMessagePreview: "", lastMessagePhotoCount: 1 }),
      conv("c2", "Marco Ink", { lastMessagePreview: "", lastMessagePhotoCount: 3, lastMessageFromMe: true }),
      conv("c3", "Besa Demo", { lastMessagePreview: "The healed one", lastMessagePhotoCount: 2 }),
    ];
    renderInbox();
    expect(await screen.findByRole("button", { name: "Ana Demo Client Photo 09:05" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Marco Ink Client You: 3 photos 09:05" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Besa Demo Client The healed one 09:05" })).toBeInTheDocument();
  });

  it("leaves out conversations nobody has written in, unless one is open", async () => {
    conversations = [conv("c1", "Ana Hoxha"), conv("c2", "Marco Ink", { lastMessageAt: null, lastMessagePreview: null })];
    const router = renderInbox();
    await screen.findByRole("button", { name: /Ana Hoxha/ });
    expect(screen.queryByText("Marco Ink")).not.toBeInTheDocument();

    await router.navigate("/messages?conversation=c2");
    expect(await screen.findByRole("button", { name: /Marco Ink/ })).toHaveAttribute("aria-current", "true");
    expect(screen.getByRole("textbox", { name: "Message to Marco Ink" })).toBeInTheDocument();
  });
});

describe("MessagesInboxPage: the open conversation is in the address", () => {
  beforeEach(() => { conversations = [conv("c1", "Ana Hoxha"), conv("c2", "Besa Koçi")]; });

  it("opens from the list with a new entry, swaps without one, and Back returns to the list", async () => {
    const user = userEvent.setup();
    const router = renderInbox();
    expect(await screen.findByText("Choose a conversation, or start a new one.")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /Ana Hoxha/ }));
    expect(address(router)).toBe("/messages?conversation=c1");
    expect(screen.getByRole("button", { name: /^Ana Hoxha/ })).toHaveAttribute("aria-current", "true");
    expect(screen.getByRole("button", { name: /^Besa Koçi/ })).not.toHaveAttribute("aria-current");

    await user.click(screen.getByRole("button", { name: /^Besa Koçi/ }));
    expect(address(router)).toBe("/messages?conversation=c2");

    await router.navigate(-1);
    await waitFor(() => expect(address(router)).toBe("/messages"));
    expect(screen.getByRole("button", { name: /^Besa Koçi/ })).toHaveFocus();
  });

  it("the arrow back leaves no second list behind it", async () => {
    const user = userEvent.setup();
    const router = renderInbox();
    await user.click(await screen.findByRole("button", { name: /Ana Hoxha/ }));
    await user.click(screen.getByRole("button", { name: "Back to all messages" }));
    await waitFor(() => expect(address(router)).toBe("/messages"));

    await router.navigate(-1);
    expect(await screen.findByText("The page before")).toBeInTheDocument();
  });

  it("the arrow back goes to the list, not to the page before, when a link opened the conversation", async () => {
    const user = userEvent.setup();
    const router = renderInbox("/messages?conversation=c1");
    await user.click(await screen.findByRole("button", { name: "Back to all messages" }));

    await waitFor(() => expect(address(router)).toBe("/messages"));
    expect(screen.queryByRole("textbox")).not.toBeInTheDocument();
  });

  it("opens a person picked in New message straight away", async () => {
    const user = userEvent.setup();
    server.use(http.post("http://localhost/api/v1/conversations", () => {
      conversations = [...conversations, conv("c9", "Marco Ink", { otherRole: "artist", lastMessageAt: null })];
      return HttpResponse.json(conversations[2]);
    }));
    const router = renderInbox();
    await screen.findByRole("button", { name: /Ana Hoxha/ });
    await user.click(screen.getAllByRole("button", { name: "New message" })[0]);
    await user.click(await screen.findByRole("button", { name: "Marco Ink Artist" }));

    expect(await screen.findByRole("textbox", { name: "Message to Marco Ink" })).toBeInTheDocument();
    expect(address(router)).toBe("/messages?conversation=c9");
  });
});

describe("MessagesInboxPage: nothing there yet", () => {
  it.each([
    [Role.Client, "Message your artist or the studio. Replies arrive here."],
    [Role.Artist, "Message a client or the studio owner. Replies arrive here."],
    [Role.Owner, "Message a client or an artist in your studio. Replies arrive here."],
  ])("tells %s who can be written to", async (role, line) => {
    conversations = [conv("c1", "Nobody Wrote", { lastMessageAt: null })];
    renderInbox("/messages", role);

    expect(await screen.findByText("No conversations yet")).toBeInTheDocument();
    expect(screen.getByText(line)).toBeInTheDocument();
    expect(screen.queryByText(/choose a conversation/i)).not.toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 1, name: "Messages" })).toBeInTheDocument();
  });
});
