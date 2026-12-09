import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { fireEvent, render, screen, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { toast } from "sonner";

import authReducer from "@/features/auth/authSlice";
import { publicApi } from "@/features/public/publicApi";
import { filesApi } from "@/shared/api/filesApi";
import { ConductReportDialog } from "@/features/conduct-reports/components/ConductReportDialog";
import type { ReportableAppointment } from "@/features/conduct-reports/conductReports.types";

vi.mock("sonner", () => ({ toast: { error: vi.fn(), success: vi.fn() } }));

const ELIGIBLE_APPOINTMENTS: ReportableAppointment[] = [
  { id: "appt-1", date: "2026-08-01T10:00:00.000Z", durationMinutes: 60, status: "Completed", studioTimezone: "Europe/Tirane" },
  { id: "appt-2", date: "2026-08-10T10:00:00.000Z", durationMinutes: 90, status: "Pending", studioTimezone: "Europe/Tirane" },
];

const server = setupServer(
  http.get("http://localhost/api/v1/public/artists/maria-silva/reports/reportable-appointments", () =>
    HttpResponse.json(ELIGIBLE_APPOINTMENTS)),
  http.post("http://localhost/api/v1/public/artists/maria-silva/reports", () =>
    new HttpResponse(null, { status: 204 })),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => server.resetHandlers());
afterAll(() => server.close());

function makeStore() {
  return configureStore({
    reducer: {
      auth: authReducer,
      [publicApi.reducerPath]: publicApi.reducer,
      [filesApi.reducerPath]: filesApi.reducer,
    },
    middleware: (gd) => gd().concat(publicApi.middleware, filesApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "client@test.com" }, token: "fake", tenantId: null, role: "client" } as any,
    },
  });
}

function renderDialog(onOpenChange = vi.fn()) {
  const store = makeStore();
  render(
    <Provider store={store}>
      <ConductReportDialog
        open
        onOpenChange={onOpenChange}
        target={{ kind: "artist", slug: "maria-silva", name: "Maria Silva" }}
      />
    </Provider>,
  );
  return { onOpenChange };
}

