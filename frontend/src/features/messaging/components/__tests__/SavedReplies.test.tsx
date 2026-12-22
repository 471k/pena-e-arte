import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent, { type UserEvent } from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { studiosApi } from "@/features/studios/studiosApi";
import { Role } from "@/shared/types/roles";
import { messagingApi } from "../../messagingApi";
import type { ConversationResponse, SavedReply } from "../../messaging.types";
import outboxReducer from "../../outboxSlice";
import { ConversationThread } from "../ConversationThread";

// MESSAGES-REST step 3 (22 Dec 2026): the texts a studio's team keeps for messages it writes often.

const CONVERSATION: ConversationResponse = {
  id: "conv-1", otherUserId: "them", otherRole: "client", otherDisplayName: "Ana Hoxha", otherAvatarUrl: null,
  lastMessageAt: null, lastMessagePreview: null, lastMessageFromMe: false, unreadCount: 0, createdAt: "2026-12-01T08:00:00Z",
};
const PRICES: SavedReply = { id: "r1", title: "Price list", body: "From 5,000 lek.", canEdit: true };
const AFTERCARE: SavedReply = { id: "r2", title: "Pas tatuazhit: çfarë të bëni", body: "Keep it clean.", canEdit: false };

let replies: SavedReply[] = [];
let sent: unknown[] = [];
let refusal: { status: number; message?: string } | null = null;
const refused = () => (refusal ? HttpResponse.json({ message: refusal.message }, { status: refusal.status }) : null);
const server = setupServer(
  http.get("http://localhost/api/v1/conversations/settings", () => HttpResponse.json({ photosEnabled: false })),
  http.get("http://localhost/api/v1/conversations/conv-1/messages", () => HttpResponse.json([])),
  http.post("http://localhost/api/v1/conversations/conv-1/messages", async ({ request }) => { sent.push(await request.json()); return new HttpResponse(null, { status: 500 }); }),
  http.get("http://localhost/api/v1/saved-replies", () => refused() ?? HttpResponse.json(replies)),
  http.post("http://localhost/api/v1/saved-replies", async ({ request }) => {
    const no = refused();
    if (no) return no;
    const reply = { id: `r${replies.length + 1}`, canEdit: true, ...((await request.json()) as Pick<SavedReply, "title" | "body">) };
    replies = [...replies, reply];
    return HttpResponse.json(reply, { status: 201 });
  }),
  http.put("http://localhost/api/v1/saved-replies/:id", async ({ request, params }) => {
    const change = (await request.json()) as Pick<SavedReply, "title" | "body">;
    replies = replies.map((r) => (r.id === params.id ? { ...r, ...change } : r));
    return HttpResponse.json(replies.find((r) => r.id === params.id));
  }),
  http.delete("http://localhost/api/v1/saved-replies/:id", ({ params }) => {
    const no = refused();
    if (no) return no;
    replies = replies.filter((r) => r.id !== params.id);
    return new HttpResponse(null, { status: 204 });
  }),
);
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
beforeEach(() => { replies = [AFTERCARE, PRICES]; sent = []; refusal = null; });
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

async function renderThread(role: Role = Role.Artist) {
  const store = configureStore({
    reducer: { auth: authReducer, outbox: outboxReducer, [messagingApi.reducerPath]: messagingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer },
    middleware: (gd) => gd().concat(messagingApi.middleware, studiosApi.middleware),
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    preloadedState: { auth: { user: { id: "me", email: "a@test.com" }, token: "fake", tenantId: "t1", role } as any },
  });
  render(
    <Provider store={store}>
      <MemoryRouter><ConversationThread conversation={CONVERSATION} onBack={() => {}} onMarkUnread={() => {}} /></MemoryRouter>
    </Provider>,
  );
  await screen.findByText(/no messages yet/i);
  return userEvent.setup();
}
const box = () => screen.getByRole<HTMLTextAreaElement>("textbox", { name: "Message to Ana Hoxha", hidden: true });
const opener = () => screen.getByRole("button", { name: "Saved replies" });
async function open(user: UserEvent) {
  await user.click(opener());
  await screen.findByRole("button", { name: /^Price list/ });
}
const dialog = () => within(screen.getByRole("dialog"));

