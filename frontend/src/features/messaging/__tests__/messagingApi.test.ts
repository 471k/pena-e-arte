import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { MESSAGE_PAGE_SIZE, messagesInOrder, messagingApi } from "../messagingApi";
import type { ChatMessageResponse, ConversationResponse } from "../messaging.types";

const message = (n: number): ChatMessageResponse => ({
  id: `m${n}`, conversationId: "c1", senderUserId: n % 2 ? "me" : "them", senderRole: "client", body: `Message ${n}`,
  createdAt: new Date(Date.UTC(2026, 10, 1, 8, n)).toISOString(), readAt: null,
});

/** The server: every message of the conversation, answered as the API does (the newest `take` before an id, oldest first). */
let stored: ChatMessageResponse[] = [];
let asked: string[] = [];
const server = setupServer(
  http.get("http://localhost/api/v1/conversations/c1/messages", ({ request }) => {
    const params = new URL(request.url).searchParams;
    asked.push(params.get("before") ?? "newest");
    const before = params.get("before");
    const until = before ? stored.findIndex((m) => m.id === before) : stored.length;
    return HttpResponse.json(stored.slice(Math.max(0, until - Number(params.get("take"))), until));
  }),
);
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
beforeEach(() => { asked = []; });
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

const makeStore = () => configureStore({
  reducer: { auth: () => ({ token: "fake" }), [messagingApi.reducerPath]: messagingApi.reducer },
  middleware: (gd) => gd().concat(messagingApi.middleware),
});
type Store = ReturnType<typeof makeStore>;

const thread = messagingApi.endpoints.getMessages;
const loaded = (store: Store) =>
  messagesInOrder(thread.select({ conversationId: "c1" })(store.getState()).data?.pages ?? []).map((m) => m.id);
const settled = async (store: Store) => { await Promise.all(store.dispatch(messagingApi.util.getRunningQueriesThunk())); };
const ids = (from: number, to: number) => Array.from({ length: to - from + 1 }, (_, i) => `m${from + i}`);

describe("getMessages, page by page", () => {
  it("asks for the messages before the oldest one it has, and shows them oldest first", async () => {
    stored = Array.from({ length: 45 }, (_, i) => message(i + 1));
    const store = makeStore();
    await store.dispatch(thread.initiate({ conversationId: "c1" }));
    expect(loaded(store)).toEqual(ids(16, 45));

    await store.dispatch(thread.initiate({ conversationId: "c1" }, { direction: "forward" }));

    expect(asked).toEqual(["newest", "m16"]);
    expect(loaded(store)).toEqual(ids(1, 45));
  });

  it("asks for nothing after a page that isn't full", async () => {
    stored = Array.from({ length: MESSAGE_PAGE_SIZE + 5 }, (_, i) => message(i + 1));
    const store = makeStore();
    await store.dispatch(thread.initiate({ conversationId: "c1" }));
    await store.dispatch(thread.initiate({ conversationId: "c1" }, { direction: "forward" }));
    await store.dispatch(thread.initiate({ conversationId: "c1" }, { direction: "forward" }));

    expect(asked).toEqual(["newest", "m6"]);
  });

  it("keeps the order and repeats nothing when a message arrives with two pages loaded", async () => {
    stored = Array.from({ length: 45 }, (_, i) => message(i + 1));
    const store = makeStore();
    await store.dispatch(thread.initiate({ conversationId: "c1" }));
    await store.dispatch(thread.initiate({ conversationId: "c1" }, { direction: "forward" }));
    asked = [];

    stored.push(message(46));
    store.dispatch(messagingApi.util.invalidateTags([{ type: "Messages", id: "c1" }]));
    await settled(store);

    expect(asked).toEqual(["newest", "m17"]);
    expect(loaded(store)).toEqual(ids(1, 46));
  });

  it("shows a message once when two pages hold it", () => {
    expect(messagesInOrder([[message(3), message(4)], [message(2), message(3)]]).map((m) => m.id)).toEqual(["m2", "m3", "m4"]);
  });
});

describe("what is shown before the refetch answers", () => {
  it("puts a sent message at the end of the newest page, once", async () => {
    stored = [message(1)];
    const store = makeStore();
    await store.dispatch(thread.initiate({ conversationId: "c1" }));
    server.use(
      http.post("http://localhost/api/v1/conversations/c1/messages", () => HttpResponse.json(message(2), { status: 201 })),
      // The refetch that follows never answers: only the server's answer to the send can put the message there.
      http.get("http://localhost/api/v1/conversations/c1/messages", () => new Promise<never>(() => {})),
    );

    await store.dispatch(messagingApi.endpoints.sendMessage.initiate({ conversationId: "c1", body: "Message 2" }));

    expect(loaded(store)).toEqual(["m1", "m2"]);
  });

  it("puts a new conversation into the list, once", async () => {
    const created = { id: "c9", otherDisplayName: "Ana Hoxha", lastMessageAt: null } as ConversationResponse;
    let lists = 0;
    server.use(
      http.get("http://localhost/api/v1/conversations", () => {
        lists += 1;
        return lists === 1 ? HttpResponse.json([]) : new Promise<never>(() => {});
      }),
      http.post("http://localhost/api/v1/conversations", () => HttpResponse.json(created)),
    );
    const store = makeStore();
    await store.dispatch(messagingApi.endpoints.getConversations.initiate());

    await store.dispatch(messagingApi.endpoints.createConversation.initiate({ recipientUserId: "u9" }));
    await store.dispatch(messagingApi.endpoints.createConversation.initiate({ recipientUserId: "u9" }));

    const list = messagingApi.endpoints.getConversations.select()(store.getState()).data;
    expect(list?.map((c) => c.id)).toEqual(["c9"]);
  });
});