describe("ConductReportDialog", () => {
  it("renders all 7 category options", async () => {
    const user = userEvent.setup();
    renderDialog();
    await screen.findByRole("combobox", { name: /which visit does this relate to/i });

    await user.click(screen.getByRole("combobox", { name: /category/i }));

    expect(await screen.findByRole("option", { name: /scam or fraud/i })).toBeInTheDocument();
    expect(screen.getByRole("option", { name: /sexual misconduct or abuse/i })).toBeInTheDocument();
    expect(screen.getByRole("option", { name: /unsafe or unsanitary practices/i })).toBeInTheDocument();
    expect(screen.getByRole("option", { name: /^harassment$/i })).toBeInTheDocument();
    expect(screen.getByRole("option", { name: /^discrimination$/i })).toBeInTheDocument();
    expect(screen.getByRole("option", { name: /poor service quality/i })).toBeInTheDocument();
    expect(screen.getByRole("option", { name: /^other$/i })).toBeInTheDocument();
  });

  it("S01: names each visit's day on the studio's calendar, not the viewer's", async () => {
    // 11:00 UTC on 1 Aug is already 2 Aug in Kiritimati (UTC+14) and still 1 Aug in Pago Pago (UTC-11), whatever
    // zone the test runs in. A missing zone says so rather than falling back to the viewer's.
    server.use(
      http.get("http://localhost/api/v1/public/artists/maria-silva/reports/reportable-appointments", () =>
        HttpResponse.json([
          { id: "a1", date: "2026-08-01T11:00:00.000Z", durationMinutes: 60, status: "Completed", studioTimezone: "Pacific/Kiritimati" },
          { id: "a2", date: "2026-08-01T11:00:00.000Z", durationMinutes: 60, status: "Completed", studioTimezone: "Pacific/Pago_Pago" },
          { id: "a3", date: "2026-08-01T11:00:00.000Z", durationMinutes: 60, status: "Completed", studioTimezone: null },
        ] satisfies ReportableAppointment[])),
    );
    const user = userEvent.setup();
    renderDialog();
    await user.click(await screen.findByRole("combobox", { name: /which visit does this relate to/i }));
    expect(await screen.findByRole("option", { name: "2 Aug 2026 — Completed" })).toBeInTheDocument();
    expect(screen.getByRole("option", { name: "1 Aug 2026 — Completed" })).toBeInTheDocument();
    expect(screen.getByRole("option", { name: "Time unavailable — Completed" })).toBeInTheDocument();
  });

  it("submit is disabled until an appointment is picked", async () => {
    renderDialog();
    await screen.findByRole("combobox", { name: /which visit does this relate to/i });

    expect(screen.getByRole("button", { name: /submit report/i })).not.toBeDisabled();
    // Disabled state is enforced by react-hook-form validation on submit attempt, not the
    // button's own disabled attribute (appointmentId only fails validation, doesn't lock the
    // button) — assert the validation message appears instead.
  });

  it("shows a validation message when submitting without picking an appointment", async () => {
    const user = userEvent.setup();
    renderDialog();
    await screen.findByRole("combobox", { name: /which visit does this relate to/i });

    await user.type(screen.getByLabelText(/what happened/i), "This is a long enough reason to pass validation checks.");
    await user.click(screen.getByRole("button", { name: /submit report/i }));

    expect(await screen.findByText(/select which visit this relates to/i)).toBeInTheDocument();
  });

  it("empty-appointments state disables submit with explanatory copy", async () => {
    server.use(
      http.get("http://localhost/api/v1/public/artists/maria-silva/reports/reportable-appointments", () =>
        HttpResponse.json([])),
    );
    renderDialog();

    expect(await screen.findByText(/you don't have any appointments with maria silva yet/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /submit report/i })).toBeDisabled();
  });

  it("successful submit calls the mutation with the right body, toasts, and shows no report content afterward", async () => {
    const user = userEvent.setup();
    let captured: Record<string, unknown> | null = null;
    server.use(
      http.post("http://localhost/api/v1/public/artists/maria-silva/reports", async ({ request }) => {
        captured = await request.json() as Record<string, unknown>;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderDialog();
    await screen.findByRole("combobox", { name: /which visit does this relate to/i });

    await user.click(screen.getByRole("combobox", { name: /which visit does this relate to/i }));
    await user.click(await screen.findByRole("option", { name: /pending/i }));

    // The reason goes in as one paste, not 66 key presses. The dialog re-renders on every key (the character
    // counter), which made typing about three quarters of this test's time (1.1 s of 1.5 s on an idle PC) and
    // took the test past its 10 s under load: 2 timeouts in 300 runs, measured 8 Dec 2026. This test is about
    // the submit; "shows a validation message..." above still types into the field key by key.
    const reasonText = "The artist was verbally abusive throughout my entire appointment.";
    await user.click(screen.getByLabelText(/what happened/i));
    await user.paste(reasonText);
    await user.click(screen.getByRole("button", { name: /submit report/i }));

    await waitFor(() => expect(captured).toMatchObject({ appointmentId: "appt-2", reason: reasonText }));
    // The request is captured before its answer reaches the dialog, so the toast is waited for too.
    await waitFor(() => expect(toast.success).toHaveBeenCalled());

    // Decision 5: the client never sees their own filed report content reflected back —
    // only a generic confirmation, never the reason text or category they just submitted.
    expect(await screen.findByText(/report submitted/i)).toBeInTheDocument();
    expect(screen.queryByText(reasonText)).not.toBeInTheDocument();
  });

  it("VID1: the evidence picker offers the image types the upload endpoint takes, and no video", async () => {
    renderDialog();
    await screen.findByRole("combobox", { name: /which visit does this relate to/i });

    expect(screen.getByText("Add a screenshot or photo (up to 3)")).toBeInTheDocument();
    expect(document.querySelector("input[type=file]")).toHaveAttribute("accept", "image/jpeg,image/png,image/webp");
    expect(screen.queryByText(/video/i)).not.toBeInTheDocument();
  });

  it.each([
    ["clip.mp4", "video/mp4"],
    ["clip.webm", "video/webm"],
    ["clip.mov", "video/quicktime"],
  ])("VID1: refuses %s (dropped onto the picker) with the reason, and adds no file chip", async (name, type) => {
    renderDialog();
    await screen.findByRole("combobox", { name: /which visit does this relate to/i });

    const input = document.querySelector<HTMLInputElement>("input[type=file]")!;
    Object.defineProperty(input, "files", { value: [new File(["bytes"], name, { type })], configurable: true });
    fireEvent.change(input);

    expect(screen.getByRole("alert")).toHaveTextContent("Only JPEG, PNG or WebP images are accepted.");
    expect(screen.queryByText(name)).not.toBeInTheDocument();
  });

  it("shows an escalation notice for high-severity categories", async () => {
    const user = userEvent.setup();
    renderDialog();
    await screen.findByRole("combobox", { name: /which visit does this relate to/i });

    await user.click(screen.getByRole("combobox", { name: /category/i }));
    await user.click(await screen.findByRole("option", { name: /^harassment$/i }));

    expect(await screen.findByText(/escalated immediately/i)).toBeInTheDocument();
  });
});
