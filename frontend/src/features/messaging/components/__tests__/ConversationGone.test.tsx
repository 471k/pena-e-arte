import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { act, render, screen, cleanup, waitFor } from "@testing-library/react";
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

// MESSAGES-REST step 1 (22 Dec 2026): a client's conversations go when they delete their account, also while the other
// person has one open.

const conv = (id: string, name: string): ConversationResponse => ({
  id, otherUserId: `u-${id}`, otherRole: "client", otherDisplayName: name, otherAvatarUrl: null,
  lastMessageAt: "2026-12-22T08:05:00Z", lastMessagePreview: "Hello", lastMessageFromMe: false,
  unreadCount: 0, createdAt: "2026-11-01T08:00:00Z",
});
const GONE = "This conversation is no longer available.";
const notFound = () => new HttpResponse(null, { status: 404 });

let conversations: ConversationResponse[] = [];
let deleted = false;
const server = setupServer(
  http.get("http://localhost/api/v1/conversations/settings", () => HttpResponse.json({ photosEnabled: false })),
  http.get("http://localhost/api/v1/conversations", () => HttpResponse.json(conversations)),
  http.get("http://localhost/api/v1/conversations/:id/messages", () => (deleted ? notFound() : HttpResponse.json([]))),
  http.post("http://localhost/api/v1/conversations/:id/messages", notFound),
);
beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => { conversations = [conv("c1", "Ana Hoxha"), conv("c2", "Besa Koçi")]; deleted = false; });
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

function renderInbox(at: string) {
  const store = configureStore({
    reducer: { auth: authReducer, outbox: outboxReducer, [messagingApi.reducerPath]: messagingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer },
    middleware: (gd) => gd().concat(messagingApi.middleware, studiosApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "me", email: "a@test.com" }, token: "fake", tenantId: "t1", role: Role.Artist } as any,
    },
  });
  const router = createMemoryRouter([{ path: "/messages", element: <MessagesInboxPage /> }], { initialEntries: [at] });
  render(<Provider store={store}><RouterProvider router={router} /></Provider>);
  return { store, router };
}

describe("a conversation that no longer exists", () => {
  it("says so for an address that leads to none, and goes back to the list", async () => {
    const user = userEvent.setup();
    const { router } = renderInbox("/messages?conversation=c9");
    expect(await screen.findByRole("alert")).toHaveTextContent(GONE);
    expect(screen.queryByText("Choose a conversation, or start a new one.")).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Back to all messages" }));
    await waitFor(() => expect(router.state.location.search).toBe(""));
    expect(screen.queryByText(GONE)).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /Ana Hoxha/ })).toBeInTheDocument();
  });

  it("says so in place of the open conversation, and leaves it out of the list, once a send finds it gone", async () => {
    const user = userEvent.setup();
    renderInbox("/messages?conversation=c1");
    const box = await screen.findByRole("textbox", { name: "Message to Ana Hoxha" });
    await user.type(box, "Are you coming?");
    deleted = true;
    conversations = [conv("c2", "Besa Koçi")];
    await user.click(screen.getByRole("button", { name: "Send message" }));

    // The thread says it first, then the page in its place: the first one found may be gone by the next line.
    await waitFor(() => expect(screen.getByText(GONE)).toBeInTheDocument());
    await waitFor(() => expect(screen.queryByText("Ana Hoxha")).not.toBeInTheDocument());
    expect(screen.queryByRole("textbox")).not.toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole("button", { name: "Back to all messages" })).toHaveFocus());
    expect(screen.getByRole("button", { name: /Besa Koçi/ })).toBeInTheDocument();
  });

  it("asks for the list again when only the messages are gone", async () => {
    renderInbox("/messages?conversation=c1");
    await screen.findByRole("textbox", { name: "Message to Ana Hoxha" });
    cleanup();
    deleted = true;
    let lists = 0;
    server.use(http.get("http://localhost/api/v1/conversations", () => {
      lists += 1;
      return HttpResponse.json(lists === 1 ? conversations : [conv("c2", "Besa Koçi")]);
    }));
    renderInbox("/messages?conversation=c1");
    expect(await screen.findByText(GONE)).toBeInTheDocument();
    await waitFor(() => expect(screen.queryByText("Ana Hoxha")).not.toBeInTheDocument());
    expect(lists).toBe(2);
  });

  it("shows it with an empty list too: it was the only conversation", async () => {
    conversations = [conv("c1", "Ana Hoxha")];
    const { store } = renderInbox("/messages?conversation=c1");
    await screen.findByRole("textbox", { name: "Message to Ana Hoxha" });
    conversations = [];
    act(() => { store.dispatch(messagingApi.util.invalidateTags(["Conversation"])); });
    expect(await screen.findByText(GONE)).toBeInTheDocument();
  });

  it("never says it while the list is still loading or couldn't be loaded", async () => {
    let answer: (list: ConversationResponse[]) => void = () => undefined;
    server.use(http.get("http://localhost/api/v1/conversations", async () =>
      HttpResponse.json(await new Promise<ConversationResponse[]>((resolve) => { answer = resolve; }))));
    renderInbox("/messages?conversation=c1");
    await waitFor(() => expect(answer.length).toBe(1));
    expect(screen.queryByText(GONE)).not.toBeInTheDocument();
    answer(conversations);
    expect(await screen.findByRole("textbox", { name: "Message to Ana Hoxha" })).toBeInTheDocument();
    cleanup();

    server.use(http.get("http://localhost/api/v1/conversations", () => new HttpResponse(null, { status: 500 })));
    renderInbox("/messages?conversation=c1");
    expect(await screen.findByText("Couldn't load your conversations.")).toBeInTheDocument();
    expect(screen.queryByText(GONE)).not.toBeInTheDocument();
  });
});