describe("SavedReplies", () => {
  it("puts the text in at the cursor, in place of what is selected, keeps the box's focus and sends nothing", async () => {
    const user = await renderThread();
    await user.type(box(), "Hi Ana! XXX See you.");
    box().setSelectionRange(8, 11);
    await open(user);
    await user.click(dialog().getByRole("button", { name: /^Price list/ }));

    await waitFor(() => expect(box()).toHaveFocus());
    expect(box()).toHaveValue("Hi Ana! From 5,000 lek. See you.");
    expect(box().selectionStart).toBe("Hi Ana! From 5,000 lek.".length);
    await user.keyboard(" Ok?");
    expect(box()).toHaveValue("Hi Ana! From 5,000 lek. Ok? See you.");
    expect(sent).toEqual([]);
  });

  it("doesn't put in a text that would pass 2,000 characters, and says why", async () => {
    replies = [{ ...PRICES, body: "b".repeat(1500) }];
    const user = await renderThread();
    await user.click(box());
    await user.paste("a".repeat(501));
    await open(user);
    await user.click(dialog().getByRole("button", { name: /^Price list/ }));

    expect(dialog().getByRole("alert")).toHaveTextContent('"Price list" doesn\'t fit: with the text already in the box, the message would pass 2,000 characters.');
    expect(box()).toHaveValue("a".repeat(501));

    // One character less, and it fits exactly.
    await user.keyboard("{Escape}");
    await waitFor(() => expect(opener()).toHaveFocus());
    await user.type(box(), "{Backspace}");
    await open(user);
    await user.click(dialog().getByRole("button", { name: /^Price list/ }));
    expect(box().value).toHaveLength(2000);
  });

  it("finds by title, without minding accents, and says when there is none", async () => {
    const user = await renderThread();
    await open(user);
    const search = dialog().getByRole("searchbox", { name: "Search by title" });
    expect(search).toHaveFocus();
    await user.type(search, "cfare te");
    expect(dialog().getAllByRole("listitem")).toHaveLength(1);
    expect(dialog().getByRole("button", { name: /^Pas tatuazhit/ })).toBeInTheDocument();
    await user.clear(search);
    await user.type(search, "zzz");
    expect(dialog().getByText("No saved reply has that title.")).toBeInTheDocument();
  });

  it("offers Edit and Delete only where the server allows it", async () => {
    const user = await renderThread();
    await open(user);
    expect(dialog().getByRole("button", { name: 'Edit "Price list"' })).toBeInTheDocument();
    expect(dialog().queryByRole("button", { name: /Edit "Pas tatuazhit/ })).not.toBeInTheDocument();
    expect(dialog().queryByRole("button", { name: /Delete "Pas tatuazhit/ })).not.toBeInTheDocument();
  });

  it("keeps the text in the box as a new reply", async () => {
    const user = await renderThread();
    await user.type(box(), "We open at ten.");
    await open(user);
    await user.click(dialog().getByRole("button", { name: "Save as reply" }));

    expect(screen.getByRole("dialog", { name: "New reply" })).toBeInTheDocument();
    expect(dialog().getByRole("textbox", { name: "Title" })).toHaveFocus();
    expect(dialog().getByRole("textbox", { name: "Text" })).toHaveValue("We open at ten.");
    await user.click(dialog().getByRole("button", { name: "Save" }));
    expect(await dialog().findByRole("alert")).toHaveTextContent("Give the reply a title.");

    await user.type(dialog().getByRole("textbox", { name: "Title" }), "Hours");
    await user.click(dialog().getByRole("button", { name: "Save" }));
    expect(await dialog().findByRole("button", { name: /^Hours/ })).toBeInTheDocument();
    expect(dialog().getByRole("heading", { name: "Saved replies" })).toHaveFocus();
    expect(box()).toHaveValue("We open at ten.");
  });

  it("edits one, and deletes one only after a confirmation that starts on Cancel", async () => {
    const user = await renderThread();
    await open(user);
    await user.click(dialog().getByRole("button", { name: 'Edit "Price list"' }));
    const title = dialog().getByRole("textbox", { name: "Title" });
    await user.clear(title);
    await user.type(title, "Prices 2027");
    await user.click(dialog().getByRole("button", { name: "Save" }));
    await user.click(await dialog().findByRole("button", { name: 'Delete "Prices 2027"' }));

    expect(screen.getByRole("dialog", { name: "Delete this reply?" })).toBeInTheDocument();
    expect(dialog().getByRole("button", { name: "Cancel" })).toHaveFocus();
    refusal = { status: 500 };
    await user.click(dialog().getByRole("button", { name: "Delete" }));
    expect(await dialog().findByRole("alert")).toHaveTextContent("Couldn't delete the reply. Try again.");
    refusal = null;
    await user.click(dialog().getByRole("button", { name: "Delete" }));
    await waitFor(() => expect(dialog().queryByText("Prices 2027")).not.toBeInTheDocument());
    expect(replies).toEqual([AFTERCARE]);
  });

  it("at fifty there is no New reply, and a refusal shows the server's reason", async () => {
    const reason = "You have 50 saved replies, the most a studio can keep. Delete one to add another.";
    replies = Array.from({ length: 50 }, (_, i) => ({ ...PRICES, id: `r${i}`, title: i === 0 ? "Price list" : `Reply ${i}` }));
    const user = await renderThread();
    await open(user);
    expect(dialog().getByText(reason)).toBeInTheDocument();
    expect(dialog().queryByRole("button", { name: "New reply" })).not.toBeInTheDocument();
    cleanup();

    // Somebody else added the fiftieth meanwhile.
    replies = [PRICES];
    const again = await renderThread();
    await open(again);
    await again.click(dialog().getByRole("button", { name: "New reply" }));
    await again.type(dialog().getByRole("textbox", { name: "Title" }), "One more");
    await again.type(dialog().getByRole("textbox", { name: "Text" }), "Text");
    refusal = { status: 409, message: reason };
    await again.click(dialog().getByRole("button", { name: "Save" }));
    expect(await dialog().findByRole("alert")).toHaveTextContent(reason);
    expect(dialog().getByRole("textbox", { name: "Title" })).toHaveValue("One more");
  });

  it("says when they can't be loaded, and when there is none", async () => {
    refusal = { status: 500 };
    const user = await renderThread();
    await user.click(opener());
    expect(await screen.findByText("Couldn't load your saved replies.")).toBeInTheDocument();
    refusal = null;
    replies = [];
    await user.click(dialog().getByRole("button", { name: "Try again" }));
    expect(await dialog().findByText(/^No saved replies yet/)).toBeInTheDocument();
    expect(dialog().getByRole("button", { name: "New reply" })).toBeInTheDocument();
  });

  it("isn't there for a client", async () => {
    await renderThread(Role.Client);
    expect(screen.queryByRole("button", { name: "Saved replies" })).not.toBeInTheDocument();
  });
});
