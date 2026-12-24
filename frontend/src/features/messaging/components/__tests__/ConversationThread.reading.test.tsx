import type { ComponentProps } from "react";
import { describe, it, expect, vi, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { act, render, screen, cleanup, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { toast } from "sonner";

import authReducer from "@/features/auth/authSlice";
import { studiosApi } from "@/features/studios/studiosApi";
import { Role } from "@/shared/types/roles";
import { fakeIntersectionObserver } from "@/test/intersection";
import { messagingApi } from "../../messagingApi";
import outboxReducer from "../../outboxSlice";
import type { ChatMessageResponse, ConversationResponse } from "../../messaging.types";
import { ConversationThread } from "../ConversationThread";

// The clock stands still at 15:30 on Tuesday 22 December 2026, the reader's own time; only Date is faked, so the
// requests still take their course.
const NOW = new Date(2026, 11, 22, 15, 30);
const local = (day: number, hour: number, minute = 0) => new Date(2026, 11, day, hour, minute).toISOString();

const CONVERSATION: ConversationResponse = {
  id: "conv-1", otherUserId: "them", otherRole: "client", otherDisplayName: "Ana Hoxha", otherAvatarUrl: null,
  lastMessageAt: local(22, 10), lastMessagePreview: "Hello", lastMessageFromMe: false, unreadCount: 0, createdAt: local(1, 8),
};
const msg = (id: string, from: "me" | "them", body: string, extra: Partial<ChatMessageResponse> = {}): ChatMessageResponse => ({
  id, conversationId: "conv-1", senderUserId: from, senderRole: from === "me" ? "artist" : "client", body,
  createdAt: local(22, 10), readAt: null, ...extra,
});
const many = (count: number, extra: Partial<ChatMessageResponse> = {}) =>
  Array.from({ length: count }, (_, i) => msg(`m${i + 1}`, i % 2 ? "me" : "them", `Message ${i + 1}`, { readAt: local(22, 11), ...extra }));

let stored: ChatMessageResponse[] = [];
let reads = 0;
const server = setupServer(
  http.get("http://localhost/api/v1/conversations/settings", () => HttpResponse.json({ photosEnabled: false })),
  http.get("http://localhost/api/v1/conversations/conv-1/messages", ({ request }) => {
    const before = new URL(request.url).searchParams.get("before");
    const until = before ? stored.findIndex((m) => m.id === before) : stored.length;
    return HttpResponse.json(stored.slice(Math.max(0, until - 30), until));
  }),
  http.post("http://localhost/api/v1/conversations/conv-1/read", () => { reads += 1; return new HttpResponse(null, { status: 204 }); }),
);
beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterAll(() => server.close());

// A box 400px high in which every message is 50px, below 40px of "older messages": enough layout for the scroll rules.
const ROW = 50;
const TOP = 40;
const rowsOf = (el: Element) => Array.from(el.querySelectorAll("[data-message-id]"));
const isBox = (el: Element) => el.getAttribute("role") === "region";
let seen: ReturnType<typeof fakeIntersectionObserver>;
const isEnd = (el: Element) => el.tagName === "SPAN";
const isStart = (el: Element) => el.tagName === "DIV";

beforeEach(() => {
  stored = [];
  reads = 0;
  vi.useFakeTimers({ toFake: ["Date"], now: NOW });
  seen = fakeIntersectionObserver(isEnd);
  vi.stubGlobal("IntersectionObserver", seen.FakeIntersectionObserver);
  vi.spyOn(HTMLElement.prototype, "offsetTop", "get").mockImplementation(function (this: HTMLElement) {
    const box = this.closest('[role="region"]');
    return box ? TOP + rowsOf(box).indexOf(this) * ROW : 0;
  });
  vi.spyOn(Element.prototype, "scrollHeight", "get").mockImplementation(function (this: Element) {
    return isBox(this) ? TOP + rowsOf(this).length * ROW : 0;
  });
});
afterEach(() => {
  server.resetHandlers();
  cleanup();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  vi.useRealTimers();
});

function renderThread(props: Partial<ComponentProps<typeof ConversationThread>> = {}) {
  const store = configureStore({
    reducer: { auth: authReducer, outbox: outboxReducer, [messagingApi.reducerPath]: messagingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer },
    middleware: (gd) => gd().concat(messagingApi.middleware, studiosApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "me", email: "a@test.com" }, token: "fake", tenantId: "t1", role: Role.Artist } as any,
    },
  });
  const page = (p: Partial<ComponentProps<typeof ConversationThread>>) => (
    <Provider store={store}>
      <MemoryRouter><ConversationThread conversation={CONVERSATION} onBack={() => {}} onMarkUnread={() => {}} {...p} /></MemoryRouter>
    </Provider>
  );
  const { rerender } = render(page(props));
  /** The other person writes: what useChatHub does when the server says so. */
  const arrives = async (m: ChatMessageResponse) => {
    stored = [...stored, m];
    act(() => { store.dispatch(messagingApi.util.invalidateTags([{ type: "Messages", id: "conv-1" }, "Conversation"])); });
    await screen.findByText(m.body);
  };
  return { store, arrives, rerender: (p: Partial<ComponentProps<typeof ConversationThread>>) => { rerender(page(p)); } };
}
const box = () => screen.getByRole("region", { name: "Messages with Ana Hoxha" });
const scrollUpTo = (top: number) => { box().scrollTop = top; seen.show(isEnd, false); };

