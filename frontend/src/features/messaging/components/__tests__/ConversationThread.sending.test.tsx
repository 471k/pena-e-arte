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
import type { ChatMessageResponse, ConversationResponse } from "../../messaging.types";
import { ConversationThread } from "../ConversationThread";

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

const CONVERSATION: ConversationResponse = {
  id: "conv-1", otherUserId: "them", otherRole: "client", otherDisplayName: "Ana Hoxha", otherAvatarUrl: null,
  lastMessageAt: null, lastMessagePreview: null, lastMessageFromMe: false, unreadCount: 0, createdAt: "2026-12-01T08:00:00Z",
};

let stored: ChatMessageResponse[] = [];
/** Requests to send, held until the test answers them: "sent" or "failed". */
let held: { body: string; answer: (how: "sent" | "failed") => void }[] = [];
const server = setupServer(
  http.get("http://localhost/api/v1/conversations/conv-1/messages", () => HttpResponse.json(stored)),
  http.post("http://localhost/api/v1/conversations/conv-1/messages", async ({ request }) => {
    const { body } = (await request.json()) as { body: string };
    const how = await new Promise<"sent" | "failed">((answer) => { held.push({ body, answer }); });
    if (how === "failed") return new HttpResponse(null, { status: 500 });
    const message: ChatMessageResponse = {
      id: `s${stored.length + 1}`, conversationId: "conv-1", senderUserId: "me", senderRole: "artist", body,
      createdAt: new Date().toISOString(), readAt: null,
    };
    stored = [...stored, message];
    return HttpResponse.json(message, { status: 201 });
  }),
);
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
beforeEach(() => { stored = []; held = []; });
afterEach(() => { server.resetHandlers(); cleanup(); vi.clearAllMocks(); vi.unstubAllGlobals(); });
afterAll(() => server.close());

async function renderThread() {
  const store = configureStore({
    reducer: { auth: authReducer, [messagingApi.reducerPath]: messagingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer },
    middleware: (gd) => gd().concat(messagingApi.middleware, studiosApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "me", email: "a@test.com" }, token: "fake", tenantId: "t1", role: Role.Artist } as any,
    },
  });
  const view = render(
    <Provider store={store}>
      <MemoryRouter><ConversationThread conversation={CONVERSATION} onBack={() => {}} /></MemoryRouter>
    </Provider>,
  );
  await screen.findByText(/no messages yet/i);
  return view;
}
const composer = () => screen.getByRole<HTMLTextAreaElement>("textbox", { name: "Message to Ana Hoxha" });
const answer = async (n: number, how: "sent" | "failed") => {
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

  it("gives a failed message back in front of what was typed since", async () => {
    const user = userEvent.setup();
    await renderThread();
    await user.type(composer(), "Are you free on Friday?{Enter}");
    await user.type(composer(), "Or Saturday");
    await answer(1, "failed");

    await waitFor(() => expect(composer()).toHaveValue("Are you free on Friday?\nOr Saturday"));
    expect(bubbles()).toEqual([]);
    expect(toast.error).toHaveBeenCalledExactlyOnceWith("Your message to Ana Hoxha wasn't sent. It's back in the box.");
  });

  it("never sends the second of two when the first one failed: both come back, in order", async () => {
    const user = userEvent.setup();
    await renderThread();
    await user.type(composer(), "First{Enter}Second{Enter}");
    await answer(1, "failed");

    await waitFor(() => expect(composer()).toHaveValue("First\nSecond"));
    expect(held).toHaveLength(1);
    expect(toast.error).toHaveBeenCalledExactlyOnceWith("Your last 2 messages to Ana Hoxha weren't sent. They're back in the box.");
  });

  it("doesn't speak of the box when the conversation was closed meanwhile", async () => {
    const user = userEvent.setup();
    const { unmount } = await renderThread();
    await user.type(composer(), "Hello{Enter}");
    await waitFor(() => expect(held).toHaveLength(1));
    unmount();
    await answer(1, "failed");

    await waitFor(() => expect(toast.error).toHaveBeenCalledExactlyOnceWith("Your message to Ana Hoxha wasn't sent."));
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
