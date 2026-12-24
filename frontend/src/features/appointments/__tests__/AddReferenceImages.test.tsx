import { describe, it, expect, beforeAll, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { AddReferenceImages } from "@/features/appointments/components/AddReferenceImages";
import { Role } from "@/shared/types/roles";

// PB1: the client adds reference images to their own upcoming appointment. Each picked image uploads at once; nothing
// is attached until "Add to appointment"; the server decides where files go, so only the content type is sent.

const PRESIGN = "http://localhost/api/v1/appointments/mine/appt-001/attachments/presign";
const ATTACH = "http://localhost/api/v1/appointments/mine/appt-001/attachments";

let presignBodies: { contentType: string; sizeBytes: number }[] = [];
let attachBodies: unknown[] = [];
let uploads = 0;

const server = setupServer(
  http.post(PRESIGN, async ({ request }) => {
    presignBodies.push(await request.json() as (typeof presignBodies)[number]);
    const n = presignBodies.length;
    return HttpResponse.json({ uploadUrl: `https://upload.test/key-${n}`, publicUrl: `https://cdn.test/key-${n}.png` });
  }),
  http.put("https://upload.test/:key", () => { uploads++; return new HttpResponse(null, { status: 200 }); }),
  http.post(ATTACH, async ({ request }) => {
    const body = await request.json() as { urls: string[] };
    attachBodies.push(body);
    return HttpResponse.json(body.urls.map((url) => ({ url, category: "Reference" })));
  }),
);

beforeAll(() => {
  server.listen({ onUnhandledFrame: "error" });
  URL.createObjectURL = vi.fn(() => "blob:preview");
  URL.revokeObjectURL = vi.fn();
});
afterEach(() => {
  server.resetHandlers();
  cleanup();
  presignBodies = [];
  attachBodies = [];
  uploads = 0;
});
afterAll(() => server.close());

function renderBlock(existingCount = 0) {
  const store = configureStore({
    reducer: { auth: authReducer, ui: uiReducer, [appointmentsApi.reducerPath]: appointmentsApi.reducer },
    middleware: (gd) => gd().concat(appointmentsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u-001", email: "test@test.com" }, token: "fake-token", tenantId: "s-001", role: Role.Client, pendingReferralCode: null, impersonation: null } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/my-appointments/appt-001"]}>
        <AddReferenceImages appointmentId="appt-001" existingCount={existingCount} />
      </MemoryRouter>
    </Provider>,
  );
}

function png(name: string, bytes = 1): File {
  return new File(["x".repeat(bytes)], name, { type: "image/png" });
}

async function pick(...files: File[]) {
  const input = document.querySelector<HTMLInputElement>('input[type="file"]');
  if (!input) throw new Error("no file input");
  await userEvent.upload(input, files);
}

const addButton = () => screen.getByRole("button", { name: "Add to appointment" });

describe("AddReferenceImages", () => {
  it("uploads a picked image at once, attaches nothing until the button is pressed, then says it was added", async () => {
    renderBlock();
    expect(screen.queryByRole("button", { name: "Add to appointment" })).toBeNull();

    await pick(png("idea.png"));

    expect(await screen.findByText("1 image ready. Nothing is added until you press the button.")).toBeInTheDocument();
    // Only the content type and the size go to the server: no file name, no folder, no key.
    expect(presignBodies).toEqual([{ contentType: "image/png", sizeBytes: 1 }]);
    expect(uploads).toBe(1);
    expect(attachBodies).toEqual([]);

    await userEvent.click(addButton());

    expect(await screen.findByRole("status")).toHaveTextContent("1 image added. The studio has been told.");
    expect(attachBodies).toEqual([{ urls: ["https://cdn.test/key-1.png"] }]);
    // The previews are gone: what was added now comes from the appointment itself.
    expect(screen.queryByRole("button", { name: "Remove image" })).toBeNull();
    expect(screen.queryByRole("button", { name: "Add to appointment" })).toBeNull();
  });

  it("an image over the size limit is refused with the reason and nothing is sent for it", async () => {
    renderBlock();
    const huge = png("huge.png");
    Object.defineProperty(huge, "size", { value: 25 * 1024 * 1024 + 1 });

    await pick(huge);

    expect(await screen.findByText("This file is too large. Files can be up to 25 MB.")).toBeInTheDocument();
    expect(presignBodies).toEqual([]);
    expect(uploads).toBe(0);
    expect(screen.queryByRole("button", { name: "Add to appointment" })).toBeNull();
  });

  it("says the size limit beside the picker", () => {
    renderBlock();
    expect(screen.getByText(/JPEG, PNG or WebP, 25 MB each/)).toBeInTheDocument();
  });

  it("an image removed before confirming is never attached", async () => {
    renderBlock();
    await pick(png("a.png"), png("b.png", 2));
    await screen.findByText("2 images ready. Nothing is added until you press the button.");
    // The two are sent at the same time, so either may be the first the server answers.
    const b = presignBodies.findIndex((body) => body.sizeBytes === 2) + 1;

    await userEvent.click(screen.getAllByRole("button", { name: "Remove image" })[0]);
    await userEvent.click(addButton());

    await screen.findByRole("status");
    expect(attachBodies).toEqual([{ urls: [`https://cdn.test/key-${b}.png`] }]);
  });

  it("removing every image takes the button away again", async () => {
    renderBlock();
    await pick(png("a.png"));
    await screen.findByText(/1 image ready/);

    await userEvent.click(screen.getByRole("button", { name: "Remove image" }));

    expect(screen.queryByRole("button", { name: "Add to appointment" })).toBeNull();
    expect(attachBodies).toEqual([]);
  });

  it("a failed upload says so, can be retried, and cannot be added meanwhile", async () => {
    let fail = true;
    server.use(http.put("https://upload.test/:key", () => {
      if (fail) return new HttpResponse(null, { status: 500 });
      uploads++;
      return new HttpResponse(null, { status: 200 });
    }));
    renderBlock();

    await pick(png("a.png"));

    expect(await screen.findByText("Upload failed")).toBeInTheDocument();
    expect(screen.getByText("No image is ready yet.")).toBeInTheDocument();
    expect(addButton()).toBeDisabled();

    fail = false;
    await userEvent.click(screen.getByRole("button", { name: "Retry" }));

    expect(await screen.findByText(/1 image ready/)).toBeInTheDocument();
    expect(addButton()).toBeEnabled();
  });

  it("when the server refuses to hand out an upload URL the image fails too", async () => {
    server.use(http.post(PRESIGN, () => HttpResponse.json({ message: "not found" }, { status: 404 })));
    renderBlock();

    await pick(png("a.png"));

    expect(await screen.findByText("Upload failed")).toBeInTheDocument();
    expect(uploads).toBe(0);
  });

  it("only as many as there is room for: four already there leaves room for two", async () => {
    renderBlock(4);
    expect(screen.getByRole("button", { name: /Add reference images/ })).toHaveAccessibleDescription(/2 more at most/);

    await pick(png("a.png"), png("b.png"), png("c.png"));

    expect(await screen.findByText("You can attach up to 2 images.")).toBeInTheDocument();
    await screen.findByText(/2 images ready/);
    expect(presignBodies).toHaveLength(2);
    expect(screen.getByRole("button", { name: /Add reference images/ })).toBeDisabled();
  });

  it("at the limit there is no picker, only the reason", () => {
    renderBlock(6);

    expect(screen.getByText("This appointment has 6 reference images, which is the most it can have.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /Add reference images/ })).toBeNull();
    expect(document.querySelector('input[type="file"]')).toBeNull();
  });

  it("a file that is not an image is refused before anything is sent", async () => {
    renderBlock();
    const input = document.querySelector<HTMLInputElement>('input[type="file"]');
    if (!input) throw new Error("no file input");

    await userEvent.upload(input, new File(["x"], "doc.pdf", { type: "application/pdf" }), { applyAccept: false });

    expect(await screen.findByText("Only JPEG, PNG, and WebP images are accepted.")).toBeInTheDocument();
    expect(presignBodies).toEqual([]);
  });

  it("when the server refuses to attach, its reason is shown and the images are kept to try again", async () => {
    server.use(http.post(ATTACH, () =>
      HttpResponse.json({ message: "This appointment can take 1 more reference image, up to 6 in all." }, { status: 422 })));
    renderBlock();
    await pick(png("a.png"), png("b.png"));
    await screen.findByText(/2 images ready/);

    await userEvent.click(addButton());

    expect(await screen.findByText("This appointment can take 1 more reference image, up to 6 in all.")).toHaveAttribute("role", "alert");
    expect(screen.getAllByRole("button", { name: "Remove image" })).toHaveLength(2);
    await waitFor(() => expect(addButton()).toBeEnabled());
    expect(screen.queryByRole("status")).toBeNull();
  });
});
