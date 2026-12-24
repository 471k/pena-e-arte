import { describe, it, expect, vi, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { AppointmentStatus } from "@/features/appointments/appointment.types";
import { clientsApi } from "@/features/clients/clientsApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { Role } from "@/shared/types/roles";
import { messagingApi } from "../../messagingApi";
import type { ConversationClient, ConversationResponse } from "../../messaging.types";
import outboxReducer from "../../outboxSlice";
import { MessagesInboxPage } from "../MessagesInboxPage";

// MESSAGES-REST step 3 (22 Dec 2026): what staff see about a client beside their conversation.

const conv = (id: string, name: string, otherRole: string): ConversationResponse => ({
  id, otherUserId: `u-${id}`, otherRole, otherDisplayName: name, otherAvatarUrl: null,
  lastMessageAt: "2026-12-22T08:05:00Z", lastMessagePreview: "Hello", lastMessageFromMe: false,
  unreadCount: 0, createdAt: "2026-11-01T08:00:00Z",
});
const FULL: ConversationClient = {
  clientId: "client-1", firstName: "Ana", lastName: "Hoxha",
  nextAppointment: {
    id: "appt-1", startsAt: "2026-12-24T13:00:00Z", durationMinutes: 240, serviceName: "Full day", artistName: "Bora Demo",
    status: AppointmentStatus.Pending, depositAmount: 5000, currency: "ALL", depositState: "Not paid yet",
    consentState: "Signed", consentFormId: "form-1",
  },
  latestDesign: { id: "design-1", title: "Peony sleeve", status: "InReview", waitingOn: "Client" },
};

let answer: ConversationClient | null = FULL;
let asked: string[] = [];
let answerMay: Promise<void> | undefined;
const server = setupServer(
  http.get("http://localhost/api/v1/conversations/settings", () => HttpResponse.json({ photosEnabled: false })),
  http.get("http://localhost/api/v1/conversations", () => HttpResponse.json([conv("c1", "Ana Hoxha", "client"), conv("c2", "Marco Ink", "artist")])),
  http.get("http://localhost/api/v1/conversations/:id/messages", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/conversations/:id/client", async ({ params }) => {
    asked.push(String(params.id));
    await answerMay;
    return answer ? HttpResponse.json(answer) : new HttpResponse(null, { status: 500 });
  }),
  http.get("http://localhost/api/v1/clients/client-1/notes", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/studios/me", () => HttpResponse.json({ id: "t1", name: "Demo Studio", timezone: "Europe/Tirane" })),
);
beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => { answer = FULL; asked = []; answerMay = undefined; });
afterEach(() => { server.resetHandlers(); cleanup(); vi.unstubAllGlobals(); });
afterAll(() => server.close());

/** The page asks the window whether it is 1,280px wide (80rem); jsdom's own is 1,024px. */
const windowIs = (wide: boolean) => vi.stubGlobal("matchMedia", (query: string) => ({
  matches: wide && query === "(min-width: 80rem)", media: query, addEventListener: () => {}, removeEventListener: () => {},
}));

function renderInbox(role: Role = Role.Owner, at = "/messages?conversation=c1") {
  const store = configureStore({
    reducer: {
      auth: authReducer, outbox: outboxReducer, [messagingApi.reducerPath]: messagingApi.reducer,
      [clientsApi.reducerPath]: clientsApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer,
    },
    middleware: (gd) => gd().concat(messagingApi.middleware, clientsApi.middleware, studiosApi.middleware),
    // eslint-disable-next-line @typescript-eslint/no-explicit-any
    preloadedState: { auth: { user: { id: "me", email: "a@test.com" }, token: "fake", tenantId: "t1", role } as any },
  });
  const router = createMemoryRouter([{ path: "/messages", element: <MessagesInboxPage /> }], { initialEntries: [at] });
  render(<Provider store={store}><RouterProvider router={router} /></Provider>);
  return router;
}
const panel = () => screen.findByRole("complementary", { name: "About Ana Hoxha" });
const conversationIsOpen = (name = "Ana Hoxha") => screen.findByRole("textbox", { name: `Message to ${name}` });

