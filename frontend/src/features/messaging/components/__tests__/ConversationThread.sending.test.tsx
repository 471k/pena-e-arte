import { describe, it, expect, vi, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { fireEvent, render, screen, cleanup, waitFor } from "@testing-library/react";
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
import { messagingApi } from "../../messagingApi";
import outboxReducer from "../../outboxSlice";
import type { ChatMessageResponse, ConversationResponse } from "../../messaging.types";
import { ConversationThread } from "../ConversationThread";

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

const CONVERSATION: ConversationResponse = {
  id: "conv-1", otherUserId: "them", otherRole: "client", otherDisplayName: "Ana Hoxha", otherAvatarUrl: null,
  lastMessageAt: null, lastMessagePreview: null, lastMessageFromMe: false, unreadCount: 0, createdAt: "2026-12-01T08:00:00Z",
};

let stored: ChatMessageResponse[] = [];
/** How the server answers a request to send. "lost": the message is stored, but its answer never arrives. */
type Answer = "sent" | "failed" | "no connection" | "lost" | "refused" | "gone";
/** Requests to send, held until the test answers them. */
let held: { body: string; clientMessageId: string; answer: (how: Answer) => void }[] = [];
let gone = false;
const server = setupServer(
  http.get("http://localhost/api/v1/conversations/settings", () => HttpResponse.json({ photosEnabled: false })),
  http.get("http://localhost/api/v1/conversations/conv-1/messages", () =>
    (gone ? new HttpResponse(null, { status: 404 }) : HttpResponse.json(stored))),
  http.post("http://localhost/api/v1/conversations/conv-1/messages", async ({ request }) => {
    const { body, clientMessageId } = (await request.json()) as { body: string; clientMessageId: string };
    const how = await new Promise<Answer>((answer) => { held.push({ body, clientMessageId, answer }); });
    if (how === "failed") return new HttpResponse(null, { status: 500 });
    if (how === "no connection") return HttpResponse.error();
    if (how === "refused") return HttpResponse.json({ message: "The studio is suspended." }, { status: 403 });
    if (how === "gone") { gone = true; return new HttpResponse(null, { status: 404 }); }
    // The server keeps one message for an id, however often it is sent.
    let message = stored.find((m) => m.clientMessageId === clientMessageId);
    if (!message) {
      message = {
        id: `s${stored.length + 1}`, conversationId: "conv-1", senderUserId: "me", senderRole: "artist", body,
        createdAt: new Date().toISOString(), readAt: null, clientMessageId,
      };
      stored = [...stored, message];
    }
    return how === "lost" ? HttpResponse.error() : HttpResponse.json(message, { status: 201 });
  }),
);
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
beforeEach(() => { stored = []; held = []; gone = false; });
afterEach(() => { server.resetHandlers(); cleanup(); vi.clearAllMocks(); vi.unstubAllGlobals(); });
afterAll(() => server.close());

const makeStore = () => configureStore({
  reducer: { auth: authReducer, outbox: outboxReducer, [messagingApi.reducerPath]: messagingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer },
  middleware: (gd) => gd().concat(messagingApi.middleware, studiosApi.middleware),
  preloadedState: {
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    auth: { user: { id: "me", email: "a@test.com" }, token: "fake", tenantId: "t1", role: Role.Artist } as any,
  },
});

async function renderThread(store = makeStore()) {
  const view = render(
    <Provider store={store}>
      <MemoryRouter><ConversationThread conversation={CONVERSATION} onBack={() => {}} onMarkUnread={() => {}} /></MemoryRouter>
    </Provider>,
  );
  await waitFor(() => expect(screen.getByRole("region").textContent).toMatch(/no messages yet|start of your conversation|Not sent/i));
  return { ...view, store };
}
const composer = () => screen.getByRole<HTMLTextAreaElement>("textbox", { name: "Message to Ana Hoxha" });
const answer = async (n: number, how: Answer) => {
  await waitFor(() => expect(held.length).toBeGreaterThanOrEqual(n));
  held[n - 1].answer(how);
};
const bubbles = () => Array.from(screen.getByRole("region").querySelectorAll("p.whitespace-pre-wrap")).map((p) => p.textContent);

function useTouch() {
  vi.stubGlobal("matchMedia", (query: string) => ({
    matches: query === "(pointer: coarse)", media: query, addEventListener: () => {}, removeEventListener: () => {},
  }));
}

describe("ConversationThread: sending", () => {
  it("empties the box, keeps the cursor in it, and shows the message while it is on its way", async () => {
    const user = userEvent.setup();
    await renderThread();

    await user.type(composer(), "  See you at ten{Enter}");

    expect(composer()).toHaveValue("");
    expect(composer()).toHaveFocus();
    expect(composer()).toBeEnabled();
    expect(bubbles()).toEqual(["See you at ten Sending…"]);

    await answer(1, "sent");
    await waitFor(() => expect(bubbles()[0]).toMatch(/^See you at ten \d\d:\d\d$/));
    expect(bubbles()).toHaveLength(1);
    expect(composer()).toHaveFocus();
  });

  it("keeps the cursor in the box after a click on the button", async () => {
    const user = userEvent.setup();
    await renderThread();
    await user.type(composer(), "Hello");
    await user.click(screen.getByRole("button", { name: "Send message" }));

    expect(composer()).toHaveFocus();
    expect(screen.getByRole("button", { name: "Send message" })).toBeDisabled();
  });

  it("sends two quick messages one after the other, in order", async () => {
    const user = userEvent.setup();
    await renderThread();
    await user.type(composer(), "First{Enter}Second{Enter}");
    expect(bubbles()).toEqual(["First Sending…", "Second Sending…"]);
    await waitFor(() => expect(held).toHaveLength(1));

    await answer(1, "sent");
    await answer(2, "sent");

    await waitFor(() => expect(bubbles().join("|")).not.toContain("Sending"));
    expect(held.map((h) => h.body)).toEqual(["First", "Second"]);
    expect(stored.map((m) => m.body)).toEqual(["First", "Second"]);
    expect(bubbles()).toHaveLength(2);
  });

  it("sends its own id along, a new one for each message", async () => {
    const user = userEvent.setup();
    await renderThread();
    await user.type(composer(), "Same{Enter}Same{Enter}");
    await answer(1, "sent");
    await answer(2, "sent");
    await waitFor(() => expect(stored).toHaveLength(2));
    expect(held[0].clientMessageId).toMatch(/^[0-9a-f-]{36}$/);
    expect(held[1].clientMessageId).not.toBe(held[0].clientMessageId);
  });
});

describe("ConversationThread: a message that wasn't sent", () => {
  it.each(["failed", "no connection"] as const)("stays in place (%s), can be tried again with the same id, and is stored once", async (how) => {
    const user = userEvent.setup();
    await renderThread();
    await user.type(composer(), "First{Enter}Second{Enter}");
    await answer(1, how);
    await answer(2, "sent");

    // The later one still goes; the failed one stays where it was written, and the box is left alone.
    await waitFor(() => expect(bubbles()).toEqual([expect.stringMatching(/^First \d\d:\d\d$/), expect.stringMatching(/^Second \d\d:\d\d$/)]));
    expect(screen.getByText("Not sent")).toBeInTheDocument();
    expect(composer()).toHaveValue("");
    expect(toast.error).toHaveBeenCalledExactlyOnceWith("Message to Ana Hoxha not sent.", { id: "not-sent-conv-1", position: "top-center" });

    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(screen.getByRole("region")).toHaveFocus();
    expect(bubbles().at(-1)).toBe("First Sending…");
    await answer(3, "sent");
    await waitFor(() => expect(bubbles().join("|")).toMatch(/^Second [\d:]+\|First [\d:]+$/));
    expect(held[2].clientMessageId).toBe(held[0].clientMessageId);
    expect(stored.map((m) => m.body)).toEqual(["Second", "First"]);
    expect(screen.queryByText("Not sent")).not.toBeInTheDocument();
  });

  it("is not shown as unsent when it had arrived and only the answer was lost", async () => {
    const user = userEvent.setup();
    const { store } = await renderThread();
    await user.type(composer(), "Did you get this?{Enter}");
    await answer(1, "lost");

    await waitFor(() => expect(store.getState().outbox).toEqual([]));
    expect(bubbles()).toEqual([expect.stringMatching(/^Did you get this\? [\d:]+$/)]);
    expect(screen.queryByText("Not sent")).not.toBeInTheDocument();
  });

  it("with a reason from the server can only be deleted", async () => {
    const user = userEvent.setup();
    const { store } = await renderThread();
    await user.type(composer(), "Hello{Enter}");
    await answer(1, "refused");

    expect(await screen.findByText("Not sent: The studio is suspended.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Try again" })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Delete" }));
    expect(bubbles()).toEqual([]);
    expect(store.getState().outbox).toEqual([]);
    expect(screen.getByRole("region")).toHaveFocus();
  });

  it("goes with the conversation when that no longer exists", async () => {
    const user = userEvent.setup();
    const { store } = await renderThread();
    await user.type(composer(), "Hello{Enter}");
    await answer(1, "gone");

    expect(await screen.findByText("This conversation is no longer available.")).toBeInTheDocument();
    expect(store.getState().outbox).toEqual([]);
    expect(toast.error).toHaveBeenCalledExactlyOnceWith("Message to Ana Hoxha not sent. This conversation is no longer available.");
  });

  it("goes on being sent, and is still there, after the conversation was left", async () => {
    const user = userEvent.setup();
    const { store, unmount } = await renderThread();
    await user.type(composer(), "First{Enter}Second{Enter}");
    unmount();
    await answer(1, "failed");
    await answer(2, "sent");

    await waitFor(() => expect(store.getState().outbox).toEqual([expect.objectContaining({ body: "First", status: "unanswered" })]));
    expect(toast.error).toHaveBeenCalledExactlyOnceWith("Message to Ana Hoxha not sent.", { id: "not-sent-conv-1", position: "top-center" });
    await renderThread(store);
    expect(screen.getByText("Not sent")).toBeInTheDocument();
  });
});

describe("ConversationThread: the box", () => {
  it("doesn't send with the Enter that ends a composed character", async () => {
    await renderThread();
    fireEvent.change(composer(), { target: { value: "にほん" } });
    fireEvent.keyDown(composer(), { key: "Enter", isComposing: true });
    expect(composer()).toHaveValue("にほん");
    fireEvent.keyDown(composer(), { key: "Enter" });
    expect(composer()).toHaveValue("");
  });

  it("on a touch screen Return adds a line, and the hint about it is gone", async () => {
    useTouch();
    const user = userEvent.setup();
    await renderThread();

    await user.type(composer(), "One{Enter}Two");

    expect(composer()).toHaveValue("One\nTwo");
    expect(composer()).toHaveAttribute("rows", "1");
    expect(composer()).not.toHaveAccessibleDescription();
    expect(screen.queryByText(/Enter sends/)).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Send message" }));
    expect(bubbles()).toEqual(["One\nTwo Sending…"]);
  });

  it("counts from 1,800 characters", async () => {
    await renderThread();
    fireEvent.change(composer(), { target: { value: "x".repeat(1799) } });
    expect(screen.queryByText(/of 2,000/)).not.toBeInTheDocument();
    fireEvent.change(composer(), { target: { value: "x".repeat(1800) } });
    expect(screen.getByText("1,800 of 2,000")).toBeInTheDocument();
    expect(composer()).toHaveAccessibleDescription("Enter sends · Shift+Enter adds a new line 1,800 of 2,000");
  });
});
