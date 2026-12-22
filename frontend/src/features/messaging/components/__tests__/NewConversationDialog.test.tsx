import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { messagingApi } from "../../messagingApi";
import { NewConversationDialog } from "../NewConversationDialog";
import type { ConversationContactResponse } from "../../messaging.types";
import { Role } from "@/shared/types/roles";

const CONTACTS: ConversationContactResponse[] = [
  { userId: "u2", role: "artist", displayName: "Marco Ink", avatarUrl: null, existingConversationId: "conv-1" },
  { userId: "u3", role: "owner", displayName: "Studio Owner", avatarUrl: null, existingConversationId: null },
];

let createConversationCalls = 0;

const server = setupServer(
  http.get("http://localhost/api/v1/conversations/contacts", () =>
    HttpResponse.json(CONTACTS),
  ),
  http.post("http://localhost/api/v1/conversations", () => {
    createConversationCalls += 1;
    return HttpResponse.json({
      id: "conv-2", otherUserId: "u3", otherRole: "owner", otherDisplayName: "Studio Owner",
      otherAvatarUrl: null, lastMessageAt: null, lastMessagePreview: null,
      lastMessageFromMe: false, unreadCount: 0, createdAt: "2026-08-01T00:00:00Z",
    });
  }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); createConversationCalls = 0; });
afterAll(() => server.close());

function makeStore() {
  return configureStore({
    reducer: { auth: authReducer, [messagingApi.reducerPath]: messagingApi.reducer },
    middleware: (gd) => gd().concat(messagingApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "client@test.com" }, token: "fake", tenantId: "t1", role: Role.Client } as any,
    },
  });
}

function renderDialog(onConversationSelected = vi.fn()) {
  render(
    <Provider store={makeStore()}>
      <NewConversationDialog open onOpenChange={vi.fn()} onConversationSelected={onConversationSelected} />
    </Provider>,
  );
  return { onConversationSelected };
}

describe("NewConversationDialog", () => {
  it("shows contacts from getContacts", async () => {
    renderDialog();

    expect(await screen.findByText("Marco Ink")).toBeInTheDocument();
    expect(await screen.findByText("Studio Owner")).toBeInTheDocument();
  });

  it("selecting a contact with an existing conversation navigates directly, without calling createConversation", async () => {
    const user = userEvent.setup();
    const { onConversationSelected } = renderDialog();

    await user.click(await screen.findByText("Marco Ink"));

    await waitFor(() => expect(onConversationSelected).toHaveBeenCalledWith("conv-1"));
    expect(createConversationCalls).toBe(0);
  });

  it("selecting a contact with no existing conversation calls createConversation", async () => {
    const user = userEvent.setup();
    const { onConversationSelected } = renderDialog();

    await user.click(await screen.findByText("Studio Owner"));

    await waitFor(() => expect(onConversationSelected).toHaveBeenCalledWith("conv-2"));
    expect(createConversationCalls).toBe(1);
  });
});

describe("NewConversationDialog: finding someone", () => {
  const person = (n: number, displayName = `Person ${n}`): ConversationContactResponse => ({
    userId: `p${n}`, role: "client", displayName, avatarUrl: null, existingConversationId: `conv-p${n}`,
  });
  const useContacts = (contacts: ConversationContactResponse[]) =>
    server.use(http.get("http://localhost/api/v1/conversations/contacts", () => HttpResponse.json(contacts)));
  const people = () => within(screen.getByRole("dialog", { name: "New message" })).getAllByRole("button")
    .map((b) => b.textContent).filter((name) => name !== "Close");

  it("starts in the search field and finds a name whatever its case and accents", async () => {
    const user = userEvent.setup();
    useContacts([person(1, "Besa Koçi"), person(2, "Ana Hoxha"), person(3, "KOCI Erlind")]);
    renderDialog();
    await screen.findByText("Ana Hoxha");
    expect(screen.getByRole("searchbox", { name: "Search by name" })).toHaveFocus();

    await user.keyboard("koci");
    expect(people()).toEqual(["Besa Koçi Client", "KOCI Erlind Client"]);
    expect(screen.getByRole("status")).toHaveTextContent("2 people found.");

    await user.keyboard("xx");
    expect(screen.getByText("No one matches that name.")).toBeInTheDocument();
    expect(screen.queryByText(/no one available/i)).not.toBeInTheDocument();
  });

  it("shows 50 at most, says so, and searches them all", async () => {
    const user = userEvent.setup();
    useContacts(Array.from({ length: 60 }, (_, i) => person(i + 1)));
    renderDialog();
    expect(await screen.findByText("Showing 50 of 60. Type a name to narrow it down.")).toBeInTheDocument();
    expect(people()).toHaveLength(50);

    await user.type(screen.getByRole("searchbox"), "person 60");
    expect(people()).toEqual(["Person 60 Client"]);
    expect(screen.queryByText(/^Showing/)).not.toBeInTheDocument();
  });

  it("says when the contacts can't be loaded, and tries again", async () => {
    const user = userEvent.setup();
    server.use(http.get("http://localhost/api/v1/conversations/contacts", () => new HttpResponse(null, { status: 500 }), { once: true }));
    renderDialog();

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Couldn't load your contacts.");
    expect(screen.queryByText(/no one available/i)).not.toBeInTheDocument();
    await user.click(within(alert).getByRole("button", { name: "Try again" }));

    expect(await screen.findByText("Marco Ink")).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
  });

  it("says that there is no one only when the list loaded and is empty", async () => {
    useContacts([]);
    renderDialog();
    expect(screen.getByTestId("contacts-loading")).toBeInTheDocument();
    expect(await screen.findByText("No one available to message yet.")).toBeInTheDocument();
  });

  it("on a touch screen the cursor isn't in the field, so the keyboard doesn't cover the list", async () => {
    vi.stubGlobal("matchMedia", (query: string) => ({
      matches: query === "(pointer: coarse)", media: query, addEventListener: () => {}, removeEventListener: () => {},
    }));
    renderDialog();
    await screen.findByText("Marco Ink");
    expect(screen.getByRole("heading", { name: "New message" })).toHaveFocus();
    vi.unstubAllGlobals();
  });
});
