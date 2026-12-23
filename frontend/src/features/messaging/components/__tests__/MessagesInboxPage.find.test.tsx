import { describe, it, expect, vi, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { toast } from "sonner";

import authReducer from "@/features/auth/authSlice";
import { studiosApi } from "@/features/studios/studiosApi";
import { Role } from "@/shared/types/roles";
import { messagingApi } from "../../messagingApi";
import type { ConversationResponse, MessageSearchResult } from "../../messaging.types";
import outboxReducer, { type OutgoingMessage } from "../../outboxSlice";
import { MessagesInboxPage } from "../MessagesInboxPage";

// MESSAGES-REST step 2 (22 Dec 2026): finding a conversation and sorting it.

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn(), info: vi.fn() } }));

const conv = (id: string, name: string, extra: Partial<ConversationResponse> = {}): ConversationResponse => ({
  id, otherUserId: `u-${id}`, otherRole: "client", otherDisplayName: name, otherAvatarUrl: null,
  lastMessageAt: "2026-12-22T08:05:00Z", lastMessagePreview: "Hello", lastMessageFromMe: false,
  unreadCount: 0, createdAt: "2026-11-01T08:00:00Z", ...extra,
});
const everyone = () => [
  conv("c1", "Ana Hoxha", { unreadCount: 2 }),
  conv("c2", "Marco Ink", { otherRole: "artist" }),
  conv("c3", "Besa Koçi", { isClosed: true }),
  conv("c4", "Dritan Leka", { isClosed: true, isMarkedUnread: true }),
  conv("c5", "Era Gjoka"),
];

let conversations: ConversationResponse[] = [];
let found: MessageSearchResult[] = [];
let searched: string[] = [];
let calls: string[] = [];
let refuse = false;
const change = (path: string, apply: (c: ConversationResponse) => void) =>
  http.post(`http://localhost/api/v1/conversations/:id/${path}`, ({ params }) => {
    calls.push(`${path} ${String(params.id)}`);
    if (refuse) return new HttpResponse(null, { status: 500 });
    conversations = conversations.map((c) => {
      if (c.id !== params.id) return c;
      const changed = { ...c };
      apply(changed);
      return changed;
    });
    return new HttpResponse(null, { status: 204 });
  });
const server = setupServer(
  http.get("http://localhost/api/v1/conversations/settings", () => HttpResponse.json({ photosEnabled: false })),
  http.get("http://localhost/api/v1/conversations", () => HttpResponse.json(conversations)),
  http.get("http://localhost/api/v1/conversations/:id/messages", () => HttpResponse.json([])),
  http.post("http://localhost/api/v1/conversations/search", async ({ request }) => {
    searched.push(((await request.json()) as { q: string }).q);
    return HttpResponse.json(found);
  }),
  change("read", (c) => { c.isMarkedUnread = false; c.unreadCount = 0; }),
  change("unread", (c) => { c.isMarkedUnread = true; }),
  change("close", (c) => { c.isClosed = true; }),
  change("reopen", (c) => { c.isClosed = false; }),
);
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
// A fixed clock (clock-flake class): a result's date gets the year when it isn't this year's, so "1 Dec" would read
// "1 Dec 2026" from 1 Jan 2027. Found by the clock sweep (.github/workflows/clock-sweep.yml).
beforeEach(() => {
  conversations = everyone(); found = []; searched = []; calls = []; refuse = false;
  vi.useFakeTimers({ toFake: ["Date"], now: new Date(2026, 11, 22, 15, 30) });
});
afterEach(() => { server.resetHandlers(); cleanup(); vi.clearAllMocks(); vi.useRealTimers(); });
afterAll(() => server.close());

