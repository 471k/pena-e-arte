import { describe, it, expect, vi, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { act, cleanup, fireEvent, render, screen, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { studiosApi } from "@/features/studios/studiosApi";
import { Role } from "@/shared/types/roles";
import { messagingApi } from "../../messagingApi";
import outboxReducer from "../../outboxSlice";
import type { ChatMessageResponse, ConversationResponse } from "../../messaging.types";
import { ConversationThread } from "../ConversationThread";
import { UnsentMessagesGuard } from "../UnsentMessagesGuard";

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));
// The real one runs in a browser: messages-photos.spec.ts, with a photo that carries a place.
const { prepareImage } = vi.hoisted(() => ({ prepareImage: vi.fn() }));
vi.mock("@/shared/uploads/prepareImage", () => ({ prepareImage, UNREADABLE_IMAGE_MESSAGE: "We couldn’t read this picture." }));

const API = "http://localhost/api/v1/conversations";
const CONVERSATION: ConversationResponse = {
  id: "conv-1", otherUserId: "them", otherRole: "client", otherDisplayName: "Ana Demo", otherAvatarUrl: null,
  lastMessageAt: null, lastMessagePreview: null, lastMessageFromMe: false, unreadCount: 0, createdAt: "2026-12-01T08:00:00Z",
};
const message = (id: string, more: Partial<ChatMessageResponse> = {}): ChatMessageResponse => ({
  id, conversationId: "conv-1", senderUserId: "them", senderRole: "client", body: "", createdAt: "2026-12-22T09:00:00Z", readAt: "2026-12-22T09:01:00Z", ...more,
});
const photo = (id: string, url = `https://storage.test/${id}?signed=1`) => ({ id, url, width: 800, height: 600 });

let photosEnabled: boolean;
let stored: ChatMessageResponse[];
let reads: number;
let sent: { body: string; clientMessageId: string; photos?: { url: string; width: number; height: number }[] }[];
let uploads: string[];
let uploadUrlStatus: number;
let storageWorks: boolean;
const server = setupServer(
  http.get(`${API}/settings`, () => HttpResponse.json({ photosEnabled })),
  http.get(`${API}/conv-1/messages`, () => { reads += 1; return HttpResponse.json(stored); }),
  http.post(`${API}/conv-1/read`, () => new HttpResponse(null, { status: 204 })),
  http.post(`${API}/conv-1/photos/upload-url`, async ({ request }) => {
    if (uploadUrlStatus !== 200) return HttpResponse.json({ message: "Photos in messages aren't available yet." }, { status: uploadUrlStatus });
    const { contentType } = (await request.json()) as { contentType: string };
    const n = uploads.push(contentType);
    return HttpResponse.json({ uploadUrl: `https://storage.test/put/${n}`, publicUrl: `https://private.test/${n}.jpg` });
  }),
  http.put("https://storage.test/put/:n", () => new HttpResponse(null, { status: storageWorks ? 200 : 503 })),
  http.post(`${API}/conv-1/messages`, async ({ request }) => {
    const body = (await request.json()) as (typeof sent)[number];
    sent.push(body);
    const photos = body.photos?.map((p, i) => ({ id: `p${i + 1}`, url: `${p.url}?signed=1`, width: p.width, height: p.height }));
    const answer = message(`s${sent.length}`, { senderUserId: "me", senderRole: "artist", body: body.body, clientMessageId: body.clientMessageId, photoCount: photos?.length });
    stored = [...stored, { ...answer, photos }];
    return HttpResponse.json(answer, { status: 201 });
  }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
beforeEach(() => {
  photosEnabled = true; stored = []; reads = 0; sent = []; uploads = []; uploadUrlStatus = 200; storageWorks = true;
  prepareImage.mockImplementation((file: File) => (file.name === "broken.jpg"
    ? Promise.reject(new Error("We couldn’t read this picture."))
    : Promise.resolve(new File(["small"], "picture.jpg", { type: "image/jpeg" }))));
  vi.stubGlobal("createImageBitmap", () => Promise.resolve({ width: 2048, height: 1536, close: () => {} }));
  let n = 0;
  vi.spyOn(URL, "createObjectURL").mockImplementation(() => `blob:preview-${++n}`);
  vi.spyOn(URL, "revokeObjectURL").mockImplementation(() => {});
});
afterEach(() => { cleanup(); server.resetHandlers(); vi.restoreAllMocks(); vi.unstubAllGlobals(); });
afterAll(() => server.close());

async function renderThread() {
  const store = configureStore({
    reducer: { auth: authReducer, outbox: outboxReducer, [messagingApi.reducerPath]: messagingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer },
    middleware: (gd) => gd().concat(messagingApi.middleware, studiosApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "me", email: "a@test.com" }, token: "fake", tenantId: "t1", role: Role.Artist } as any,
    },
  });
  const view = render(
    <Provider store={store}>
      <MemoryRouter>
        <UnsentMessagesGuard />
        <ConversationThread conversation={CONVERSATION} onBack={() => {}} onMarkUnread={() => {}} />
      </MemoryRouter>
    </Provider>,
  );
  await waitFor(() => expect(thread().textContent).toMatch(/no messages yet|start of your conversation/i));
  return { ...view, store };
}
const thread = () => screen.getByRole("region", { name: "Messages with Ana Demo" });
const photoButton = () => screen.findByRole("button", { name: "Add photos" });
const sendButton = () => screen.getByRole("button", { name: "Send message" });
const chosen = () => screen.queryAllByRole("button", { name: /^Remove photo/ }).length;
const files = (n: number) => Array.from({ length: n }, (_, i) => new File(["original"], `IMG_${i}.jpg`, { type: "image/jpeg" }));
async function choose(...picked: File[]) {
  await photoButton();
  fireEvent.change(document.querySelector("input[type=file]")!, { target: { files: picked } });
  await waitFor(() => expect(screen.getByRole("button", { name: "Add photos" })).toHaveAttribute("aria-busy", "false"));
}

