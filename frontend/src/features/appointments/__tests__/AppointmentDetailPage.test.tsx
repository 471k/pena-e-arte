import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse, delay } from "msw";
import { setupServer } from "msw/node";
import { toast } from "sonner";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { remindersApi } from "@/features/reminders/remindersApi";
import { artistsApi } from "@/features/artists/artistsApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { AppointmentDetailPage } from "@/features/appointments/components/AppointmentDetailPage";
import { downloadAuthenticatedFile } from "@/shared/utils/downloadAuthenticatedFile";

import type { AppointmentResponse } from "@/features/appointments/appointment.types";
import { Role } from "@/shared/types/roles";
import { STUDIO_TIME_PENDING } from "@/shared/utils/formatInStudioTimezone";
import { billingApi } from "@/features/billing/billingApi";

// D05 phase 4b: whether an admin's support session is active, switched per test. The module's real constant (the
// reason sentence) is kept; only the one-line hook is replaced.
let supportSession = false;
vi.mock("@/shared/hooks/useSupportView", async (importOriginal) => ({
  ...(await importOriginal<typeof import("@/shared/hooks/useSupportView")>()),
  useSupportView: () => supportSession,
}));


vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));
vi.mock("@/shared/utils/downloadAuthenticatedFile", () => ({
  downloadAuthenticatedFile: vi.fn().mockResolvedValue(undefined),
}));

// ── Seed data ──────────────────────────────────────────────────────────────────

const FUTURE = new Date(Date.now() + 7 * 86_400_000).toISOString();
const FUTURE_END = new Date(Date.now() + 7 * 86_400_000 + 3_600_000).toISOString();

const APPT_PENDING: AppointmentResponse = {
  id: "appt-001", studioId: "s-001",
  artistId: "a-001", clientId: "c-001",
  date: FUTURE, endDate: FUTURE_END,
  durationMinutes: 90,
  status: "Pending",
  depositStatus: "Pending",
  depositAmount: 50,
  notes: "Full back piece",
  createdAt: "2024-01-01T00:00:00Z",
};

const APPT_CONFIRMED: AppointmentResponse = {
  ...APPT_PENDING,
  id: "appt-002",
  status: "Confirmed",
  notes: null,
};

const APPT_COMPLETED: AppointmentResponse = {
  ...APPT_PENDING,
  id: "appt-003",
  status: "Completed",
  depositStatus: "Paid",
};

const APPT_CANCELLED: AppointmentResponse = {
  ...APPT_PENDING,
  id: "appt-004",
  status: "Cancelled",
  depositStatus: "Refunded",
};

const APPT_NO_SHOW: AppointmentResponse = {
  ...APPT_PENDING,
  id: "appt-005",
  status: "NoShow",
  depositStatus: "Forfeited",
};