function renderInbox({ at = "/messages", role = Role.Owner, outbox = [] }: { at?: string; role?: Role; outbox?: OutgoingMessage[] } = {}) {
  const store = configureStore({
    reducer: { auth: authReducer, outbox: outboxReducer, [messagingApi.reducerPath]: messagingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer },
    middleware: (gd) => gd().concat(messagingApi.middleware, studiosApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "me", email: "a@test.com" }, token: "fake", tenantId: "t1", role } as any,
      outbox,
    },
  });
  const router = createMemoryRouter([{ path: "/messages", element: <MessagesInboxPage /> }], { initialEntries: [at] });
  render(<Provider store={store}><RouterProvider router={router} /></Provider>);
  return { store, router };
}
const list = () => screen.getByRole("complementary", { name: "Conversations" });
const names = () => Array.from(list().querySelectorAll('[id^="conversation-"]'), (row) => row.querySelector(".truncate")!.textContent);
const loaded = () => screen.findByRole("button", { name: /^Ana Hoxha/ });
const field = () => screen.getByRole("searchbox", { name: "Search names and messages" });

describe("the filters", () => {
  it("each shows its own, closed ones only under Closed and, while unread, under Unread", async () => {
    const user = userEvent.setup();
    const { router } = renderInbox();
    await loaded();
    const group = within(screen.getByRole("group", { name: "Show" }));
    expect(group.getAllByRole("button").map((b) => b.textContent)).toEqual(["All", "Unread 2", "Clients", "Artists", "Closed"]);

    for (const [filter, address, expected] of [
      ["Unread 2", "?filter=unread", ["Ana Hoxha", "Dritan Leka"]],
      ["Clients", "?filter=clients", ["Ana Hoxha", "Era Gjoka"]],
      ["Artists", "?filter=artists", ["Marco Ink"]],
      ["Closed", "?filter=closed", ["Besa Koçi", "Dritan Leka"]],
      ["All", "", ["Ana Hoxha", "Marco Ink", "Era Gjoka"]],
    ] as const) {
      await user.click(group.getByRole("button", { name: filter }));
      expect(names()).toEqual(expected);
      expect(group.getByRole("button", { name: filter })).toHaveAttribute("aria-pressed", "true");
      expect(group.getAllByRole("button", { pressed: true })).toHaveLength(1);
      expect(router.state.location.search).toBe(address);
    }
  });

  it("an artist has no Artists filter, and an address with one shows all", async () => {
    renderInbox({ role: Role.Artist, at: "/messages?filter=artists" });
    await loaded();
    expect(within(screen.getByRole("group", { name: "Show" })).getAllByRole("button").map((b) => b.textContent))
      .toEqual(["All", "Unread 2", "Clients", "Closed"]);
    expect(screen.getByRole("button", { name: "All" })).toHaveAttribute("aria-pressed", "true");
  });

  it.each([
    ["unread", "No unread messages."], ["closed", "No closed conversations."],
    ["clients", "No conversations with clients."], ["artists", "No conversations with artists."],
  ])("says that there is none under %s", async (filter, words) => {
    conversations = [filter === "clients" ? conv("c2", "Marco Ink", { otherRole: "artist" }) : conv("c5", "Era Gjoka")];
    renderInbox({ at: `/messages?filter=${filter}` });
    expect(await screen.findByText(words)).toBeInTheDocument();
  });

  it("keeps the open conversation in the list, and the filter while one is opened and left", async () => {
    const user = userEvent.setup();
    const { router } = renderInbox({ at: "/messages?filter=unread" });
    await user.click(await loaded());
    expect(router.state.location.search).toBe("?filter=unread&conversation=c1");
    conversations = everyone().map((c) => (c.id === "c1" ? { ...c, unreadCount: 0 } : c));
    expect(names()).toContain("Ana Hoxha");

    await user.click(screen.getByRole("button", { name: "Closed" }));
    expect(router.state.location.search).toBe("?filter=closed&conversation=c1");
    await user.click(screen.getByRole("button", { name: "Back to all messages" }));
    await waitFor(() => expect(router.state.location.search).toBe("?filter=closed"));
  });

  it("a client has none, and gets the search with more than five conversations", async () => {
    renderInbox({ role: Role.Client });
    await loaded();
    expect(screen.queryByRole("group", { name: "Show" })).not.toBeInTheDocument();
    expect(screen.queryByRole("searchbox")).not.toBeInTheDocument();
    cleanup();

    conversations = [...everyone(), conv("c6", "Ilir Shehu")];
    renderInbox({ role: Role.Client });
    await loaded();
    expect(field()).toBeInTheDocument();
    expect(screen.queryByRole("group", { name: "Show" })).not.toBeInTheDocument();
  });
});