describe("ConversationThread: where it stands", () => {
  it("opens at the newest message", async () => {
    stored = many(20);
    renderThread();
    await screen.findByText("Message 20");

    expect(box().scrollTop).toBe(TOP + 20 * ROW);
    expect(screen.getByText("This is the start of your conversation.")).toBeInTheDocument();
  });

  it("loads older messages at the top and keeps the line being read where it was", async () => {
    stored = many(45);
    renderThread();
    await screen.findByText("Message 45");
    expect(screen.queryByText("Message 15")).not.toBeInTheDocument();
    scrollUpTo(10);

    seen.show(isStart, true);
    await screen.findByText("Message 1");

    // 15 messages of 50px came in above.
    expect(box().scrollTop).toBe(10 + 15 * ROW);
    expect(screen.getByText("This is the start of your conversation.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Load older messages" })).not.toBeInTheDocument();
  });

  it("loads them from a button too, for a keyboard", async () => {
    const user = userEvent.setup();
    stored = many(45);
    renderThread();
    await screen.findByText("Message 45");

    await user.click(screen.getByRole("button", { name: "Load older messages" }));

    expect(await screen.findByText("Message 1")).toBeInTheDocument();
    expect(box()).toHaveFocus();
  });

  it("says when older messages can't be loaded, keeps the rest, and tries again", async () => {
    const user = userEvent.setup();
    stored = many(45);
    renderThread();
    await screen.findByText("Message 45");
    server.use(http.get("http://localhost/api/v1/conversations/conv-1/messages", () => new HttpResponse(null, { status: 500 }), { once: true }));

    await user.click(screen.getByRole("button", { name: "Load older messages" }));

    const alert = await screen.findByText(/couldn't load older messages\./i);
    expect(screen.getByText("Message 45")).toBeInTheDocument();
    expect(screen.queryByText(/couldn't refresh/i)).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByText("Message 1")).toBeInTheDocument();
    expect(alert).not.toBeInTheDocument();
  });

  it("follows a new message only when the reader is at the end, and otherwise offers a button", async () => {
    const user = userEvent.setup();
    stored = many(20);
    const { arrives } = renderThread();
    await screen.findByText("Message 20");
    await arrives(msg("n1", "them", "At the end"));
    expect(box().scrollTop).toBe(TOP + 21 * ROW);
    expect(screen.queryByRole("button", { name: /new message/ })).not.toBeInTheDocument();

    scrollUpTo(100);
    await arrives(msg("n2", "them", "While reading"));
    expect(box().scrollTop).toBe(100);
    expect(screen.getByRole("button", { name: "1 new message" })).toBeInTheDocument();
    await arrives(msg("n3", "them", "And another"));

    await user.click(screen.getByRole("button", { name: "2 new messages" }));
    expect(box().scrollTop).toBe(TOP + 23 * ROW);
    seen.show(isEnd, true);
    expect(screen.queryByRole("button", { name: /new message/ })).not.toBeInTheDocument();
    await waitFor(() => expect(reads).toBe(2)); // so the last one doesn't arrive in the next test
  });
});

describe("ConversationThread: read means it was on screen", () => {
  const setTab = (state: DocumentVisibilityState) => {
    vi.spyOn(document, "visibilityState", "get").mockReturnValue(state);
    act(() => { document.dispatchEvent(new Event("visibilitychange")); });
  };

  it("marks the conversation read on opening and again when a message arrives, once for each", async () => {
    stored = [msg("m1", "them", "Hello")];
    const { arrives, store } = renderThread();
    await screen.findByText("Hello");
    await waitFor(() => expect(reads).toBe(1));

    // The cached copy still says unread; loading it again must not ask again.
    await act(async () => { await store.dispatch(messagingApi.endpoints.getMessages.initiate({ conversationId: "conv-1" }, { forceRefetch: true })); });
    expect(reads).toBe(1);

    await arrives(msg("m2", "them", "Are you there?"));
    await waitFor(() => expect(reads).toBe(2));
  });

  it("asks for nothing when the last message is read already, or is mine", async () => {
    stored = [msg("m1", "them", "Hello", { readAt: local(22, 11) }), msg("m2", "me", "Hi")];
    renderThread();
    await screen.findByText("Hi");
    await act(async () => { await new Promise((r) => setTimeout(r, 50)); });
    expect(reads).toBe(0);
  });

  it("waits until the tab is in front", async () => {
    setTab("hidden");
    stored = [msg("m1", "them", "Hello")];
    renderThread();
    await screen.findByText("Hello");
    await act(async () => { await new Promise((r) => setTimeout(r, 50)); });
    expect(reads).toBe(0);

    setTab("visible");
    await waitFor(() => expect(reads).toBe(1));
  });

  it("waits until the reader has scrolled to it", async () => {
    stored = many(20);
    const { arrives } = renderThread();
    await screen.findByText("Message 20");
    scrollUpTo(100);
    await arrives(msg("n1", "them", "Below the fold"));
    await act(async () => { await new Promise((r) => setTimeout(r, 50)); });
    expect(reads).toBe(0);

    seen.show(isEnd, true);
    await waitFor(() => expect(reads).toBe(1));
  });
});

describe("ConversationThread: a message found by a search", () => {
  const wait = () => act(async () => { await new Promise((r) => setTimeout(r, 60)); });
  let shown: string[] = [];
  beforeEach(() => {
    shown = [];
    vi.spyOn(toast, "info").mockReturnValue(1);
    vi.spyOn(window.HTMLElement.prototype, "scrollIntoView").mockImplementation(function (this: Element) {
      shown.push(this.getAttribute("data-message-id") ?? "?");
    });
    // Looking at an older message, the end of a long conversation isn't on screen.
    seen = fakeIntersectionObserver(() => false);
    vi.stubGlobal("IntersectionObserver", seen.FakeIntersectionObserver);
  });
  const bubble = (n: number) => screen.getByText(`Message ${n}`).closest("[data-message-id]")!;

  it("is shown in the middle, outlined for a moment, and takes the keyboard's place", async () => {
    vi.useFakeTimers({ toFake: ["Date", "setTimeout", "clearTimeout"], now: NOW, shouldAdvanceTime: true });
    stored = many(20);
    const { rerender } = renderThread({ target: { messageId: "m4", times: 1 } });
    await screen.findByText("Message 20");

    expect(shown).toEqual(["m4"]);
    expect(bubble(4)).toHaveFocus();
    expect(bubble(4).querySelector(".outline-2")).not.toBeNull();
    act(() => { vi.advanceTimersByTime(2_600); });
    expect(document.querySelector(".outline-2")).toBeNull();

    // The same one again, and then another.
    rerender({ target: { messageId: "m4", times: 2 } });
    rerender({ target: { messageId: "m9", times: 3 } });
    expect(shown).toEqual(["m4", "m4", "m9"]);
  });

  it("loads older pages until it is there", async () => {
    stored = many(100);
    renderThread({ target: { messageId: "m5", times: 1 } });
    await waitFor(() => expect(shown).toEqual(["m5"]));
    expect(screen.getByText("Message 100")).toBeInTheDocument();
    expect(toast.info).not.toHaveBeenCalled();
  });

  it("stops after 20 pages, says so, and stays at the newest message", async () => {
    stored = many(700);
    let asked = 0;
    server.events.on("request:start", ({ request }) => { if (request.url.includes("/messages")) asked += 1; });
    renderThread({ target: { messageId: "m5", times: 1 } });
    await waitFor(() => expect(toast.info).toHaveBeenCalledExactlyOnceWith("That message is further back. Scroll up to find it."), { timeout: 8_000 });
    await wait();
    expect(asked).toBe(20);
    expect(shown).toEqual([]);
    expect(screen.getByText("Message 700")).toBeInTheDocument();
    server.events.removeAllListeners();
  }, 15_000);

  it("doesn't count the newest message as read while an older one is on screen", async () => {
    stored = many(20, { readAt: null });
    seen = fakeIntersectionObserver((el) => isEnd(el) && shown.length === 0);
    vi.stubGlobal("IntersectionObserver", seen.FakeIntersectionObserver);
    renderThread({ target: { messageId: "m4", times: 1 } });
    await waitFor(() => expect(shown).toEqual(["m4"]));
    await wait();
    expect(reads).toBe(0);
    seen.show(isEnd, true);
    await waitFor(() => expect(reads).toBe(1));
  });
});

describe("ConversationThread: marked as unread", () => {
  it("opening it takes the mark away, also when every message is read; a mark set meanwhile stays", async () => {
    stored = [msg("m1", "them", "Hello", { readAt: local(22, 11) })];
    const { rerender } = renderThread({ conversation: { ...CONVERSATION, isMarkedUnread: true } });
    await waitFor(() => expect(reads).toBe(1));

    rerender({ conversation: { ...CONVERSATION, isMarkedUnread: false } });
    rerender({ conversation: { ...CONVERSATION, isMarkedUnread: true } });
    await act(async () => { await new Promise((r) => setTimeout(r, 50)); });
    expect(reads).toBe(1);
  });
});

describe("ConversationThread: what it says", () => {
  it("announces a message that arrives, once, and not one that was there, older, or mine", async () => {
    stored = many(45);
    const { arrives } = renderThread();
    await screen.findByText("Message 45");
    seen.show(isStart, true);
    await screen.findByText("Message 1");
    expect(screen.queryByText(/^Ana Hoxha: /)).not.toBeInTheDocument();

    await arrives(msg("n1", "them", "See you at ten"));
    expect(screen.getByText("Ana Hoxha: See you at ten")).toHaveAttribute("role", "status");

    await arrives(msg("n2", "me", "See you"));
    expect(screen.queryByText(/^Ana Hoxha: /)).not.toBeInTheDocument();

    await arrives(msg("n3", "them", "x".repeat(300)));
    expect(screen.getByText(`Ana Hoxha: ${"x".repeat(120)}…`)).toBeInTheDocument();
  });

  it("puts one line between days, and only the time on each message", async () => {
    stored = [
      msg("m1", "them", "Old", { createdAt: new Date(2025, 11, 31, 9, 5).toISOString() }),
      msg("m2", "them", "Sunday", { createdAt: local(20, 18, 45) }),
      msg("m3", "them", "Late", { createdAt: local(21, 23, 59) }),
      msg("m4", "me", "Early", { createdAt: local(22, 0, 1) }),
      msg("m5", "them", "Noon", { createdAt: local(22, 12) }),
    ];
    renderThread();
    await screen.findByText("Noon");

    const text = box().textContent ?? "";
    const order = ["Wednesday 31 December 2025", "09:05", "Sunday 20 December", "18:45", "Yesterday", "23:59", "Today", "00:01", "12:00"];
    expect(order.map((t) => text.indexOf(t))).toEqual([...order.map((t) => text.indexOf(t))].sort((a, b) => a - b));
    expect(order.every((t) => text.split(t).length === 2)).toBe(true);
  });

  it("says Read under my last message only", async () => {
    stored = [msg("m1", "me", "First", { readAt: local(22, 11) }), msg("m2", "me", "Second", { readAt: local(22, 11) }), msg("m3", "them", "Thanks", { readAt: local(22, 11) })];
    renderThread();
    await screen.findByText("Thanks");

    expect(screen.getAllByText("Read")).toHaveLength(1);
    expect(screen.getByText("Read").closest("[data-message-id]")).toHaveAttribute("data-message-id", "m2");
  });

  it("makes web addresses links that open in a new tab, and nothing else", async () => {
    stored = [msg("m1", "them", "Look: https://tattooos.co/s/ink. <b>bold</b> javascript:alert(1)")];
    renderThread();

    const link = await screen.findByRole("link", { name: /^https:\/\/tattooos\.co\/s\/ink ?\(opens in a new tab\)$/ });
    expect(link).toHaveAttribute("href", "https://tattooos.co/s/ink");
    expect(link).toHaveAttribute("target", "_blank");
    expect(link).toHaveAttribute("rel", "noopener noreferrer");
    expect(screen.getAllByRole("link")).toHaveLength(1);
    expect(box().querySelector("b")).toBeNull();
    expect(box()).toHaveTextContent("<b>bold</b> javascript:alert(1)");
  });

  it("wraps a word longer than the bubble", async () => {
    stored = [msg("m1", "them", "w".repeat(300))];
    renderThread();
    expect((await screen.findByText("w".repeat(300))).parentElement).toHaveClass("wrap-anywhere");
  });
});