describe("choosing photos", () => {
  it("has no button where the studio's messages don't take photos, and photos already sent still open", async () => {
    photosEnabled = false;
    stored = [message("m1", { photoCount: 1, photos: [photo("a")] })];
    await renderThread();
    expect(screen.queryByRole("button", { name: "Add photos" })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Open photo 1 of 1 from Ana Demo" }));
    expect(screen.getByRole("dialog", { name: "Photo 1 of 1 from Ana Demo" })).toBeInTheDocument();
  });

  it("takes pictures only, several at once, and lets a phone offer its photos as well as its camera", async () => {
    await renderThread();
    await photoButton();
    const input = document.querySelector("input[type=file]")!;
    expect(input).toHaveAttribute("accept", "image/jpeg,image/png,image/webp");
    expect(input).toHaveAttribute("multiple");
    expect(input).not.toHaveAttribute("capture");
  });

  it("shows them above the box, and one can be removed", async () => {
    await renderThread();
    expect(sendButton()).toBeDisabled();
    await choose(...files(2));
    expect(chosen()).toBe(2);
    expect(sendButton()).toBeEnabled();
    expect(prepareImage).toHaveBeenCalledWith(expect.any(File), { maxEdge: 2048, quality: 0.85, keepTransparency: "never" });

    await userEvent.click(screen.getByRole("button", { name: "Remove photo 1" }));
    expect(chosen()).toBe(1);
    expect(URL.revokeObjectURL).toHaveBeenCalledExactlyOnceWith("blob:preview-1");
    expect(await photoButton()).toHaveFocus();
    expect(uploads).toEqual([]);
  });

  it("keeps the first six and says why", async () => {
    await renderThread();
    await choose(...files(5));
    await choose(...files(2));
    expect(chosen()).toBe(6);
    expect(screen.getByRole("alert")).toHaveTextContent("You can send up to 6 photos at a time.");
  });

  it("refuses a picture it can't read, and never falls back to the file as it was", async () => {
    await renderThread();
    await choose(new File(["x"], "broken.jpg", { type: "image/jpeg" }), ...files(1));
    expect(screen.getByRole("alert")).toHaveTextContent("We couldn’t read this picture.");
    expect(chosen()).toBe(1);
  });

  it("lets go of them when the conversation is left", async () => {
    const { unmount } = await renderThread();
    await choose(...files(2));
    unmount();
    expect(URL.revokeObjectURL).toHaveBeenCalledTimes(2);
  });
});

describe("sending photos", () => {
  it("uploads each and sends them in order, without a word if there is none", async () => {
    await renderThread();
    await choose(...files(2));
    await userEvent.click(sendButton());
    expect(chosen()).toBe(0);
    expect(within(thread()).getByRole("button", { name: "Open photo 2 of 2 from you" })).toBeInTheDocument();

    await waitFor(() => expect(sent).toHaveLength(1));
    expect(uploads).toEqual(["image/jpeg", "image/jpeg"]);
    expect(sent[0]).toMatchObject({ body: "", photos: [
      { url: "https://private.test/1.jpg", width: 2048, height: 1536 }, { url: "https://private.test/2.jpg", width: 2048, height: 1536 },
    ] });
    // From the server now; and at no moment "no longer kept", though its first answer doesn't say where they are.
    await waitFor(() => expect(thread().querySelector("img")).toHaveAttribute("src", "https://private.test/1.jpg?signed=1"));
    expect(URL.revokeObjectURL).toHaveBeenCalledTimes(2);
  });

  it("a photo whose place isn't known yet is a grey square, not one that is gone", async () => {
    stored = [message("m1", { photoCount: 2, photos: null })];
    await renderThread();
    expect(thread()).not.toHaveTextContent("no longer kept");
    expect(thread()).toHaveTextContent("2 photos");
  });

  it("one that can't be uploaded is a message that wasn't sent, and Try again uploads it again", async () => {
    storageWorks = false;
    await renderThread();
    await choose(...files(1));
    await userEvent.type(screen.getByRole("textbox"), "Look{Enter}");
    await screen.findByText("Not sent");
    expect(sent).toEqual([]);

    storageWorks = true;
    await userEvent.click(screen.getByRole("button", { name: "Try again" }));
    await waitFor(() => expect(sent).toHaveLength(1));
    expect(uploads).toHaveLength(2);
    expect(sent[0]).toMatchObject({ body: "Look", photos: [{ url: "https://private.test/2.jpg" }] });
    await waitFor(() => expect(screen.queryByText("Not sent")).not.toBeInTheDocument());
  });

  it("what the server refuses says why and can only be deleted", async () => {
    uploadUrlStatus = 422;
    await renderThread();
    await choose(...files(1));
    await userEvent.click(sendButton());
    expect(await screen.findByText("Not sent: Photos in messages aren't available yet.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Try again" })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole("button", { name: "Delete" }));
    expect(URL.revokeObjectURL).toHaveBeenCalledExactlyOnceWith("blob:preview-1");
  });
});

