import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi, type MockInstance } from "vitest";
import { act, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent, { type UserEvent } from "@testing-library/user-event";
import { Provider } from "react-redux";
import { createMemoryRouter, RouterProvider } from "react-router-dom";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { store } from "@/app/store";
import { logout, setCredentials } from "@/features/auth/authSlice";
import { loadHelpContent, resetHelpContentForTests } from "@/features/help/loadHelpContent";
import { UNREADABLE_IMAGE_MESSAGE } from "@/shared/uploads/prepareImage";
import { FILE_TOO_LARGE_MESSAGE, MAX_UPLOAD_BYTES } from "@/shared/uploads/uploadLimits";
import { Role } from "@/shared/types/roles";
import { COOKIE_NOTICE_KEY } from "@/shared/utils/cookieNotice";
import { AssistantHost } from "../components/AssistantHost";
import { closeAssistant, openAssistant } from "../assistantWindow";
import type { SupportAnswer } from "../support.types";
import { asSheet } from "./asSheet";
import { COVERED, fakePictures, pictureFile, type FakePictures } from "./fakePictures";

// SUPPORT-ASSISTANT 17.3: a picture with a question to the assistant or a request to a person, with the app's own store.

const API = "http://localhost/api/v1";
const UPLOAD = "https://storage.test/upload";
const ANSWER: SupportAnswer = {
  id: "m1", outcome: "answered", reply: null, blocks: [{ kind: "paragraph", items: [[{ text: "That's the calendar.", bold: false, link: null }]] }], sources: [],
  suggestedRoute: null, suggestedTarget: null, handoff: false, teamOnly: false, offersStudio: false, createdAt: "2026-12-24T12:00:00Z",
};
let fake: FakePictures;
let sheet: MockInstance;
/** What left the browser, in order. */
let sent: { path: string; session: string | null; body: unknown }[] = [];
let uploads: number = 0;

const switches = (assistantEnabled: boolean, screenshotsEnabled: boolean) => () =>
  HttpResponse.json({ assistantEnabled, screenshotsEnabled, guestRequestsEnabled: true });
async function note(request: Request): Promise<void> {
  const text: string = await request.clone().text();
  sent.push({
    path: new URL(request.url).pathname.replace("/api/v1", ""), session: request.headers.get("X-Support-Session"),
    body: text.startsWith("{") ? JSON.parse(text) : text,
  });
}
const presign = (sessionToken: string | null) => async ({ request }: { request: Request }) => {
  await note(request);
  uploads += 1;
  return HttpResponse.json({ id: `picture-${uploads}`, uploadUrl: `${UPLOAD}/${uploads}`, sessionToken });
};
const answering = (body: object, status = 200) => async ({ request }: { request: Request }) => {
  await note(request);
  return HttpResponse.json(body, { status });
};

const server = setupServer(
  http.get(`${API}/support/config`, switches(true, true)),
  http.get(`${API}/support/guest/config`, switches(true, true)),
  http.post(`${API}/support/conversations`, () => HttpResponse.json({ id: "chat-1", sessionToken: null, greeting: "" }, { status: 201 })),
  http.post(`${API}/support/guest/conversations`, () => HttpResponse.json({ id: "chat-1", sessionToken: "visitor-token", greeting: "" }, { status: 201 })),
  http.post(`${API}/support/screenshots/presign`, presign(null)),
  http.post(`${API}/support/guest/screenshots/presign`, presign("visitor-token")),
  http.put(`${UPLOAD}/:n`, async ({ request }) => { await note(request); return new HttpResponse(null, { status: 200 }); }),
  http.post(`${API}/support/conversations/:id/messages`, answering(ANSWER)),
  http.post(`${API}/support/guest/conversations/:id/messages`, answering(ANSWER)),
  http.post(`${API}/support/requests`, answering({ id: "r1", reference: "SR-1", routedTo: "PlatformAdmin" }, 201)),
  http.post(`${API}/support/guest/requests`, answering({ id: "r1", reference: "SR-1", routedTo: "PlatformAdmin" }, 201)),
  http.get(`${API}/onboarding/tour-status`, () => HttpResponse.json({ hasCompletedTour: true })),
  http.get(`${API}/auth/my-studios`, () => HttpResponse.json([])),
  http.get(`${API}/feedback/mine`, () => HttpResponse.json([])),
  http.get(`${API}/support/requests/new-answers`, () => HttpResponse.json({ count: 0 })),
);

beforeAll(async () => {
  server.listen({ onUnhandledFrame: "error" });
  await Promise.all([import("../components/AssistantWindow"), loadHelpContent()]);
});
beforeEach(() => { sent = []; uploads = 0; fake = fakePictures(); sheet = asSheet(false); });
afterEach(() => {
  act(() => { closeAssistant(); store.dispatch(logout()); });
  server.resetHandlers();
  sheet.mockRestore();
  vi.restoreAllMocks();
  vi.unstubAllGlobals();
  sessionStorage.clear();
  localStorage.clear();
  resetHelpContentForTests();
});
afterAll(() => server.close());

async function open(role: Role | null = Role.Owner, view: "home" | "new-request" = "home"): Promise<UserEvent> {
  if (role) {
    store.dispatch(setCredentials({
      token: "t", refreshToken: "r", tenantId: "studio-1", role, user: { id: "u1", email: "a@example.com" }, remember: false,
    } as Parameters<typeof setCredentials>[0]));
  }
  const router = createMemoryRouter([{ path: "*", element: <AssistantHost tours={false} /> }], { initialEntries: ["/dashboard"] });
  render(<Provider store={store}><RouterProvider router={router} /></Provider>);
  act(() => openAssistant({ view }));
  return userEvent.setup();
}
const question = () => screen.findByRole("textbox", { name: "Ask me anything about the app" });
const picker = () => screen.findByLabelText<HTMLInputElement>("Add a screenshot", { selector: "input" });
const editor = () => screen.findByRole("dialog", { name: "Cover what's private" });

/** Ticks the box and adds the picture that is in the editor. */
async function finish(user: UserEvent): Promise<void> {
  const dialog = await editor();
  await user.click(within(dialog).getByRole("checkbox"));
  await user.click(within(dialog).getByRole("button", { name: "Add picture" }));
  await waitFor(() => expect(screen.queryByRole("dialog", { name: "Cover what's private" })).not.toBeInTheDocument());
}
async function addPicture(user: UserEvent): Promise<void> {
  await user.upload(await picker(), pictureFile());
  await finish(user);
}

describe("a picture with a question", () => {
  it("is uploaded covered, only when the question is sent, and stays beside it", async () => {
    const user = await open();
    await addPicture(user);
    expect(screen.getByRole("img", { name: "The picture that goes with your question" })).toBeInTheDocument();
    expect(sent).toEqual([]);

    await user.type(await question(), "What is this?{Enter}");
    expect(await screen.findByText("That's the calendar.")).toBeInTheDocument();
    expect(sent).toEqual([
      { path: "/support/screenshots/presign", session: null, body: { contentType: "image/webp", sizeBytes: COVERED.length } },
      { path: "/upload/1", session: null, body: COVERED },
      { path: "/support/conversations/chat-1/messages", session: null, body: { text: "What is this?", route: "/dashboard", screenshotId: "picture-1" } },
    ]);
    expect(screen.getByRole("img", { name: "The picture you sent" })).toBeInTheDocument();
    expect(screen.queryByRole("img", { name: "The picture that goes with your question" })).not.toBeInTheDocument();
  });

  it("needs words with it, can be taken off again, and there is one at a time", async () => {
    const user = await open();
    await addPicture(user);
    expect(screen.getByRole("button", { name: "Send" })).toBeDisabled();
    expect(screen.getByRole("button", { name: "Add a screenshot" })).toBeDisabled();
    await user.click(screen.getByRole("button", { name: "Remove the picture" }));
    expect(fake.revoked).toContain("blob:picture-2");
    expect(await question()).toHaveFocus();
    await user.keyboard("What is this?{Enter}");
    await screen.findByText("That's the calendar.");
    expect(sent.map((s) => s.path)).toEqual(["/support/conversations/chat-1/messages"]);
  });

  it("can be pasted or dropped, and a copied text stays a text", async () => {
    const user = await open();
    const field = await question();
    const clipboard = (text: string) => ({ clipboardData: { files: [pictureFile()], getData: () => text } });
    fireEvent.paste(field, clipboard("a cell of a table"));
    expect(screen.queryByRole("dialog", { name: "Cover what's private" })).not.toBeInTheDocument();
    fireEvent.paste(field, clipboard(""));
    await user.click(within(await editor()).getByRole("button", { name: "Cancel" }));

    fireEvent.drop(field, { dataTransfer: { types: ["Files"], files: [pictureFile(), pictureFile()] } });
    await finish(user);
    expect(screen.getByRole("alert")).toHaveTextContent("One at a time. Here's the first one.");
    expect(screen.getByRole("img", { name: "The picture that goes with your question" })).toBeInTheDocument();
  });

  it("that is no picture, or too large, is refused before anything else happens", async () => {
    await open();
    const drop = async (file: File) => fireEvent.drop(await question(), { dataTransfer: { types: ["Files"], files: [file] } });
    await drop(pictureFile("notes.pdf", "application/pdf"));
    expect(screen.getByRole("alert")).toHaveTextContent(UNREADABLE_IMAGE_MESSAGE);
    const large = pictureFile();
    Object.defineProperty(large, "size", { value: MAX_UPLOAD_BYTES + 1 });
    await drop(large);
    expect(screen.getByRole("alert")).toHaveTextContent(FILE_TOO_LARGE_MESSAGE);
    expect(screen.queryByRole("dialog", { name: "Cover what's private" })).not.toBeInTheDocument();
  });

  it("isn't uploaded twice when the question is tried again", async () => {
    server.use(http.post(`${API}/support/conversations/:id/messages`, answering({}, 500), { once: true }));
    const user = await open();
    await addPicture(user);
    await user.type(await question(), "What is this?{Enter}");
    await user.click(await screen.findByRole("button", { name: "Try again" }));
    await screen.findByText("That's the calendar.");
    expect(uploads).toBe(1);
  });

  it("whose first try was used up goes into a new chat, uploaded again", async () => {
    server.use(http.post(`${API}/support/conversations/:id/messages`, answering({}, 500), { once: true }));
    const user = await open();
    await addPicture(user);
    await user.type(await question(), "What is this?{Enter}");
    const again = await screen.findByRole("button", { name: "Try again" });
    server.use(http.post(`${API}/support/conversations/:id/messages`, answering({}, 404), { once: true }));
    await user.click(again);
    await screen.findByText("That's the calendar.");
    expect(sent.at(-1)?.body).toMatchObject({ screenshotId: "picture-2" });
  });

  it("that the server refuses can be left out", async () => {
    server.use(http.post(`${API}/support/conversations/:id/messages`, answering({}, 422), { once: true }));
    const user = await open();
    await addPicture(user);
    await user.type(await question(), "What is this?{Enter}");
    expect(await screen.findByText(/^I can't use that picture\./)).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Send it without the picture" }));
    await screen.findByText("That's the calendar.");
    expect(sent.at(-1)?.body).toEqual({ text: "What is this?", route: "/dashboard" });
    expect(screen.queryByRole("img", { name: "The picture you sent" })).not.toBeInTheDocument();
  });

  it("isn't kept after a new chat or signing out", async () => {
    const user = await open();
    await addPicture(user);
    await user.type(await question(), "What is this?{Enter}");
    await screen.findByText("That's the calendar.");
    await user.click(screen.getByRole("button", { name: "Start a new chat" }));
    expect(fake.revoked).toContain("blob:picture-2");
    await addPicture(user);
    act(() => { store.dispatch(logout()); });
    expect(fake.revoked).toContain("blob:picture-4");
  });

  it("Escape closes the editor and not the window under it", async () => {
    const user = await open();
    await user.upload(await picker(), pictureFile());
    await editor();
    await user.keyboard("{Escape}");
    await waitFor(() => expect(screen.queryByRole("dialog", { name: "Cover what's private" })).not.toBeInTheDocument());
    expect(screen.getByRole("dialog", { name: "TattooOS assistant" })).toBeInTheDocument();
    expect(fake.revoked).toEqual(["blob:picture-1"]);
  });

  it("isn't offered while pictures are switched off", async () => {
    server.use(http.get(`${API}/support/config`, switches(true, false)));
    await open();
    fireEvent.paste(await question(), { clipboardData: { files: [pictureFile()], getData: () => "" } });
    expect(screen.queryByRole("button", { name: "Add a screenshot" })).not.toBeInTheDocument();
    expect(screen.queryByRole("dialog", { name: "Cover what's private" })).not.toBeInTheDocument();
  });
});

describe("a picture with a request to a person", () => {
  const ticks = () => screen.getAllByRole("checkbox", { name: /^Send this picture with my request/ });
  const write = async (user: UserEvent) => {
    await user.selectOptions(await screen.findByLabelText("What's it about?"), "How the app works");
    await user.clear(screen.getByLabelText("Message"));
    await user.type(screen.getByLabelText("Message"), "What does this mean?");
  };
  const requests = () => sent.filter((s) => s.path.endsWith("/requests"));

  it("goes when its box is ticked, says how long it is kept, and works with the assistant off", async () => {
    server.use(http.get(`${API}/support/config`, switches(false, true)));
    const user = await open(Role.Owner, "new-request");
    await write(user);
    await addPicture(user);
    await addPicture(user);
    expect(ticks()).toHaveLength(2);
    expect(ticks()[0]).toBeChecked();
    expect(ticks()[0]).toHaveAccessibleName(expect.stringMatching(/It's kept for 12 months after the request is closed\.$/));
    await user.click(ticks()[1]);
    await user.click(screen.getByRole("button", { name: "Send message" }));
    await screen.findByText(/^Sent\./);
    expect(requests().map((r) => r.body)).toEqual([expect.objectContaining({ screenshotIds: ["picture-1"], conversationId: null })]);
    expect(uploads).toBe(1);
  });

  it("at most three", async () => {
    const user = await open(Role.Owner, "new-request");
    await screen.findByLabelText("Message");
    for (let i = 0; i < 3; i += 1) await addPicture(user);
    expect(screen.getByRole("button", { name: "Add a screenshot" })).toBeDisabled();
    fireEvent.drop(screen.getByLabelText("Message"), { dataTransfer: { types: ["Files"], files: [pictureFile()] } });
    expect(screen.getByRole("alert")).toHaveTextContent("Up to 3 pictures go with one request.");
    await user.click(ticks()[0]);
    expect(screen.getByRole("button", { name: "Add a screenshot" })).toBeEnabled();
  });

  it("from the chat is offered, but not ticked", async () => {
    const user = await open();
    await addPicture(user);
    await user.type(await question(), "What is this?{Enter}");
    await screen.findByText("That's the calendar.");
    act(() => openAssistant({ view: "new-request" }));
    await write(user);
    expect(ticks()).toHaveLength(1);
    expect(ticks()[0]).not.toBeChecked();
    await user.click(screen.getByRole("button", { name: "Send message" }));
    await screen.findByText(/^Sent\./);
    expect(requests()[0].body).not.toHaveProperty("screenshotIds");
  });

  it("that expired meanwhile is uploaded again", async () => {
    server.use(http.post(`${API}/support/requests`, answering({}, 404), { once: true }));
    const user = await open(Role.Owner, "new-request");
    await write(user);
    await addPicture(user);
    await user.click(screen.getByRole("button", { name: "Send message" }));
    await screen.findByText(/^Sent\./);
    expect(requests().map((r) => r.body)).toEqual([
      expect.objectContaining({ screenshotIds: ["picture-1"] }), expect.objectContaining({ screenshotIds: ["picture-2"] }),
    ]);
  });

  it("that can't be stored says so, and nothing is sent without it", async () => {
    server.use(http.put(`${UPLOAD}/:n`, () => new HttpResponse(null, { status: 403 }), { once: true }));
    const user = await open(Role.Owner, "new-request");
    await write(user);
    await addPicture(user);
    await user.click(screen.getByRole("button", { name: "Send message" }));
    expect(await screen.findByRole("alert")).toHaveTextContent(/didn't go through/);
    expect(requests()).toEqual([]);
    await user.click(screen.getByRole("button", { name: "Send message" }));
    expect(await screen.findByText(/^Sent\./)).toBeInTheDocument();
  });

  it.each([[true, "visitor-token"], [false, null]])(
    "from a visitor belongs to one session (notice accepted: %s), kept in the browser only after a yes", async (accepted, stored) => {
      if (accepted) localStorage.setItem(COOKIE_NOTICE_KEY, "accepted");
      const user = await open(null, "new-request");
      await user.type(await screen.findByLabelText("Message"), "What does this mean?");
      await user.type(screen.getByLabelText("Your email"), "visitor@example.test");
      await user.click(screen.getByRole("checkbox", { name: "We'll use this email only to answer this request" }));
      await addPicture(user);
      await addPicture(user);
      await user.click(screen.getByRole("button", { name: "Send message" }));
      await screen.findByText(/^Sent\./);
      expect(requests()).toEqual([{
        path: "/support/guest/requests", session: "visitor-token",
        body: expect.objectContaining({ screenshotIds: ["picture-1", "picture-2"], conversationId: null }),
      }]);
      expect(sent.filter((s) => s.path.endsWith("/presign")).at(-1)?.session).toBe("visitor-token");
      expect(sessionStorage.getItem("tattooos:support-session")).toBe(stored);
    });
});
