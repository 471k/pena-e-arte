import { afterAll, afterEach, beforeAll, beforeEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { filesApi } from "@/shared/api/filesApi";
import { studiosApi, type StudioPublicPage } from "@/features/studios/studiosApi";
import { PublicPageCard } from "@/features/studios/components/PublicPageCard";
import { FILE_TOO_LARGE_MESSAGE, MAX_UPLOAD_BYTES } from "@/shared/uploads/uploadLimits";

// jsdom can't open or draw a picture: prepareImage.test.ts covers the helper, and here it hands back a small file.
const prepare = vi.fn();
vi.mock("@/shared/uploads/prepareImage", () => ({
  UNREADABLE_IMAGE_MESSAGE: "We couldn’t read this picture. Try a JPEG, PNG or WebP.",
  prepareImage: (...args: unknown[]) => prepare(...args),
}));

const toastSuccess = vi.fn();
const toastError = vi.fn();
vi.mock("sonner", () => ({ toast: { success: (m: string) => toastSuccess(m), error: (m: string) => toastError(m) } }));

vi.mock("@/features/billing/useSubscriptionGuard", () => ({
  useSubscriptionGuard: () => ({ isReadOnly: false, status: "Active" }),
}));

const API = "http://localhost/api/v1";
const EMPTY: StudioPublicPage = { slug: "ink-house", description: null, coverImageUrl: null, logoUrl: null };
const FULL: StudioPublicPage = {
  slug: "ink-house", description: "Fine line and blackwork.", coverImageUrl: "https://cdn.test/old-cover.jpg", logoUrl: "https://cdn.test/old-logo.png",
};

let page: StudioPublicPage = EMPTY;
let presigned: { objectKey: string; contentType: string; sizeBytes: number }[] = [];
let uploads: string[] = [];
let saves: Omit<StudioPublicPage, "slug">[] = [];

const server = setupServer(
  http.get(`${API}/studios/me/public-page`, () => HttpResponse.json(page)),
  http.put(`${API}/studios/me/public-page`, async ({ request }) => {
    const body = await request.json() as Omit<StudioPublicPage, "slug">;
    saves.push(body);
    page = { slug: page.slug, ...body };
    return HttpResponse.json(page);
  }),
  http.post(`${API}/files/presign`, async ({ request }) => {
    const body = await request.json() as (typeof presigned)[number];
    presigned.push(body);
    const name = body.objectKey.split("/").pop();
    return HttpResponse.json({ uploadUrl: `https://upload.test/${name}`, publicUrl: `https://cdn.test/new-${name}` });
  }),
  http.put("https://upload.test/:key", ({ params }) => { uploads.push(String(params.key)); return new HttpResponse(null, { status: 200 }); }),
);

const revoked = vi.fn();
beforeAll(() => {
  server.listen({ onUnhandledRequest: "error" });
  let n = 0;
  Object.defineProperty(URL, "createObjectURL", { value: () => `blob:picked-${++n}`, configurable: true });
  Object.defineProperty(URL, "revokeObjectURL", { value: (url: string) => revoked(url), configurable: true });
});
beforeEach(() => {
  page = EMPTY; presigned = []; uploads = []; saves = [];
  prepare.mockImplementation((file: File) => Promise.resolve(new File(["small"], "picture.png", { type: file.type })));
});
afterEach(() => { server.resetHandlers(); cleanup(); vi.clearAllMocks(); });
afterAll(() => server.close());

function renderCard() {
  const store = configureStore({
    reducer: {
      auth: authReducer, ui: uiReducer,
      [studiosApi.reducerPath]: studiosApi.reducer, [filesApi.reducerPath]: filesApi.reducer,
    },
    middleware: (gd) => gd().concat(studiosApi.middleware, filesApi.middleware),
  });
  render(<Provider store={store}><PublicPageCard /></Provider>);
}

const png = (name = "logo.png") => new File(["original"], name, { type: "image/png" });
const button = (name: string) => screen.getByRole("button", { name });
const description = () => screen.getByRole("textbox", { name: "Description" });

describe("PublicPageCard", () => {
  it("shows a skeleton, then what is saved: both pictures, the text and its count, and a link to the page", async () => {
    page = FULL;
    renderCard();
    expect(screen.getByTestId("public-page-skeleton")).toBeInTheDocument();

    expect(await screen.findByRole("img", { name: "Your logo" })).toHaveAttribute("src", FULL.logoUrl);
    expect(screen.getByRole("img", { name: "Your cover photo" })).toHaveAttribute("src", FULL.coverImageUrl);
    expect(description()).toHaveValue("Fine line and blackwork.");
    expect(description()).toHaveAccessibleDescription(
      "Your style, how you handle custom pieces and walk-ins, the languages you speak. 24 of 1,000 characters");
    const link = screen.getByRole("link", { name: "View your page (opens in a new tab)" });
    expect(link).toHaveAttribute("href", "/s/ink-house");
    expect(link).toHaveAttribute("target", "_blank");
  });

  it("offers Upload when there is no picture, and says where the cover shows", async () => {
    renderCard();
    await screen.findByRole("button", { name: "Upload logo" });
    expect(button("Upload cover photo")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /remove/i })).not.toBeInTheDocument();
    expect(screen.getByRole("group", { name: "Cover photo" })).toHaveAccessibleDescription(
      /It also shows on your Discover card, your booking widget and shared links\./);
    expect(screen.getByTestId("public-page-logo-input")).toHaveAttribute("accept", "image/jpeg,image/png,image/webp");
  });

  it("previews a picked picture, uploads only on Save, and saves all three together", async () => {
    const user = userEvent.setup();
    page = { ...FULL, logoUrl: null };
    renderCard();
    await screen.findByRole("button", { name: "Upload logo" });
    await user.upload(screen.getByTestId("public-page-logo-input"), png());

    expect(await screen.findByRole("img", { name: "Your logo" })).toHaveAttribute("src", expect.stringMatching(/^blob:/));
    expect(prepare).toHaveBeenCalledWith(expect.any(File), { maxEdge: 512, quality: 0.85, keepTransparency: "always" });
    expect(presigned).toEqual([]);

    await user.click(button("Save"));
    await waitFor(() => expect(toastSuccess).toHaveBeenCalledWith("Saved"));
    expect(presigned).toEqual([{ objectKey: "portfolio/studio/logo", contentType: "image/png", sizeBytes: 5 }]);
    expect(uploads).toEqual(["logo"]);
    expect(saves).toEqual([{
      description: FULL.description, coverImageUrl: FULL.coverImageUrl, logoUrl: "https://cdn.test/new-logo",
    }]);
    expect(screen.getByRole("img", { name: "Your logo" })).toHaveAttribute("src", "https://cdn.test/new-logo");
    expect(revoked).toHaveBeenCalledWith(expect.stringMatching(/^blob:/));
  });

  it("shrinks a cover to the cover's size and sends it to its own place", async () => {
    const user = userEvent.setup();
    renderCard();
    await screen.findByRole("button", { name: "Upload cover photo" });
    await user.upload(screen.getByTestId("public-page-cover-input"), png("shop.png"));
    await screen.findByRole("img", { name: "Your cover photo" });
    expect(prepare).toHaveBeenCalledWith(expect.any(File), { maxEdge: 2000, quality: 0.85, keepTransparency: "never" });
    await user.click(button("Save"));
    await waitFor(() => expect(saves).toHaveLength(1));
    expect(presigned.map((p) => p.objectKey)).toEqual(["portfolio/studio/cover"]);
  });

  it("a changed mind uploads nothing: pick, then Remove, then Save", async () => {
    const user = userEvent.setup();
    page = FULL;
    renderCard();
    await screen.findByRole("img", { name: "Your logo" });
    await user.upload(screen.getByTestId("public-page-logo-input"), png());
    await waitFor(() => expect(screen.getByRole("img", { name: "Your logo" })).toHaveAttribute("src", expect.stringMatching(/^blob:/)));

    await user.click(button("Remove logo"));
    expect(screen.queryByRole("img", { name: "Your logo" })).not.toBeInTheDocument();
    expect(button("Upload logo")).toHaveFocus(); // the Remove button is gone; the keyboard stays in this field
    await user.click(button("Save"));
    await waitFor(() => expect(saves).toHaveLength(1));
    expect(saves[0]).toMatchObject({ logoUrl: null, coverImageUrl: FULL.coverImageUrl });
    expect(presigned).toEqual([]);
  });

  it("counts while typing, and says at the field when the text is too long, without sending it", async () => {
    const user = userEvent.setup();
    page = { ...EMPTY, description: "a".repeat(999) };
    renderCard();
    await screen.findByText("999 of 1,000 characters");
    await user.type(description(), "bc");
    expect(screen.getByText("1,001 of 1,000 characters")).toBeInTheDocument();
    expect(screen.getByRole("alert")).toHaveTextContent("The description can be at most 1,000 characters.");
    expect(description()).toBeInvalid();
    await user.click(button("Save"));
    expect(saves).toEqual([]);

    await user.type(description(), "{Backspace}");
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    expect(description()).toBeValid();
  });

  it("shows the server's reason at the picture that was refused, and keeps what was typed", async () => {
    const user = userEvent.setup();
    page = FULL;
    server.use(http.put(`${API}/studios/me/public-page`, () =>
      HttpResponse.json({ status: 422, message: "The description can be at most 1,000 characters.; Upload the picture again." }, { status: 422 })));
    renderCard();
    await screen.findByRole("img", { name: "Your logo" });
    await user.type(description(), " Walk-ins welcome.");
    await user.upload(screen.getByTestId("public-page-cover-input"), png("shop.png"));
    await waitFor(() => expect(button("Save")).toBeEnabled());
    await user.click(button("Save"));

    expect(await screen.findAllByRole("alert")).toHaveLength(2);
    expect(screen.getByRole("group", { name: "Cover photo" })).toHaveTextContent("Upload the picture again.");
    expect(screen.getByRole("group", { name: "Logo" })).not.toHaveTextContent("Upload the picture again.");
    expect(description()).toHaveAccessibleDescription(/The description can be at most 1,000 characters\.$/);
    expect(description()).toHaveValue("Fine line and blackwork. Walk-ins welcome.");
    expect(toastSuccess).not.toHaveBeenCalled();
  });

  it("says why an upload was refused (storage limit) at its picture, and saves nothing", async () => {
    const user = userEvent.setup();
    server.use(http.post(`${API}/files/presign`, () =>
      HttpResponse.json({ status: 402, message: "Your studio has reached its storage limit." }, { status: 402 })));
    renderCard();
    await screen.findByRole("button", { name: "Upload logo" });
    await user.upload(screen.getByTestId("public-page-logo-input"), png());
    await screen.findByRole("img", { name: "Your logo" });
    await user.click(button("Save"));
    expect(await screen.findByText("Your studio has reached its storage limit.")).toHaveAttribute("role", "alert");
    expect(saves).toEqual([]);
  });

  it("a save that fails after the upload doesn't upload the same picture again", async () => {
    const user = userEvent.setup();
    server.use(http.put(`${API}/studios/me/public-page`, () => HttpResponse.json({}, { status: 500 }), { once: true }));
    renderCard();
    await screen.findByRole("button", { name: "Upload logo" });
    await user.upload(screen.getByTestId("public-page-logo-input"), png());
    await screen.findByRole("img", { name: "Your logo" });
    await user.click(button("Save"));
    await waitFor(() => expect(toastError).toHaveBeenCalledWith("That didn’t save. Try again."));
    await user.click(button("Save"));
    await waitFor(() => expect(saves).toEqual([{ description: "", logoUrl: "https://cdn.test/new-logo", coverImageUrl: null }]));
    expect(uploads).toEqual(["logo"]);
  });

  it("refuses a file that can't be read, and one over 25 MB, at the field, keeping the picture that was there", async () => {
    const user = userEvent.setup();
    page = FULL;
    renderCard();
    await screen.findByRole("img", { name: "Your logo" });
    prepare.mockRejectedValue(new Error("anything"));
    await user.upload(screen.getByTestId("public-page-logo-input"), png());
    expect(await screen.findByRole("alert")).toHaveTextContent("We couldn’t read this picture. Try a JPEG, PNG or WebP.");
    expect(screen.getByRole("img", { name: "Your logo" })).toHaveAttribute("src", FULL.logoUrl);

    const huge = png();
    Object.defineProperty(huge, "size", { value: MAX_UPLOAD_BYTES + 1 });
    prepare.mockClear();
    await user.upload(screen.getByTestId("public-page-logo-input"), huge);
    expect(await screen.findByText(FILE_TOO_LARGE_MESSAGE)).toBeInTheDocument();
    expect(prepare).not.toHaveBeenCalled();
  });

  it("Save waits while it is saving", async () => {
    const user = userEvent.setup();
    let release: () => void = () => {};
    server.use(http.put(`${API}/studios/me/public-page`, async () => {
      await new Promise<void>((resolve) => { release = resolve; });
      return HttpResponse.json(EMPTY);
    }));
    renderCard();
    await user.click(await screen.findByRole("button", { name: "Save" }));
    await waitFor(() => expect(button("Save")).toBeDisabled());
    release();
    await waitFor(() => expect(button("Save")).toBeEnabled());
  });

  it("says when it can't load, and Try again loads it", async () => {
    const user = userEvent.setup();
    server.use(http.get(`${API}/studios/me/public-page`, () => HttpResponse.json({}, { status: 500 }), { once: true }));
    renderCard();
    expect(await screen.findByRole("alert")).toHaveTextContent("Couldn't load your public page's settings.");
    expect(screen.queryByRole("button", { name: "Save" })).not.toBeInTheDocument();
    await user.click(button("Try again"));
    expect(await screen.findByRole("button", { name: "Save" })).toBeInTheDocument();
  });
});