describe("the search", () => {
  it("finds names without accents at once, closed ones too, and messages after a pause, the match in bold", async () => {
    const user = userEvent.setup();
    // Built in the reader's own zone, as the row shows it: 09:00 UTC is still 30 November in Pago Pago.
    const createdAt = new Date(2026, 11, 1, 9).toISOString();
    found = [{ conversationId: "c1", messageId: "m7", createdAt, fromMe: true, snippet: "Ask Mr Koçi about it" }];
    renderInbox({ at: "/messages?filter=artists" });
    await screen.findByRole("button", { name: /^Marco Ink/ });
    await user.type(field(), "koci");

    expect(names()).toEqual(["Besa Koçi"]);
    expect(screen.getByRole("button", { name: /^Besa Koçi Client · Closed/ })).toBeInTheDocument();
    expect(screen.queryByRole("group", { name: "Show" })).not.toBeInTheDocument();

    const result = await screen.findByRole("button", { name: "Ana Hoxha 1 Dec You: Ask Mr Koçi about it" });
    expect(within(result).getByText("Koçi").tagName).toBe("STRONG");
    expect(screen.getByRole("heading", { level: 2, name: "Messages" })).toBeInTheDocument();
    expect(searched).toEqual(["koci"]);
    expect(screen.getByText("2 results found.")).toHaveAttribute("role", "status");
  });

  it("asks the server nothing for one character", async () => {
    const user = userEvent.setup();
    renderInbox();
    await loaded();
    await user.type(field(), "z");
    expect(await screen.findByText("Nothing matches “z”.")).toBeInTheDocument();
    await new Promise((r) => setTimeout(r, 350));
    expect(searched).toEqual([]);
  });

  it("says that nothing matches, and Clear search brings the list and the filters back", async () => {
    const user = userEvent.setup();
    renderInbox();
    await loaded();
    await user.type(field(), "zebra");
    expect(screen.getByText("Searching messages…")).toBeInTheDocument();
    expect(await screen.findByText("Nothing matches “zebra”.")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: "Clear search" }));
    expect(field()).toHaveValue("");
    expect(field()).toHaveFocus();
    expect(names()).toEqual(["Ana Hoxha", "Marco Ink", "Era Gjoka"]);
  });

  it("a search that fails is not the same as nothing found", async () => {
    const user = userEvent.setup();
    server.use(http.post("http://localhost/api/v1/conversations/search", () => new HttpResponse(null, { status: 500 }), { once: true }));
    renderInbox();
    await loaded();
    await user.type(field(), "zebra");
    expect(await screen.findByRole("alert")).toHaveTextContent("Couldn't search your messages.");
    expect(screen.queryByText(/Nothing matches/)).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByText("Nothing matches “zebra”.")).toBeInTheDocument();
  });

  it("opens the conversation a found message is in, keeps the search, and gives the result the keyboard back", async () => {
    const user = userEvent.setup();
    found = [{ conversationId: "c3", messageId: "m7", createdAt: "2026-12-01T09:00:00Z", fromMe: false, snippet: "A rose" }];
    const { router } = renderInbox();
    await loaded();
    await user.type(field(), "rose");
    await user.click(await screen.findByRole("button", { name: /A rose/ }));
    expect(router.state.location.search).toBe("?conversation=c3");
    expect(await screen.findByRole("textbox", { name: "Message to Besa Koçi" })).toBeInTheDocument();
    // An empty conversation has no such message; it says so rather than looking on.
    await waitFor(() => expect(toast.info).toHaveBeenCalledExactlyOnceWith("That message is further back. Scroll up to find it."));

    await user.click(screen.getByRole("button", { name: "Back to all messages" }));
    await waitFor(() => expect(screen.getByRole("button", { name: /A rose/ })).toHaveFocus());
    expect(field()).toHaveValue("rose");
  });
});

