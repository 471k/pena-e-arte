import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import type { ReactNode } from "react";
import { act, renderHook } from "@testing-library/react";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { filesApi } from "@/shared/api/filesApi";
import { usePresignedUpload } from "@/shared/hooks/usePresignedUpload";
import { FILE_TOO_LARGE_MESSAGE, MAX_UPLOAD_BYTES } from "@/shared/uploads/uploadLimits";

// The general upload path (files/presign): designs, portfolio and profile images, consent and intake attachments,
// reports, feedback, and a signed-in client's booking images all go through this hook.

const PRESIGN = "http://localhost/api/v1/files/presign";
let presignBodies: unknown[] = [];
let puts = 0;

const server = setupServer(
  http.post(PRESIGN, async ({ request }) => {
    presignBodies.push(await request.json());
    return HttpResponse.json({ uploadUrl: "https://upload.test/key-1", publicUrl: "https://cdn.test/key-1.png" });
  }),
  http.put("https://upload.test/:key", () => { puts++; return new HttpResponse(null, { status: 200 }); }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); presignBodies = []; puts = 0; });
afterAll(() => server.close());

function wrapper({ children }: { children: ReactNode }) {
  const store = configureStore({
    reducer: { auth: authReducer, ui: uiReducer, [filesApi.reducerPath]: filesApi.reducer },
    middleware: (gd) => gd().concat(filesApi.middleware),
  });
  return <Provider store={store}>{children}</Provider>;
}

function fileOfSize(size: number): File {
  const file = new File(["x"], "photo.png", { type: "image/png" });
  Object.defineProperty(file, "size", { value: size });
  return file;
}

describe("usePresignedUpload — the per-file size limit", () => {
  it("sends the file's size with the request for an upload URL", async () => {
    const { result } = renderHook(() => usePresignedUpload(), { wrapper });

    let url: string | null = null;
    await act(async () => { url = await result.current.upload(fileOfSize(MAX_UPLOAD_BYTES), "designs/d-1/photo.png"); });

    expect(url).toBe("https://cdn.test/key-1.png");
    expect(presignBodies).toEqual([
      { objectKey: "designs/d-1/photo.png", contentType: "image/png", sizeBytes: MAX_UPLOAD_BYTES },
    ]);
    expect(puts).toBe(1);
    expect(result.current.uploadError).toBeNull();
  });

  it("refuses a file one byte over the limit before anything is sent, and says why", async () => {
    const { result } = renderHook(() => usePresignedUpload(), { wrapper });

    let url: string | null = "unset";
    await act(async () => { url = await result.current.upload(fileOfSize(MAX_UPLOAD_BYTES + 1), "designs/d-1/photo.png"); });

    expect(url).toBeNull();
    expect(result.current.uploadError).toBe(FILE_TOO_LARGE_MESSAGE);
    expect(presignBodies).toEqual([]);
    expect(puts).toBe(0);
    expect(result.current.isUploading).toBe(false);
  });
});

describe("usePresignedUpload — a refused upload", () => {
  it.each([
    ["the server's own reason", { status: 402, message: "Your studio has reached its storage limit." }, "Your studio has reached its storage limit."],
    ["a general line when the server gives none", {}, "Failed to get upload URL."],
  ])("shows %s", async (_name, body, shown) => {
    server.use(http.post(PRESIGN, () => HttpResponse.json(body, { status: 402 })));
    const { result } = renderHook(() => usePresignedUpload(), { wrapper });

    await act(async () => { await result.current.upload(fileOfSize(10), "portfolio/studio/logo"); });

    expect(result.current.uploadError).toBe(shown);
    expect(puts).toBe(0);
  });
});
