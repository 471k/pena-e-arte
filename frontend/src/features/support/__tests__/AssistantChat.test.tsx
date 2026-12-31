import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi, type MockInstance } from "vitest";
import { act, render, screen, waitFor, within } from "@testing-library/react";
import userEvent, { type UserEvent } from "@testing-library/user-event";
import { Provider } from "react-redux";
import { createMemoryRouter, Outlet, RouterProvider, useLocation } from "react-router-dom";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { store } from "@/app/store";
import { logout, setCredentials } from "@/features/auth/authSlice";
import { SUPPORT_REPLIES } from "@/features/help/supportReplies.generated";
import { loadHelpContent, resetHelpContentForTests } from "@/features/help/loadHelpContent";
import { Role } from "@/shared/types/roles";
import { COOKIE_NOTICE_ACCEPTED_EVENT, COOKIE_NOTICE_KEY } from "@/shared/utils/cookieNotice";
import { AssistantHost } from "../components/AssistantHost";
import { closeAssistant, openAssistant } from "../assistantWindow";
import { stopShowingForTests } from "../showOnPage";
import type { SupportAnswer } from "../support.types";
import { asSheet } from "./asSheet";

// SUPPORT-ASSISTANT 16.2: the conversation in the help window, with the app's own store.

const API = "http://localhost/api/v1";
const CLIENT_ID = "7f3a1c52-0000-4000-8000-000000000001";
interface Sent { url: string; session: string | null; body: unknown }
let sent: Sent[] = [];
let sheet: MockInstance;

const line = (text: string, link: string | null = null) => ({ text, bold: false, link });
const answer = (more: Partial<SupportAnswer> = {}): SupportAnswer => ({
  id: "m1", outcome: "answered", reply: null, blocks: [{ kind: "paragraph", items: [[line("Open the list and pick New Client.")]] }],
  sources: [{ articleId: "owner-clients-add", title: "Add a client manually" }], suggestedRoute: null, suggestedTarget: null, handoff: false, teamOnly: false,
  offersStudio: false, createdAt: "2026-12-24T12:00:00Z", ...more,
});
const fixed = (reply: string, text: string, more: Partial<SupportAnswer> = {}): SupportAnswer =>
  answer({ outcome: "fixed-reply", reply, sources: [], blocks: [{ kind: "paragraph", items: [[line(text)]] }], ...more });

const config = (assistantEnabled: boolean) => () => HttpResponse.json({ assistantEnabled, screenshotsEnabled: false, guestRequestsEnabled: false });
/** Answers in turn; the last one stays. */
const answers = (...replies: Array<SupportAnswer | (() => Response | Promise<Response>)>) => {
  let next = 0;
  return async ({ request }: { request: Request }) => {
    sent.push({ url: new URL(request.url).pathname, session: request.headers.get("X-Support-Session"), body: await request.json() });
    const reply = replies[Math.min(next++, replies.length - 1)];
    return typeof reply === "function" ? reply() : HttpResponse.json(reply);
  };
};
const status = (code: number) => () => new HttpResponse(JSON.stringify({ title: "x" }), { status: code });

const server = setupServer(
  http.get(`${API}/support/config`, config(true)),
  http.get(`${API}/support/guest/config`, config(true)),
  http.post(`${API}/support/conversations`, () => HttpResponse.json({ id: "chat-1", sessionToken: null, greeting: "" }, { status: 201 })),
  http.post(`${API}/support/conversations/:id/messages`, answers(answer())),
  http.get(`${API}/onboarding/tour-status`, () => HttpResponse.json({ hasCompletedTour: true })),
  http.get(`${API}/auth/my-studios`, () => HttpResponse.json([])),
  http.get(`${API}/feedback/mine`, () => HttpResponse.json([])),
  http.get(`${API}/support/requests/new-answers`, () => HttpResponse.json({ count: 0 })),
  http.post(`${API}/help/search-log`, () => new HttpResponse(null, { status: 204 })),
);