const APPT_UNASSIGNED: AppointmentResponse = {
  ...APPT_PENDING,
  id: "appt-006",
  artistId: null,
  artistName: null,
};

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  // The signed-in artist is the one assigned to these fixtures (a-001), so they may mark their no-shows.
  http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json({ id: "a-001" })),
  // E04b (A08): the client-communication card; nothing to show for these fixtures.
  http.get("http://localhost/api/v1/appointments/:id/communication", ({ params }) =>
    HttpResponse.json({ appointmentId: params.id, reschedule: null, aftercare: null })),
  // E04b (A02): the reschedule dialog asks whether the appointment can be moved before showing the form.
  http.get("http://localhost/api/v1/appointments/:id/reschedule-preview", ({ params }) => HttpResponse.json({
    appointmentId: params.id, canReschedule: true, block: null, message: null,
    noticeWindowHours: 48, noticeWindowApplies: false,
  })),
  http.get("http://localhost/api/v1/appointments/:id", ({ params }) => {
    if (params.id === "appt-001") return HttpResponse.json(APPT_PENDING);
    if (params.id === "appt-002") return HttpResponse.json(APPT_CONFIRMED);
    if (params.id === "appt-003") return HttpResponse.json(APPT_COMPLETED);
    if (params.id === "appt-004") return HttpResponse.json(APPT_CANCELLED);
    if (params.id === "appt-005") return HttpResponse.json(APPT_NO_SHOW);
    if (params.id === "appt-006") return HttpResponse.json(APPT_UNASSIGNED);
    return HttpResponse.json({ message: "Not found" }, { status: 404 });
  }),
  http.delete("http://localhost/api/v1/appointments/:id", () =>
    new HttpResponse(null, { status: 204 }),
  ),
  http.patch("http://localhost/api/v1/appointments/:id/decline", () =>
    new HttpResponse(null, { status: 204 }),
  ),
  http.patch("http://localhost/api/v1/appointments/:id/confirm", ({ params }) =>
    HttpResponse.json({ ...APPT_PENDING, id: params.id as string, status: "Confirmed" }),
  ),
  http.patch("http://localhost/api/v1/appointments/:id/complete", ({ params }) =>
    HttpResponse.json({ ...APPT_CONFIRMED, id: params.id as string, status: "Completed" }),
  ),
  http.patch("http://localhost/api/v1/appointments/:id/no-show", ({ params }) =>
    HttpResponse.json({ ...APPT_CONFIRMED, id: params.id as string, status: "NoShow" }),
  ),
  http.patch("http://localhost/api/v1/appointments/:id/reschedule", async ({ params, request }) => {
    const body = await request.json() as { newDate: string; newDurationMinutes: number };
    return HttpResponse.json({
      ...APPT_PENDING, id: params.id as string,
      date: body.newDate, durationMinutes: body.newDurationMinutes,
    });
  }),
  // The slot list (C03): none by default, so the picker shows its empty state and the typed field is used.
  http.get("http://localhost/api/v1/appointments/available-slots", () => HttpResponse.json({ from: "2026-01-01", to: "2026-01-07", durationMinutes: 60, stepMinutes: 60, days: [], nextAvailable: null })),
  http.get("http://localhost/api/v1/appointments/check-slot", () =>
    HttpResponse.json({ available: true, reason: null }),
  ),
  http.get("http://localhost/api/v1/reminders", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/studios/me", () =>
    HttpResponse.json({ id: "s-001", timezone: "Europe/Tirane", currency: "EUR" }),
  ),
  http.get("http://localhost/api/v1/artists", () => HttpResponse.json([
    { id: "a-002", studioId: "s-001", firstName: "New", lastName: "Artist", slug: "new-artist", email: "new@a.com", specializations: [], hourlyRate: null, isActive: true },
  ])),
  http.patch("http://localhost/api/v1/appointments/:id/artist", async ({ params, request }) => {
    const body = await request.json() as { artistId: string };
    return HttpResponse.json({
      ...APPT_PENDING, id: params.id as string,
      artistId: body.artistId, artistName: "New Artist",
    });
  }),
  // SubscriptionGatedButton reads the subscription and the studio (D05 phase 4b): an active owner by default.
  http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json({ status: "Active" })),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); vi.clearAllMocks(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

// The reschedule field runs on the studio's wall clock (S01): the stub's Europe/Tirane, whatever zone the
// test runner is in. Written out independently of the dialog's helper so the assertion isn't circular.
function toStudioDatetimeLocalForTest(iso: string): string {
  const p = Object.fromEntries(new Intl.DateTimeFormat("en-US", {
    timeZone: "Europe/Tirane", hourCycle: "h23",
    year: "numeric", month: "2-digit", day: "2-digit", hour: "2-digit", minute: "2-digit",
  }).formatToParts(new Date(iso)).map((x) => [x.type, x.value]));
  return `${p.year}-${p.month}-${p.day}T${p.hour}:${p.minute}`;
}

function makeStore(role: Role = Role.Artist) {
  return configureStore({
    reducer: {
      [billingApi.reducerPath]: billingApi.reducer,
      auth:                          authReducer,
      ui:                            uiReducer,
      [appointmentsApi.reducerPath]: appointmentsApi.reducer,
      [remindersApi.reducerPath]:    remindersApi.reducer,
      [artistsApi.reducerPath]:      artistsApi.reducer,
      [studiosApi.reducerPath]:      studiosApi.reducer,
    },
    middleware: (gd) => gd().concat(billingApi.middleware, 
      appointmentsApi.middleware, remindersApi.middleware, artistsApi.middleware, studiosApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u-001", email: "test@test.com" }, token: "fake-token", tenantId: "s-001", role, pendingReferralCode: null, impersonation: null } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

function renderPage(apptId: string, role: Role = Role.Artist) {
  render(
    <Provider store={makeStore(role)}>
      {/* Two entries so navigate(-1) actually navigates back to "/" */}
      <MemoryRouter initialEntries={["/", `/appointments/${apptId}`]} initialIndex={1}>
        <Routes>
          <Route path="/appointments/:id" element={<AppointmentDetailPage />} />
          <Route path="*" element={<div data-testid="back-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("AppointmentDetailPage", () => {

  // ── Loading / error states ──────────────────────────────────────────────────

  it("shows a skeleton while the appointment is fetching", () => {
    renderPage("appt-001");
    expect(screen.getByRole("main", { name: /loading appointment/i })).toBeInTheDocument();
  });

  it("shows an error message when the appointment is not found", async () => {
    renderPage("appt-999");
    expect(await screen.findByText(/appointment not found/i)).toBeInTheDocument();
  });

  it("renders 'Date & time' in the studio's timezone, not the test environment's local timezone", async () => {
    server.use(
      http.get("http://localhost/api/v1/studios/me", () =>
        HttpResponse.json({ id: "s-001", timezone: "America/New_York", currency: "EUR" }),
      ),
      http.get("http://localhost/api/v1/appointments/:id", () =>
        HttpResponse.json({ ...APPT_PENDING, date: "2026-06-15T20:00:00Z" }),
      ),
    );
    renderPage("appt-001");

    const expected = new Date("2026-06-15T20:00:00Z").toLocaleString("en-GB", {
      weekday: "long", day: "numeric", month: "long", year: "numeric",
      hour: "2-digit", minute: "2-digit", timeZone: "America/New_York",
    });
    expect(await screen.findByText(expected)).toBeInTheDocument();
  });

  // ── Detail rendering ────────────────────────────────────────────────────────

  it("renders the 'Appointment' heading", async () => {
    renderPage("appt-001");
    await screen.findByText("90 min");
    expect(screen.getByText("Appointment")).toBeInTheDocument();
  });

  it("renders the appointment duration", async () => {
    renderPage("appt-001");
    expect(await screen.findByText("90 min")).toBeInTheDocument();
  });

  it("renders appointment notes", async () => {
    renderPage("appt-001");
    expect(await screen.findByText("Full back piece")).toBeInTheDocument();
  });

  it("renders reference images as a thumbnail gallery", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/appt-001", () =>
        HttpResponse.json({
          ...APPT_PENDING,
          imageUrls: ["https://cdn.example.com/1.png", "https://cdn.example.com/2.png"],
        })),
    );
    renderPage("appt-001");
    expect(await screen.findByText("Reference images")).toBeInTheDocument();
    const thumbnails = screen.getAllByAltText("Reference image");
    expect(thumbnails).toHaveLength(2);
    expect(thumbnails[0]).toHaveAttribute("src", "https://cdn.example.com/1.png");
    expect(thumbnails[0].closest("a")).toHaveAttribute("href", "https://cdn.example.com/1.png");
    expect(thumbnails[0].closest("a")).toHaveAttribute("target", "_blank");
  });

  it("does NOT render the reference images section when there are none", async () => {
    renderPage("appt-001");
    await screen.findByText("90 min");
    expect(screen.queryByText("Reference images")).not.toBeInTheDocument();
  });

  it("renders the appointment status badge", async () => {
    renderPage("appt-001");
    // Badge appears in both the header and the detail row
    expect((await screen.findAllByText("Requested")).length).toBeGreaterThanOrEqual(1);
  });

  it("renders the deposit status badge", async () => {
    renderPage("appt-001");
    await screen.findByText("90 min");
    // Deposit row shows amount and badge
    const depositSection = screen.getByText("Deposit").closest("div");
    expect(within(depositSection as HTMLElement).getByText("Pending")).toBeInTheDocument();
  });

  it("renders 'Paid' deposit badge for completed appointment", async () => {
    renderPage("appt-003");
    await screen.findByText("90 min");
    const depositSection = screen.getByText("Deposit").closest("div");
    expect(within(depositSection as HTMLElement).getByText("Paid")).toBeInTheDocument();
  });

  it("renders 'Refunded' deposit badge for cancelled appointment", async () => {
    renderPage("appt-004");
    await screen.findByText("90 min");
    const depositSection = screen.getByText("Deposit").closest("div");
    expect(within(depositSection as HTMLElement).getByText("Refunded")).toBeInTheDocument();
  });

  it("renders 'Kept' deposit badge for no-show appointment (forfeited deposit)", async () => {
    renderPage("appt-005");
    await screen.findByText("90 min");
    const depositSection = screen.getByText("Deposit").closest("div");
    expect(within(depositSection as HTMLElement).getByText("Kept")).toBeInTheDocument();
  });

  // ── Artist/Owner actions on pending ────────────────────────────────────────

  it("artist sees 'Confirm appointment' button for a Pending appointment", async () => {
    renderPage("appt-001", Role.Artist);
    expect(await screen.findByRole("button", { name: /confirm appointment/i })).toBeInTheDocument();
  });

  it("artist does NOT see 'Confirm appointment' for a Confirmed appointment", async () => {
    renderPage("appt-002", Role.Artist);
    await screen.findByText("90 min");
    expect(screen.queryByRole("button", { name: /confirm appointment/i })).not.toBeInTheDocument();
  });

  it("artist sees 'Mark as complete' for a Confirmed appointment", async () => {
    renderPage("appt-002", Role.Artist);
    expect(await screen.findByRole("button", { name: /mark as complete/i })).toBeInTheDocument();
  });

  it("artist sees 'Mark no-show' for a Confirmed appointment", async () => {
    renderPage("appt-002", Role.Artist);
    expect(await screen.findByRole("button", { name: /mark no-show/i })).toBeInTheDocument();
  });

  // Phi, 2026-11-05: an artist only marks their own sessions as a no-show (the server returns 404 otherwise).
  it("an artist does NOT see 'Mark no-show' on a colleague's session; an owner does", async () => {
    server.use(http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json({ id: "a-someone-else" })));
    renderPage("appt-002", Role.Artist);
    expect(await screen.findByRole("button", { name: /cancel appointment/i })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /mark no-show/i })).not.toBeInTheDocument();
    cleanup();
    renderPage("appt-002", Role.Owner);
    expect(await screen.findByRole("button", { name: /mark no-show/i })).toBeInTheDocument();
  });

  it("artist sees 'Cancel appointment' button for a confirmed appointment", async () => {
    renderPage("appt-002", Role.Artist);
    expect(await screen.findByRole("button", { name: /cancel appointment/i })).toBeInTheDocument();
  });

  // A booking request is declined, not cancelled: the client is told the studio can't take it.
  it("artist sees 'Decline request' instead of 'Cancel appointment' for a booking request", async () => {
    renderPage("appt-001", Role.Artist);
    expect(await screen.findByRole("button", { name: /decline request/i })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /cancel appointment/i })).not.toBeInTheDocument();
  });

  it("declining a request calls the decline endpoint, not cancel, and navigates back", async () => {
    let declined = false;
    let cancelled = false;
    server.use(
      http.patch("http://localhost/api/v1/appointments/:id/decline", () => {
        declined = true;
        return new HttpResponse(null, { status: 204 });
      }),
      http.delete("http://localhost/api/v1/appointments/:id", () => {
        cancelled = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const user = userEvent.setup();
    renderPage("appt-001", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /decline request/i }));
    const dialog = screen.getByRole("dialog");
    expect(within(dialog).getByText(/decline this request\?/i)).toBeInTheDocument();
    expect(within(dialog).getByText(/can't take this booking request/i)).toBeInTheDocument();
    await user.click(within(dialog).getByRole("button", { name: /^decline request$/i }));
    expect(await screen.findByTestId("back-page")).toBeInTheDocument();
    expect(declined).toBe(true);
    expect(cancelled).toBe(false);
  });

  it("artist does NOT see action buttons for a Completed appointment", async () => {
    renderPage("appt-003", Role.Artist);
    await screen.findByText("90 min");
    expect(screen.queryByRole("button", { name: /confirm appointment/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /mark as complete/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /cancel appointment/i })).not.toBeInTheDocument();
  });

  it("owner sees 'Charge deposit' button when deposit is pending and not terminal", async () => {
    renderPage("appt-001", Role.Owner);
    expect(await screen.findByRole("button", { name: /charge deposit/i })).toBeInTheDocument();
  });

  it("a booking without a deposit says so, with no amount, no badge and no 'Charge deposit'", async () => {
    server.use(http.get("http://localhost/api/v1/appointments/:id", () =>
      HttpResponse.json({ ...APPT_CONFIRMED, depositAmount: 0 })));
    renderPage("appt-002", Role.Owner);
    expect(await screen.findByText("No deposit")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /charge deposit/i })).not.toBeInTheDocument();
    expect(screen.queryByText("Pending")).not.toBeInTheDocument();
    expect(screen.queryByText(/€0/)).not.toBeInTheDocument();
  });

  it("owner does NOT see 'Charge deposit' when appointment is in a terminal state", async () => {
    // APPT_COMPLETED is Completed (terminal) — no action buttons are shown at all
    renderPage("appt-003", Role.Owner);
    await screen.findByText("90 min");
    expect(screen.queryByRole("button", { name: /charge deposit/i })).not.toBeInTheDocument();
  });

  it("client role does NOT see any action buttons", async () => {
    renderPage("appt-001", Role.Client);
    await screen.findByText("90 min");
    expect(screen.queryByRole("button", { name: /confirm appointment/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /cancel appointment/i })).not.toBeInTheDocument();
  });

  // ── Cancel dialog ───────────────────────────────────────────────────────────

  it("clicking 'Cancel appointment' opens a confirmation dialog", async () => {
    const user = userEvent.setup();
    renderPage("appt-002", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /cancel appointment/i }));
    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(screen.getByText(/can't be undone/i)).toBeInTheDocument();
  });

  it("dialog 'Keep' button closes the dialog", async () => {
    const user = userEvent.setup();
    renderPage("appt-002", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /cancel appointment/i }));
    const dialog = screen.getByRole("dialog");
    await user.click(within(dialog).getByRole("button", { name: /keep/i }));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("dialog destructive 'Cancel appointment' button calls the cancel mutation and navigates back", async () => {
    const user = userEvent.setup();
    renderPage("appt-002", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /cancel appointment/i }));
    const dialog = screen.getByRole("dialog");
    await user.click(within(dialog).getByRole("button", { name: /^cancel appointment$/i }));
    // After successful cancel, navigate(-1) fires → renders "*" route
    expect(await screen.findByTestId("back-page")).toBeInTheDocument();
  });

  // ── Back navigation ─────────────────────────────────────────────────────────

  it("back button navigates to previous page", async () => {
    const user = userEvent.setup();
    renderPage("appt-001", Role.Artist);
    await screen.findByText("90 min");
    await user.click(screen.getByRole("button", { name: /back/i }));
    expect(screen.getByTestId("back-page")).toBeInTheDocument();
  });

  // ── Confirm / Complete / No-show mutations ──────────────────────────────────

  it("clicking 'Confirm appointment' calls the confirm mutation", async () => {
    const user = userEvent.setup();
    renderPage("appt-001", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /confirm appointment/i }));
    expect(screen.queryByText(/failed/i)).not.toBeInTheDocument();
  });

  it("clicking 'Mark as complete' calls the complete mutation", async () => {
    const user = userEvent.setup();
    renderPage("appt-002", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /mark as complete/i }));
    expect(screen.queryByText(/failed/i)).not.toBeInTheDocument();
  });

  it("clicking 'Mark no-show' calls the no-show mutation", async () => {
    const user = userEvent.setup();
    renderPage("appt-002", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /mark no-show/i }));
    expect(screen.queryByText(/failed/i)).not.toBeInTheDocument();
  });

  // ── Reschedule ──────────────────────────────────────────────────────────────

  it("artist sees 'Reschedule' button for a non-terminal appointment", async () => {
    renderPage("appt-001", Role.Artist);
    expect(await screen.findByRole("button", { name: /^reschedule$/i })).toBeInTheDocument();
  });

  it("artist does NOT see 'Reschedule' for a Completed appointment", async () => {
    renderPage("appt-003", Role.Artist);
    await screen.findByText("90 min");
    expect(screen.queryByRole("button", { name: /^reschedule$/i })).not.toBeInTheDocument();
  });

  it("client role does NOT see 'Reschedule'", async () => {
    renderPage("appt-001", Role.Client);
    await screen.findByText("90 min");
    expect(screen.queryByRole("button", { name: /^reschedule$/i })).not.toBeInTheDocument();
  });

  it("clicking 'Reschedule' opens the reschedule dialog pre-filled with the current date and duration", async () => {
    const user = userEvent.setup();
    renderPage("appt-001", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /^reschedule$/i }));

    expect(screen.getByRole("dialog")).toBeInTheDocument();
    expect(screen.getByText(/reschedule appointment/i)).toBeInTheDocument();
    // The form appears once the server says the appointment can be moved (E04b).
    const input = await screen.findByLabelText(/new date/i);
    await waitFor(() => expect(input).toHaveValue(toStudioDatetimeLocalForTest(FUTURE)));
  });

  it("dialog 'Cancel' button closes without calling the mutation", async () => {
    const user = userEvent.setup();
    renderPage("appt-001", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /^reschedule$/i }));
    const dialog = screen.getByRole("dialog");
    await user.click(within(dialog).getByRole("button", { name: /^cancel$/i }));
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("submitting a new duration calls the reschedule mutation and closes the dialog", async () => {
    const user = userEvent.setup();
    renderPage("appt-001", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /^reschedule$/i }));

    const durationTrigger = await screen.findByLabelText(/duration/i);
    await user.click(durationTrigger);
    await user.click(await screen.findByRole("option", { name: /1 hour$/i }));

    await user.click(screen.getByRole("button", { name: /confirm reschedule/i }));

    await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
  });

  it("confirming a pending appointment shows a success toast", async () => {
    const user = userEvent.setup();
    renderPage("appt-001", Role.Artist);

    await user.click(await screen.findByRole("button", { name: /confirm appointment/i }));

    await waitFor(() => expect(toast.success).toHaveBeenCalledWith("Appointment confirmed."));
    expect(toast.error).not.toHaveBeenCalled();
  });

  it("a failed confirm shows an error toast, not a silent no-op", async () => {
    server.use(
      http.patch("http://localhost/api/v1/appointments/:id/confirm", () =>
        HttpResponse.json({ message: "Server error" }, { status: 500 })),
    );
    const user = userEvent.setup();
    renderPage("appt-001", Role.Artist);

    await user.click(await screen.findByRole("button", { name: /confirm appointment/i }));

    await waitFor(() => expect(toast.error).toHaveBeenCalledWith("Failed to confirm appointment."));
    expect(toast.success).not.toHaveBeenCalled();
  });

  // ── Send Reminder ───────────────────────────────────────────────────────────

  it("artist sees 'Send Reminder' button for a non-terminal appointment", async () => {
    renderPage("appt-001", Role.Artist);
    expect(await screen.findByRole("button", { name: /send reminder/i })).toBeInTheDocument();
  });

  it("clicking 'Send Reminder' opens the reminder dialog scoped to this appointment", async () => {
    const user = userEvent.setup();
    renderPage("appt-001", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /send reminder/i }));

    const dialog = screen.getByRole("dialog");
    expect(within(dialog).getByText(/send reminder/i)).toBeInTheDocument();
    // Appointment-linked mode never shows the raw-contact name/phone inputs.
    expect(within(dialog).queryByLabelText(/^name$/i)).not.toBeInTheDocument();
  });

  // ── Add to Calendar (.ics) ──────────────────────────────────────────────────

  it("clicking 'Add to Calendar' downloads the .ics file with auth headers, not a plain link navigation", async () => {
    const user = userEvent.setup();
    renderPage("appt-001", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /add to calendar/i }));

    expect(downloadAuthenticatedFile).toHaveBeenCalledWith(
      "appointments/appt-001/calendar.ics", "appointment-appt-001.ics", "fake-token", "s-001",
    );
  });

  it("shows an error toast when the .ics download fails", async () => {
    vi.mocked(downloadAuthenticatedFile).mockRejectedValueOnce(new Error("boom"));
    const user = userEvent.setup();
    renderPage("appt-001", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /add to calendar/i }));

    expect(toast.error).toHaveBeenCalledWith("Couldn't download the calendar file. Please try again.");
  });

  // ── Artist assignment ───────────────────────────────────────────────────────

  it("owner sees an editable Artist select and assigning one calls the mutation and shows a success toast", async () => {
    const user = userEvent.setup();
    renderPage("appt-006", Role.Owner);

    const trigger = await screen.findByLabelText(/assigned artist/i);
    await user.click(trigger);
    await user.click(await screen.findByRole("option", { name: /new artist/i }));

    await waitFor(() => expect(toast.success).toHaveBeenCalledWith("Artist assigned."));
  });

  it("non-owner sees the artist's name as plain text, not a select", async () => {
    renderPage("appt-001", Role.Artist);
    await screen.findByText("90 min");
    expect(screen.queryByLabelText(/assigned artist/i)).not.toBeInTheDocument();
  });

  it("non-owner sees amber 'Unassigned' when no artist is assigned", async () => {
    renderPage("appt-006", Role.Artist);
    expect(await screen.findByText(/unassigned/i)).toBeInTheDocument();
  });

  it("Confirm button is replaced with a hint when the appointment has no artist assigned", async () => {
    renderPage("appt-006", Role.Owner);
    await screen.findByText("90 min");
    expect(screen.queryByRole("button", { name: /confirm appointment/i })).not.toBeInTheDocument();
    expect(screen.getByText(/assign an artist above before this can be confirmed/i)).toBeInTheDocument();
  });

  it("Send Reminder button is absent when the appointment has no artist assigned", async () => {
    renderPage("appt-006", Role.Artist);
    await screen.findByText("90 min");
    expect(screen.queryByRole("button", { name: /send reminder/i })).not.toBeInTheDocument();
  });
});