describe("photos in a conversation", () => {
  it("open whole, move with the arrow keys, and give the focus back", async () => {
    const user = userEvent.setup();
    stored = [message("m1", { body: "Three of them", photoCount: 3, photos: [photo("a"), photo("b"), photo("c")] })];
    await renderThread();
    await user.click(screen.getByRole("button", { name: "Open photo 2 of 3 from Ana Demo" }));

    const shown = () => within(screen.getByRole("dialog")).getByRole("img").getAttribute("alt");
    expect(shown()).toBe("Photo 2 of 3 from Ana Demo");
    await user.keyboard("{ArrowRight}");
    expect(shown()).toBe("Photo 3 of 3 from Ana Demo");
    await user.keyboard("{ArrowRight}");
    expect(shown()).toBe("Photo 1 of 3 from Ana Demo");
    await user.click(screen.getByRole("button", { name: "Previous photo" }));
    expect(shown()).toBe("Photo 3 of 3 from Ana Demo");
    await user.keyboard("{Escape}");
    await waitFor(() => expect(screen.getByRole("button", { name: "Open photo 3 of 3 from Ana Demo" })).toHaveFocus());
  });

  it("keep their address while it works, ask once for a new one, and then say that they can't be loaded", async () => {
    stored = [message("m1", { photoCount: 1, photos: [photo("a")] })];
    const { store } = await renderThread();
    const picture = () => thread().querySelector("img");

    stored = [message("m1", { photoCount: 1, photos: [photo("a", "https://storage.test/a?signed=2")] })];
    act(() => { store.dispatch(messagingApi.util.invalidateTags([{ type: "Messages", id: "conv-1" }])); });
    await waitFor(() => expect(messagingApi.endpoints.getMessages.select({ conversationId: "conv-1" })(store.getState()).data?.pages[0][0].photos?.[0].url)
      .toBe("https://storage.test/a?signed=2"));
    expect(picture()).toHaveAttribute("src", "https://storage.test/a?signed=1");

    stored = [message("m1", { photoCount: 1, photos: [photo("a", "https://storage.test/a?signed=3")] })];
    fireEvent.error(picture()!);
    await waitFor(() => expect(picture()).toHaveAttribute("src", "https://storage.test/a?signed=3"));
    expect(reads).toBe(3);

    fireEvent.error(picture()!);
    await waitFor(() => expect(thread()).toHaveTextContent("Couldn't load this photo."));
    expect(reads).toBe(3);
  });

  it("say that they are no longer kept", async () => {
    stored = [message("m1", { body: "One", photoCount: 1, photos: [] }), message("m2", { body: "Two of three", photoCount: 3, photos: [photo("a")] })];
    await renderThread();
    expect(screen.getByText("This photo is no longer kept. Photos in messages are deleted after 12 months.")).toBeInTheDocument();
    expect(screen.getByText("These photos are no longer kept. Photos in messages are deleted after 12 months.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Open photo 1 of 1 from Ana Demo" })).toBeInTheDocument();
  });

  it("are announced when they arrive without text", async () => {
    stored = [message("m1", { body: "Hello" })];
    const { store } = await renderThread();
    stored = [...stored, message("m2", { photoCount: 2, photos: [photo("a"), photo("b")] })];
    act(() => { store.dispatch(messagingApi.util.invalidateTags([{ type: "Messages", id: "conv-1" }])); });
    await waitFor(() => expect(screen.getAllByRole("status").map((s) => s.textContent?.trim())).toContain("Ana Demo: 2 photos"));
  });
});