beforeAll(async () => {
  server.listen({ onUnhandledFrame: "error" });
  // Loaded beforehand, so no test pays for the first import.
  await Promise.all([import("../components/AssistantWindow"), loadHelpContent()]);
});
beforeEach(() => { sent = []; sheet = asSheet(false); });
afterEach(() => {
  act(() => { closeAssistant(); store.dispatch(logout()); });
  server.resetHandlers();
  sheet.mockRestore();
  vi.restoreAllMocks();
  sessionStorage.clear();
  localStorage.clear();
  resetHelpContentForTests();
});
afterAll(() => server.close());

function Page() {
  const { pathname, search } = useLocation();
  return <><p data-testid="address">{pathname + search}</p><button type="button" data-support-target="add-client">New Client</button><Outlet /></>;
}

async function open(role: Role | null = Role.Owner, address = "/dashboard"): Promise<UserEvent> {
  if (role) {
    store.dispatch(setCredentials({
      token: "t", refreshToken: "r", tenantId: "studio-1", role, user: { id: "u1", email: "a@example.com" }, remember: false,
    } as Parameters<typeof setCredentials>[0]));
  }
  const router = createMemoryRouter([{ path: "*", element: <><Page /><AssistantHost tours={false} /></> }], { initialEntries: [address] });
  render(<Provider store={store}><RouterProvider router={router} /></Provider>);
  act(() => openAssistant());
  return userEvent.setup();
}
const chat = () => screen.findByRole("dialog", { name: "TattooOS assistant" });
const box = () => screen.findByRole("textbox", { name: "Ask me anything about the app" });
async function askFor(user: UserEvent, text: string): Promise<void> {
  await user.type(await box(), `${text}{Enter}`);
}

describe("opening", () => {
  it.each([["off", config(false)], ["an error", status(500)], ["not there", status(404)]])(
    "%s: the window is the articles, with no word about AI", async (_, handler) => {
      server.use(http.get(`${API}/support/config`, handler));
      await open();
      const help = await screen.findByRole("dialog", { name: "Help" });
      expect(await within(help).findByRole("tab", { name: "All articles" })).toBeInTheDocument();
      expect(help).not.toHaveTextContent(/\bAI\b|Browse articles|Chats are deleted/);
      expect(within(help).queryByRole("textbox")).not.toBeInTheDocument();
    });

  it("while it asks, it shows that it is loading, not the articles for a moment", async () => {
    let release: () => void = () => undefined;
    server.use(http.get(`${API}/support/config`, async () => { await new Promise<void>((r) => { release = r; }); return config(true)(); }));
    await open();
    expect(await screen.findByRole("dialog", { name: "Help" })).toBeInTheDocument();
    expect(screen.queryByRole("tab", { name: "All articles" })).not.toBeInTheDocument();
    release();
    expect(await chat()).toBeInTheDocument();
  });

  it("an answer that takes too long means the articles, and a late yes changes nothing under the person's hand", async () => {
    let release: () => void = () => undefined;
    server.use(http.get(`${API}/support/config`, async () => { await new Promise<void>((r) => { release = r; }); return config(true)(); }));
    await open();
    expect(await screen.findByRole("tab", { name: "All articles" }, { timeout: 5_000 })).toBeInTheDocument();
    release();
    await waitFor(() => expect(Object.values(store.getState().supportApi.queries).at(-1)?.status).toBe("fulfilled"));
    expect(screen.getByRole("dialog", { name: "Help" })).toBeInTheDocument();
    act(() => closeAssistant());
    act(() => openAssistant());
    expect(await chat()).toBeInTheDocument();
  });

  it("an article asked for from outside is there at once, and the way back leads to the chat", async () => {
    server.use(http.get(`${API}/support/config`, async () => { await new Promise((r) => setTimeout(r, 300)); return config(true)(); }));
    const user = await open();
    act(() => openAssistant({ view: "articles", articleId: "owner-clients-add" }));
    expect(await screen.findByRole("heading", { name: "Add a client manually" })).toBeInTheDocument();
    await user.click(await screen.findByRole("button", { name: "Back to the chat" }));
    expect(await chat()).toBeInTheDocument();
  });

  it("on: says that it is an AI, offers questions, keeps a person and the articles in sight, and takes the focus into the box", async () => {
    await open();
    const window = await chat();
    expect(within(window).getByText("AI")).toBeInTheDocument();
    expect(within(window).getByRole("log")).toHaveTextContent(SUPPORT_REPLIES.greeting);
    const questions = await within(window).findByRole("list", { name: "Questions to start with" });
    expect(within(questions).getAllByRole("button")).toHaveLength(4);
    expect(within(window).getByRole("button", { name: "Talk to a person" })).toBeInTheDocument();
    expect(within(window).getByRole("button", { name: "Browse articles" })).toBeInTheDocument();
    expect(window).toHaveTextContent("AI can get things wrong. Chats are deleted after 7 days.");
    await waitFor(async () => expect(await box()).toHaveFocus());
  });
});