describe("More actions", () => {
  const act = async (user: ReturnType<typeof userEvent.setup>, item: string) => {
    await user.click(await screen.findByRole("button", { name: "More actions" }));
    await user.click(await screen.findByRole("menuitem", { name: item }));
  };

  it("Mark as unread goes back to the list, where the row says so", async () => {
    const user = userEvent.setup();
    const { router } = renderInbox();
    await user.click(await screen.findByRole("button", { name: /^Era Gjoka/ }));
    await act(user, "Mark as unread");

    await waitFor(() => expect(router.state.location.search).toBe(""));
    expect(await screen.findByRole("button", { name: /^Era Gjoka .* Marked as unread$/ })).toBeInTheDocument();
    expect(calls).toEqual(["unread c5"]);
  });

  it("closing goes back to the list without the row, and Undo opens it again", async () => {
    const user = userEvent.setup();
    const { router } = renderInbox({ at: "/messages?conversation=c5" });
    await act(user, "Close conversation");

    await waitFor(() => expect(names()).toEqual(["Ana Hoxha", "Marco Ink"]));
    expect(router.state.location.search).toBe("");
    expect(list()).toHaveFocus();
    await waitFor(() => expect(toast.success).toHaveBeenCalledExactlyOnceWith("Conversation closed", expect.anything()));
    const { action } = vi.mocked(toast.success).mock.calls[0][1] as unknown as { action: { label: string; onClick: () => void } };
    expect(action.label).toBe("Undo");
    action.onClick();
    await waitFor(() => expect(names()).toEqual(["Ana Hoxha", "Marco Ink", "Era Gjoka"]));
    expect(calls).toEqual(["close c5", "reopen c5"]);
  });

  it("a closed one says so and can be opened again", async () => {
    const user = userEvent.setup();
    renderInbox({ at: "/messages?conversation=c3" });
    expect(await screen.findByText("Client · Closed", { selector: "h2 + span" })).toBeInTheDocument();
    await act(user, "Reopen conversation");
    await waitFor(() => expect(screen.queryByText(/Closed$/, { selector: "h2 + span" })).not.toBeInTheDocument());
    expect(calls).toEqual(["reopen c3"]);
  });

  it("takes the change back and says so when the server refuses", async () => {
    const user = userEvent.setup();
    refuse = true;
    renderInbox({ at: "/messages?conversation=c5" });
    await act(user, "Close conversation");
    await waitFor(() => expect(toast.error).toHaveBeenCalledExactlyOnceWith("Couldn't close the conversation. Try again."));
    expect(names()).toContain("Era Gjoka");
    expect(toast.success).not.toHaveBeenCalled();
  });

  it("a client can only mark as unread", async () => {
    const user = userEvent.setup();
    renderInbox({ at: "/messages?conversation=c5", role: Role.Client });
    await user.click(await screen.findByRole("button", { name: "More actions" }));
    expect(screen.getAllByRole("menuitem").map((i) => i.textContent)).toEqual(["Mark as unread"]);
  });
});

describe("a message that wasn't sent", () => {
  const unsent = (conversationId: string, body: string, status: OutgoingMessage["status"]): OutgoingMessage =>
    ({ id: body, conversationId, name: "x", body, photos: [], at: "2026-12-22T09:00:00Z", status });

  it("is what the row shows, also in a conversation without any message yet", async () => {
    conversations = [conv("c1", "Ana Hoxha"), conv("c8", "First Contact", { lastMessageAt: null, lastMessagePreview: null })];
    renderInbox({ outbox: [
      unsent("c1", "Earlier", "refused"), unsent("c1", "See you at ten", "unanswered"), unsent("c1", "On its way", "sending"),
      unsent("c8", "Hello there", "unanswered"),
    ] });
    const row = await screen.findByRole("button", { name: /^Ana Hoxha Client Not sent: See you at ten/ });
    expect(within(row).getByText("Not sent: See you at ten")).toHaveClass("text-destructive-text");
    expect(screen.getByRole("button", { name: /^First Contact Client Not sent: Hello there/ })).toBeInTheDocument();
  });

  it("is forgotten when the conversation no longer exists", async () => {
    const { store } = renderInbox({ outbox: [unsent("c9", "Hello", "unanswered")] });
    await loaded();
    expect(store.getState().outbox).toEqual([]);
  });
});