// ── Opened directly (email, notification, new tab) — G-15 ───────────────────────
// With no in-app page behind it, "back" must not leave TattooOS: it goes to the schedule.

function renderPageDirect(apptId: string, role: Role = Role.Artist) {
  render(
    <Provider store={makeStore(role)}>
      <MemoryRouter initialEntries={[`/appointments/${apptId}`]}>
        <Routes>
          <Route path="/appointments/:id" element={<AppointmentDetailPage />} />
          <Route path="/schedule" element={<div data-testid="schedule-page" />} />
          <Route path="*" element={<div data-testid="back-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

describe("AppointmentDetailPage opened directly", () => {
  it("back button goes to the schedule instead of leaving the app", async () => {
    const user = userEvent.setup();
    renderPageDirect("appt-001", Role.Artist);
    await screen.findByText("90 min");
    await user.click(screen.getByRole("button", { name: /back/i }));
    expect(await screen.findByTestId("schedule-page")).toBeInTheDocument();
  });

  it("after cancelling, goes to the schedule instead of leaving the app", async () => {
    const user = userEvent.setup();
    renderPageDirect("appt-002", Role.Artist);
    await user.click(await screen.findByRole("button", { name: /cancel appointment/i }));
    const dialog = screen.getByRole("dialog");
    await user.click(within(dialog).getByRole("button", { name: /^cancel appointment$/i }));
    expect(await screen.findByTestId("schedule-page")).toBeInTheDocument();
  });
});

/** S01: hold GET /studios/me back so the window before the studio's zone arrives can be looked at directly. */
function holdStudio() {
  server.use(http.get("http://localhost/api/v1/studios/me", async () => {
    await delay(400);
    return HttpResponse.json({ id: "s-001", timezone: "America/New_York", currency: "EUR" });
  }));
}

describe("AppointmentDetailPage — first paint (S01)", () => {
  it("reads 'Date & time' as pending until the studio's zone loads, never in the viewer's zone", async () => {
    holdStudio();
    server.use(http.get("http://localhost/api/v1/appointments/:id", () =>
      HttpResponse.json({ ...APPT_PENDING, date: "2026-06-15T20:00:00Z" })));
    renderPage("appt-001");

    await screen.findByText("Date & time");
    expect(screen.queryByText(/15 June 2026/)).not.toBeInTheDocument();
    expect(screen.getAllByText(STUDIO_TIME_PENDING).length).toBeGreaterThan(0);
    const expected = new Date("2026-06-15T20:00:00Z").toLocaleString("en-GB", {
      weekday: "long", day: "numeric", month: "long", year: "numeric",
      hour: "2-digit", minute: "2-digit", timeZone: "America/New_York",
    });
    expect(await screen.findByText(expected)).toBeInTheDocument();
  });
});

describe("D05 phase 4b: write controls during a support session", () => {
  afterEach(() => { supportSession = false; });

  it("a write control is shown but turned off, saying why, during a support session, and on outside one", async () => {
    supportSession = true;
    const first = renderPage("appt-001");
    await Promise.resolve();
    const gated = await screen.findByRole("button", { name: /^reschedule$/i }, { timeout: 5000 });
    expect(gated).toHaveAttribute("aria-disabled", "true");
    expect(gated).toHaveAccessibleDescription(
      "This is a read-only support session: changes are turned off. End the session to make changes as yourself.");
    void first;
    cleanup();

    supportSession = false;
    renderPage("appt-001");
    await Promise.resolve();
    const open = await screen.findByRole("button", { name: /^reschedule$/i }, { timeout: 5000 });
    expect(open).not.toHaveAttribute("aria-disabled", "true");
  });
});