describe("a conversation", () => {
  it("waits visibly, then shows the answer, its article and the thumbs", async () => {
    let release: () => void = () => undefined;
    server.use(http.post(`${API}/support/conversations/:id/messages`, answers(async () => {
      await new Promise<void>((r) => { release = r; });
      return HttpResponse.json(answer());
    })));
    const user = await open();
    await askFor(user, "how do i add a client");

    const log = await screen.findByRole("log");
    expect(within(log).getByText("how do i add a client")).toBeInTheDocument();
    expect(within(log).getByText("Looking that up…")).toBeInTheDocument();
    expect(await box()).toHaveValue("");
    // A second question waits for the first one's answer, but can be written.
    await user.type(await box(), "next");
    expect(screen.getByRole("button", { name: "Send" })).toBeDisabled();

    await waitFor(() => expect(sent).toHaveLength(1));
    release();
    expect(await within(log).findByText("Open the list and pick New Client.")).toBeInTheDocument();
    expect(within(log).queryByText("Looking that up…")).not.toBeInTheDocument();
    expect(within(log).getByRole("button", { name: "Helpful" })).toHaveAttribute("aria-pressed", "false");
    expect(within(log).getByRole("button", { name: "Not helpful" })).toBeInTheDocument();
    expect(await box()).toHaveValue("next");
  });

  it("Enter sends, Shift+Enter starts a new line, and an empty question goes nowhere", async () => {
    const user = await open();
    await user.type(await box(), "   {Enter}");
    expect(sent).toEqual([]);
    await user.clear(await box());
    await user.type(await box(), "one{Shift>}{Enter}{/Shift}two{Enter}");
    await waitFor(() => expect(sent.map((s) => (s.body as { text: string }).text)).toEqual(["one\ntwo"]));
  });

  it("the page goes along as the router's pattern, never with an id", async () => {
    const user = await open(Role.Owner, `/clients/${CLIENT_ID}?tab=${CLIENT_ID}`);
    await askFor(user, "what is this page");
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0].body).toEqual({ text: "what is this page", route: "/clients/:id" });
    expect(JSON.stringify(sent)).not.toContain(CLIENT_ID);
  });

  it("a suggested question is sent as it stands", async () => {
    const user = await open();
    const questions = await screen.findByRole("list", { name: "Questions to start with" });
    const first = within(questions).getAllByRole("button")[0];
    const text = first.textContent!;
    await user.click(first);
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(sent[0].body).toMatchObject({ text });
    expect(screen.queryByRole("list", { name: "Questions to start with" })).not.toBeInTheDocument();
  });

  it("the article opens in the window, and the way back finds the chat as it was", async () => {
    const user = await open();
    await askFor(user, "how do i add a client");
    await user.click(await screen.findByRole("button", { name: "Add a client manually" }));
    expect(await screen.findByRole("heading", { name: "Add a client manually" })).toBeInTheDocument();
    expect(screen.getByRole("dialog", { name: "Help" })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Back to the chat" }));
    expect(await screen.findByText("Open the list and pick New Client.")).toBeInTheDocument();
  });

  it("is still there after closing the window, also when the answer came while it was closed", async () => {
    let release: () => void = () => undefined;
    server.use(http.post(`${API}/support/conversations/:id/messages`, answers(async () => {
      await new Promise<void>((r) => { release = r; });
      return HttpResponse.json(answer());
    })));
    const user = await open();
    await askFor(user, "how do i add a client");
    await waitFor(() => expect(sent).toHaveLength(1));
    act(() => closeAssistant());
    release();
    await waitFor(() => expect(store.getState().supportChat.exchanges[0].answer).not.toBeNull());
    act(() => openAssistant());
    expect(await screen.findByText("Open the list and pick New Client.")).toBeInTheDocument();
  });

  it("Start a new chat begins a new one on the server", async () => {
    let started = 0;
    server.use(http.post(`${API}/support/conversations`, () => HttpResponse.json({ id: `chat-${++started}`, sessionToken: null, greeting: "" }, { status: 201 })));
    const user = await open();
    await askFor(user, "one");
    await screen.findByText("Open the list and pick New Client.");
    await askFor(user, "two");
    await waitFor(() => expect(sent).toHaveLength(2));
    await user.click(await screen.findByRole("button", { name: "Start a new chat" }));
    expect(screen.queryByText("one")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Start a new chat" })).not.toBeInTheDocument();
    await askFor(user, "three");
    await waitFor(() => expect(sent.map((s) => s.url.split("/").at(-2))).toEqual(["chat-1", "chat-1", "chat-2"]));
  });

  it("a chat the server has deleted goes on in a new one, without the person noticing", async () => {
    let started = 0;
    server.use(
      http.post(`${API}/support/conversations`, () => HttpResponse.json({ id: `chat-${++started}`, sessionToken: null, greeting: "" }, { status: 201 })),
      http.post(`${API}/support/conversations/:id/messages`, answers(answer({ blocks: [] }), status(404), answer())),
    );
    const user = await open();
    await askFor(user, "one");
    await waitFor(() => expect(store.getState().supportChat.exchanges[0].answer).not.toBeNull());
    await askFor(user, "two");
    expect(await screen.findByText("Open the list and pick New Client.")).toBeInTheDocument();
    expect(sent.map((s) => s.url.split("/").at(-2))).toEqual(["chat-1", "chat-1", "chat-2"]);
  });

  it("nobody else sees it: signing out clears it, and what was said is kept in one place of the store only", async () => {
    const user = await open();
    await askFor(user, "a question only i know");
    await screen.findByText("Open the list and pick New Client.");
    const { supportChat, ...rest } = store.getState();
    expect(JSON.stringify(supportChat)).toContain("a question only i know");
    expect(JSON.stringify(rest)).not.toContain("a question only i know");
    act(() => { store.dispatch(logout()); });
    expect(JSON.stringify(store.getState())).not.toContain("a question only i know");
    expect(JSON.stringify([Object.values(localStorage), Object.values(sessionStorage)])).not.toContain("a question only i know");
  });

  it("the thumbs send the vote, can be changed, and go back when it didn't arrive", async () => {
    const votes: unknown[] = [];
    let ok = true;
    server.use(http.post(`${API}/support/messages/:id/feedback`, async ({ request, params }) => {
      votes.push([params.id, await request.json()]);
      return new HttpResponse(null, { status: ok ? 204 : 500 });
    }));
    const user = await open();
    await askFor(user, "how do i add a client");
    const yes = await screen.findByRole("button", { name: "Helpful" });
    const no = screen.getByRole("button", { name: "Not helpful" });
    await user.click(yes);
    expect(yes).toHaveAttribute("aria-pressed", "true");
    await user.click(yes);
    await waitFor(() => expect(votes).toEqual([["m1", { helpful: true }]]));
    ok = false;
    await user.click(no);
    await waitFor(() => expect(votes).toHaveLength(2));
    await waitFor(() => expect(yes).toHaveAttribute("aria-pressed", "true"));
    expect(no).toHaveAttribute("aria-pressed", "false");
  });
});