describe("beside the conversation", () => {
  beforeEach(() => windowIs(true));

  it("shows the next appointment in the studio's time, the deposit, the design and the consent form, each with its link", async () => {
    renderInbox();
    const about = within(await panel());
    // 13:00 UTC is 14:00 in Tirana, whatever zone the tests run in.
    expect(await about.findByText(/24 Dec 2026, 14:00/)).toBeInTheDocument();
    expect(about.getByText("240 min · Full day · Bora Demo")).toBeInTheDocument();
    expect(about.getByText("Requested")).toBeInTheDocument();
    expect(about.getByText(/ALL.5,000 · Not paid yet/)).toBeInTheDocument();
    expect(about.getByText("Waiting on client")).toBeInTheDocument();
    expect(about.getByText("Signed")).toBeInTheDocument();
    expect(about.getAllByRole("link").map((a) => [a.textContent, a.getAttribute("href")])).toEqual([
      ["Open profile", "/clients/client-1"], ["Open appointment", "/appointments/appt-1"],
      ["Peony sleeve", "/designs/design-1"], ["Open form", "/forms/consent/form-1"],
    ]);
  });

  it("without an appointment, a design or the right to see the forms, those parts aren't there", async () => {
    answer = { ...FULL, nextAppointment: null, latestDesign: null };
    renderInbox(Role.Artist);
    const about = within(await panel());
    expect(await about.findByText("No appointment coming up.")).toBeInTheDocument();
    expect(about.getAllByRole("heading").map((h) => h.textContent)).toEqual(["Ana Hoxha", "Next appointment", "Team notes"]);
  });

  it("an artist whose client this isn't sees no consent form part at all", async () => {
    answer = { ...FULL, nextAppointment: { ...FULL.nextAppointment!, consentState: null, consentFormId: null } };
    renderInbox(Role.Artist);
    const about = within(await panel());
    expect(await about.findByText("Next appointment")).toBeInTheDocument();
    expect(about.queryByText("Consent form")).not.toBeInTheDocument();
  });

  it("nothing due is said without an amount, and a form that isn't there has no link", async () => {
    answer = { ...FULL, nextAppointment: { ...FULL.nextAppointment!, depositAmount: 0, depositState: "Nothing due", consentState: "Not signed yet", consentFormId: null } };
    renderInbox();
    const about = within(await panel());
    expect(await about.findByText("Nothing due")).toBeInTheDocument();
    expect(about.getByText("Not signed yet")).toBeInTheDocument();
    expect(about.queryByRole("link", { name: "Open form" })).not.toBeInTheDocument();
  });

  it("says when it can't be loaded, and tries again; the conversation doesn't wait for it", async () => {
    const user = userEvent.setup();
    answer = null;
    let release = () => {};
    answerMay = new Promise((resolve) => { release = resolve; });
    renderInbox();
    const about = within(await panel());
    expect(await about.findByTestId("client-panel-loading")).toBeInTheDocument();
    expect(await conversationIsOpen()).toBeEnabled();
    release();
    expect(await about.findByText("Couldn't load this client's details.")).toBeInTheDocument();

    answer = FULL;
    await user.click(about.getByRole("button", { name: "Try again" }));
    expect(await about.findByText("Next appointment")).toBeInTheDocument();
    expect(asked).toEqual(["c1", "c1"]);
  });

  it("\"Add a note\" under the message box puts the cursor in the panel's note field, each time, and only while it is asked", async () => {
    const user = userEvent.setup();
    const router = renderInbox();
    await conversationIsOpen();
    await user.click(screen.getByRole("button", { name: "Add a note" }));  // before the panel has loaded, perhaps
    const field = await screen.findByRole("textbox", { name: "New team note" });
    await waitFor(() => expect(field).toHaveFocus());
    await user.click(await conversationIsOpen());
    await user.click(screen.getByRole("button", { name: "Add a note" }));
    expect(field).toHaveFocus();

    await router.navigate("/messages");
    await waitFor(() => expect(field).not.toBeInTheDocument());
    await router.navigate("/messages?conversation=c1");
    expect(await screen.findByRole("textbox", { name: "New team note" })).not.toHaveFocus();
    await waitFor(() => expect(asked).toEqual(["c1", "c1"])); // so the second one doesn't arrive in the next test
  });

  it.each([
    ["a client", Role.Client, "/messages?conversation=c2", "Marco Ink"],
    ["somebody writing with a colleague", Role.Owner, "/messages?conversation=c2", "Marco Ink"],
  ])("isn't there for %s, and nothing is asked", async (_who, role, at, name) => {
    renderInbox(role, at);
    await conversationIsOpen(name);
    expect(screen.queryByRole("complementary", { name: /^About/ })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^About/ })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Add a note" })).not.toBeInTheDocument();
    expect(asked).toEqual([]);
  });
});

describe("on a window without the room", () => {
  beforeEach(() => windowIs(false));

  it("opens from the conversation's header, asks only then, and gives the focus back", async () => {
    const user = userEvent.setup();
    renderInbox();
    await conversationIsOpen();
    expect(screen.queryByRole("complementary", { name: "About Ana Hoxha" })).not.toBeInTheDocument();
    expect(asked).toEqual([]);

    const button = screen.getByRole("button", { name: "About Ana" });
    await user.click(button);
    const sheet = within(await screen.findByRole("dialog", { name: "About Ana Hoxha" }));
    expect(await sheet.findByRole("link", { name: "Open profile" })).toHaveAttribute("href", "/clients/client-1");

    await user.keyboard("{Escape}");
    await waitFor(() => expect(button).toHaveFocus());
  });

  it("\"Add a note\" opens the same with the cursor in the note field, and gets the focus back", async () => {
    const user = userEvent.setup();
    renderInbox();
    await conversationIsOpen();
    const button = screen.getByRole("button", { name: "Add a note" });
    await user.click(button);
    const sheet = within(await screen.findByRole("dialog", { name: "About Ana Hoxha" }));
    await waitFor(() => expect(sheet.getByRole("textbox", { name: "New team note" })).toHaveFocus());

    await user.keyboard("{Escape}");
    await waitFor(() => expect(button).toHaveFocus());
  });
});