describe("Show me", () => {
  const offer = answer({ suggestedRoute: "/clients", suggestedTarget: "add-client" });
  beforeEach(() => {
    HTMLButtonElement.prototype.getClientRects = () => [new DOMRect(0, 0, 10, 10)] as unknown as DOMRectList;
  });
  afterEach(() => {
    stopShowingForTests();
    delete (HTMLButtonElement.prototype as Partial<HTMLButtonElement>).getClientRects;
  });

  it("goes to the page and outlines the control, with the window beside it", async () => {
    server.use(http.post(`${API}/support/conversations/:id/messages`, answers(offer)));
    const user = await open();
    await askFor(user, "how do i add a client");
    await user.click(await screen.findByRole("button", { name: "Show me" }));
    expect(screen.getByTestId("address")).toHaveTextContent("/clients");
    await waitFor(() => expect(document.querySelector('[data-support-target="add-client"]')).toHaveAttribute("data-support-shown"));
  });

  it("typing yes does the same", async () => {
    server.use(http.post(`${API}/support/conversations/:id/messages`,
      answers(offer, fixed("showMe", "Here you go.", { suggestedRoute: "/clients", suggestedTarget: "add-client" }))));
    const user = await open();
    await askFor(user, "how do i add a client");
    await screen.findByRole("button", { name: "Show me" });
    await askFor(user, "yes");
    await waitFor(() => expect(screen.getByTestId("address")).toHaveTextContent("/clients"));
    expect(await screen.findByText("Here you go.")).toBeInTheDocument();
  });

  it("on a phone the window goes first", async () => {
    sheet.mockRestore();
    sheet = asSheet(true);
    server.use(http.post(`${API}/support/conversations/:id/messages`, answers(offer)));
    const user = await open();
    await askFor(user, "how do i add a client");
    await user.click(await screen.findByRole("button", { name: "Show me" }));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
    expect(screen.getByTestId("address")).toHaveTextContent("/clients");
  });

  it("isn't offered for an address that is no page", async () => {
    server.use(http.post(`${API}/support/conversations/:id/messages`, answers(answer({ suggestedRoute: "//evil.example" }))));
    const user = await open();
    await askFor(user, "x");
    await screen.findByText("Open the list and pick New Client.");
    expect(screen.queryByRole("button", { name: "Show me" })).not.toBeInTheDocument();
  });
});

describe("replies that aren't from the articles", () => {
  const NO_ANSWER = "Hmm, I don't have a good answer for that one, and I'd rather not guess. Want me to pass it to a person?";
  it.each([
    ["a fixed reply", fixed("smallTalkHello", "Hey! What can I help you with?"), false],
    ["no answer", fixed("noAnswer", NO_ANSWER, { outcome: "no-answer", handoff: true }), true],
    ["a sensitive reply", fixed("tier1Medical", "That needs a doctor, not an app.", { outcome: "escalated", handoff: true }), true],
    ["the studio's limit", fixed("quotaStudio", "Your studio has used up this month's questions for me.", { outcome: "quota-blocked", handoff: true }), true],
    ["the ceiling", fixed("quotaEveryone", "I've answered all I can this month.", { outcome: "quota-blocked", handoff: true }), true],
    ["a visitor's limit", fixed("quotaGuest", "I can't take more questions right now.", { outcome: "quota-blocked", handoff: true }), true],
  ])("%s: its words, no thumbs, no article, and a person when it offers one", async (_, reply, handsOver) => {
    server.use(http.post(`${API}/support/conversations/:id/messages`, answers(reply)));
    const user = await open();
    await askFor(user, "x");
    const log = await screen.findByRole("log");
    expect(await within(log).findByText(reply.blocks[0].items[0][0].text)).toBeInTheDocument();
    expect(within(log).queryByRole("button", { name: "Helpful" })).not.toBeInTheDocument();
    expect(log).not.toHaveTextContent("From:");
    if (!handsOver) {
      expect(within(log).queryByRole("button")).not.toBeInTheDocument();
      return;
    }
    await user.click(within(log).getByRole("button", { name: "Send it to a person" }));
    expect(await screen.findByRole("dialog", { name: "Talk to a person" })).toBeInTheDocument();
  });

  it("asking for a person opens the request at once", async () => {
    server.use(http.post(`${API}/support/conversations/:id/messages`, answers(fixed("handoff", "Sure.", { outcome: "escalated", handoff: true }))));
    const user = await open(Role.Client);
    await askFor(user, "i want a person");
    expect(await screen.findByRole("dialog", { name: "Talk to a person" })).toBeInTheDocument();
  });
});

describe("when it doesn't work", () => {
  it("an error offers another try with the same question, and a person", async () => {
    server.use(http.post(`${API}/support/conversations/:id/messages`, answers(status(500), answer())));
    const user = await open();
    await askFor(user, "how do i add a client");
    expect(await screen.findByText(SUPPORT_REPLIES.error)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Send it to a person" })).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByText("Open the list and pick New Client.")).toBeInTheDocument();
    expect(screen.queryByText(SUPPORT_REPLIES.error)).not.toBeInTheDocument();
    expect(sent.map((s) => (s.body as { text: string }).text)).toEqual(["how do i add a client", "how do i add a client"]);
    expect(screen.getAllByText("how do i add a client")).toHaveLength(1);
  });

  it("offline says so, and tries again when asked", async () => {
    const online = vi.spyOn(navigator, "onLine", "get").mockReturnValue(false);
    server.use(http.post(`${API}/support/conversations/:id/messages`, answers(() => HttpResponse.error(), answer())));
    const user = await open();
    await askFor(user, "x");
    expect(await screen.findByText(SUPPORT_REPLIES.offline)).toBeInTheDocument();
    online.mockReturnValue(true);
    await user.click(screen.getByRole("button", { name: "Try again" }));
    expect(await screen.findByText("Open the list and pick New Client.")).toBeInTheDocument();
  });

  it("a full chat offers a new one", async () => {
    server.use(http.post(`${API}/support/conversations/:id/messages`, answers(status(422))));
    const user = await open();
    await askFor(user, "x");
    expect(await screen.findByText("This chat is full. Start a new one to keep going.")).toBeInTheDocument();
    const log = screen.getByRole("log");
    await user.click(within(log).getByRole("button", { name: "Start a new chat" }));
    expect(screen.queryByText("x")).not.toBeInTheDocument();
    expect(await box()).toHaveFocus();
  });

  it("switched off meanwhile, the window turns into the articles", async () => {
    const user = await open();
    await box();
    server.use(
      http.get(`${API}/support/config`, config(false)),
      http.post(`${API}/support/conversations`, status(404)),
    );
    await askFor(user, "x");
    expect(await screen.findByRole("tab", { name: "All articles" })).toBeInTheDocument();
    expect(screen.queryByText(/\bAI\b/)).not.toBeInTheDocument();
  });
});

describe("a visitor", () => {
  const accept = () => act(() => {
    localStorage.setItem(COOKIE_NOTICE_KEY, "accepted");
    window.dispatchEvent(new Event(COOKIE_NOTICE_ACCEPTED_EVENT));
  });
  const visitorRoutes = () => {
    const starts: Array<string | null> = [];
    server.use(
      http.post(`${API}/support/guest/conversations`, ({ request }) => {
        starts.push(request.headers.get("X-Support-Session"));
        return HttpResponse.json({ id: "guest-chat", sessionToken: starts.length === 1 ? "secret-token" : null, greeting: "" }, { status: 201 });
      }),
      http.post(`${API}/support/guest/conversations/:id/messages`, answers(answer({ sources: [] }))),
    );
    return starts;
  };

  it("gets the articles and one line until the cookie notice is accepted, then the chat", async () => {
    await open(null, "/pricing");
    expect(await screen.findByText("Accept the cookie notice to chat.")).toBeInTheDocument();
    expect(await screen.findByRole("tab", { name: "All articles" })).toBeInTheDocument();
    expect(sessionStorage).toHaveLength(0);
    accept();
    expect(await chat()).toBeInTheDocument();
    expect(sessionStorage).toHaveLength(0);
  });

  it("accepting while an article is open doesn't take the article away", async () => {
    const user = await open(null, "/pricing");
    await user.click((await within(await screen.findByRole("tabpanel")).findAllByRole("button"))[0]);
    const title = document.querySelector("[data-article-title]")!.textContent!;
    accept();
    expect(screen.getByRole("heading", { name: title })).toBeInTheDocument();
  });

  it("sends its token in a header, keeps it for this tab only, and uses it for the next chat too", async () => {
    const starts = visitorRoutes();
    localStorage.setItem(COOKIE_NOTICE_KEY, "accepted");
    const user = await open(null, "/pricing");
    await askFor(user, "what does it cost");
    await screen.findByText("Open the list and pick New Client.");
    expect(sent).toEqual([{
      url: "/api/v1/support/guest/conversations/guest-chat/messages", session: "secret-token", body: { text: "what does it cost", route: "/pricing" },
    }]);
    expect(Object.values(sessionStorage)).toEqual(["secret-token"]);
    expect(Object.values(localStorage)).toEqual(["accepted"]);

    await user.click(screen.getByRole("button", { name: "Start a new chat" }));
    await askFor(user, "again");
    await waitFor(() => expect(starts).toEqual([null, "secret-token"]));
  });

  it("asking for a person doesn't take a visitor off the page; the button does", async () => {
    visitorRoutes();
    server.use(http.post(`${API}/support/guest/conversations/:id/messages`, answers(fixed("handoff", "Sure.", { outcome: "escalated", handoff: true }))));
    localStorage.setItem(COOKIE_NOTICE_KEY, "accepted");
    const user = await open(null, "/book");
    await askFor(user, "a person please");
    const button = await screen.findByRole("button", { name: "Send it to a person" });
    expect(screen.getByTestId("address")).toHaveTextContent("/book");
    await user.click(button);
    expect(screen.getByTestId("address")).toHaveTextContent("/contact");
  });

  it("with a form in the window, asking for a person opens it with the question they had", async () => {
    visitorRoutes();
    server.use(
      http.get(`${API}/support/guest/config`, () => HttpResponse.json({ assistantEnabled: true, screenshotsEnabled: false, guestRequestsEnabled: true })),
      http.post(`${API}/support/guest/conversations/:id/messages`, answers(
        fixed("noAnswer", "Hmm.", { outcome: "no-answer", handoff: true }), fixed("handoff", "Sure.", { outcome: "escalated", handoff: true }))),
    );
    localStorage.setItem(COOKIE_NOTICE_KEY, "accepted");
    const user = await open(null, "/book");
    await askFor(user, "what colour is the moon");
    await screen.findByText("Hmm.");
    await askFor(user, "a person please");
    expect(await screen.findByLabelText("Message")).toHaveValue("what colour is the moon");
    expect(screen.getByTestId("address")).toHaveTextContent("/book");
  });
});
