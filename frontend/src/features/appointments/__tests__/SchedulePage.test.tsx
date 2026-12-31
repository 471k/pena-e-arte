import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { Toaster } from "sonner";

import { downloadAuthenticatedFile } from "@/shared/utils/downloadAuthenticatedFile";
import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { remindersApi } from "@/features/reminders/remindersApi";
import { artistsApi } from "@/features/artists/artistsApi";
import { billingApi } from "@/features/billing/billingApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { SchedulePage } from "@/features/appointments/components/SchedulePage";

import type { AppointmentResponse } from "@/features/appointments/appointment.types";
import { addWallDays, formatWallDate, studioMidnight, studioWallDate, studioWeekStart, type WallDate } from "@/shared/utils/studioDay";
import { Role } from "@/shared/types/roles";

// ── SignalR mock ───────────────────────────────────────────────────────────────

vi.mock("@microsoft/signalr", () => {
  function HubConnectionBuilder(this: Record<string, unknown>) {
    this.withUrl                = vi.fn().mockReturnValue(this);
    this.withAutomaticReconnect = vi.fn().mockReturnValue(this);
    this.configureLogging       = vi.fn().mockReturnValue(this);
    this.build = vi.fn(() => ({
      on:     vi.fn(),
      start:  vi.fn().mockResolvedValue(undefined),
      invoke: vi.fn().mockResolvedValue(undefined),
      stop:   vi.fn().mockResolvedValue(undefined),
    }));
  }
  return { HubConnectionBuilder, LogLevel: { Warning: 2 } };
});

vi.mock("@/shared/utils/downloadAuthenticatedFile", () => ({
  downloadAuthenticatedFile: vi.fn().mockResolvedValue(undefined),
}));

// ── Seed data ──────────────────────────────────────────────────────────────────

// An appointment that falls on today, 10:00 on the STUDIO's calendar (the stub's Europe/Tirane), not the runner's:
// the schedule shows the studio's day (S01). Seeding the runner's day failed CI every night from 23:00 to 24:00 UTC,
// when Tirane is already on the next day (main, 22 Nov 23:10 UTC, run 45081647707). +10 h is 09:00 or 11:00 on
// a DST-change day, still the same day.
const todayStart = new Date(
  studioMidnight(studioWallDate(new Date(), "Europe/Tirane"), "Europe/Tirane").getTime() + 10 * 3_600_000,
);
const todayEnd = new Date(todayStart.getTime() + 3_600_000);

const APPT_TODAY: AppointmentResponse = {
  id: "appt-001", studioId: "s-001",
  artistId: "a-001", clientId: "c-001",
  date:            todayStart.toISOString(),
  endDate:         todayEnd.toISOString(),
  durationMinutes: 60,
  status:          "Pending",
  depositStatus:   "Pending",
  depositAmount:   0,
  notes:           "Dragon sleeve sketch",
  createdAt:       "2024-01-01T00:00:00Z",
};

const APPT_CONFIRMED: AppointmentResponse = {
  ...APPT_TODAY,
  id:     "appt-002",
  status: "Confirmed",
  notes:  null,
};

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  http.get("http://localhost/api/v1/appointments", () =>
    HttpResponse.json([]),
  ),
  http.patch("http://localhost/api/v1/appointments/:id/confirm", ({ params }) =>
    HttpResponse.json({ ...APPT_TODAY, id: params.id as string, status: "Confirmed" }),
  ),
  http.patch("http://localhost/api/v1/appointments/:id/complete", ({ params }) =>
    HttpResponse.json({ ...APPT_CONFIRMED, id: params.id as string, status: "Completed" }),
  ),
  http.patch("http://localhost/api/v1/appointments/:id/no-show", ({ params }) =>
    HttpResponse.json({ ...APPT_CONFIRMED, id: params.id as string, status: "NoShow" }),
  ),
  http.delete("http://localhost/api/v1/appointments/:id", () =>
    new HttpResponse(null, { status: 204 }),
  ),
  http.get("http://localhost/api/v1/reminders", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/studios/me", () =>
    HttpResponse.json({ id: "s-001", timezone: "Europe/Tirane", currency: "EUR" }),
  ),
  http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json({ status: "Active" })),
  // The owner's own artist row: an owner's `?artistId=` is artist mode only when it is this id.
  http.get("http://localhost/api/v1/artists/me", () => HttpResponse.json({ id: "my-own-artist-id" })),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => {
  server.resetHandlers();
  cleanup();
  vi.mocked(downloadAuthenticatedFile).mockClear();
  vi.mocked(downloadAuthenticatedFile).mockResolvedValue(undefined);
});
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore(role: Role = Role.Artist) {
  return configureStore({
    reducer: {
      auth:                          authReducer,
      ui:                            uiReducer,
      [appointmentsApi.reducerPath]: appointmentsApi.reducer,
      [remindersApi.reducerPath]:    remindersApi.reducer,
      [artistsApi.reducerPath]:      artistsApi.reducer,
      [studiosApi.reducerPath]:      studiosApi.reducer,
      [billingApi.reducerPath]:      billingApi.reducer,
    },
    middleware: (gd) => gd().concat(
      appointmentsApi.middleware, remindersApi.middleware, artistsApi.middleware, studiosApi.middleware, billingApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u-001", email: "test@test.com" }, token: "fake-token", tenantId: "s-001", role, pendingReferralCode: null, impersonation: null } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

function renderPage(role: Role = Role.Artist, initialPath = "/") {
  render(
    <Provider store={makeStore(role)}>
      <Toaster />
      <MemoryRouter initialEntries={[initialPath]}>
        <Routes>
          <Route path="/"                 element={<SchedulePage />} />
          <Route path="/appointments/:id" element={<div data-testid="detail-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

// Helper: build a week label for the current week
// The studio's week (the stub's Europe/Tirane), not the runner's: since S01 the schedule is laid out on
// the studio's wall calendar.
function currentWeekLabel(): RegExp {
  const monday = studioWeekStart(new Date(), "Europe/Tirane");
  const fmt = (d: WallDate) => formatWallDate(d, { day: "numeric", month: "short", year: "numeric" });
  return new RegExp(`${fmt(monday)}.*${fmt(addWallDays(monday, 6))}`);
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("SchedulePage", () => {

  it("renders the 'Schedule' heading", () => {
    renderPage();
    expect(screen.getByText("Schedule")).toBeInTheDocument();
  });

  it("shows the current week label in the header", async () => {
    // A fixed clock (clock-flake class): Wed 18 Nov 2026 is in the studio's week of 16–22 Nov.
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date("2026-11-18T12:00:00Z"));
    try {
      renderPage();
      expect(await screen.findByText(/16 Nov 2026.*22 Nov 2026/)).toBeInTheDocument();
    } finally {
      vi.useRealTimers();
    }
  });

  it("shows a skeleton while fetching", () => {
    renderPage();
    expect(screen.getByRole("main", { name: /loading schedule/i })).toBeInTheDocument();
  });

  it("shows an error message when the fetch fails", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json({ message: "error" }, { status: 500 }),
      ),
    );
    renderPage();
    expect(await screen.findByText(/failed to load appointments/i)).toBeInTheDocument();
  });

  it("shows week-level empty state when no appointments exist", async () => {
    renderPage();
    expect(await screen.findByText("No appointments this week")).toBeInTheDocument();
  });

  it("renders an AppointmentCard for today's appointment", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPT_TODAY]),
      ),
    );
    renderPage();
    await screen.findByText("1 appointment");
    // The card formats in the studio's timezone (the mocked studios/me says Europe/Tirane), and
    // falls back to the browser's until that response arrives. Expect the studio-timezone time and
    // wait for it, instead of comparing against the test machine's local time right after first
    // render, which only passed when the studio had not loaded yet.
    const time = APPT_TODAY.date;
    const formatted = new Date(time).toLocaleTimeString("en-GB", { hour: "2-digit", minute: "2-digit", timeZone: "Europe/Tirane" });
    expect(await screen.findByText(new RegExp(formatted))).toBeInTheDocument();
  });

  it("shows appointment notes on the card", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPT_TODAY]),
      ),
    );
    renderPage();
    expect(await screen.findByText("Dragon sleeve sketch")).toBeInTheDocument();
  });

  it("today day heading badge is shown", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPT_TODAY]),
      ),
    );
    renderPage();
    await screen.findByText(/1 appointment/i);
    // "Today" appears in both the header button and the day column badge
    expect(screen.getAllByText("Today").length).toBeGreaterThanOrEqual(2);
  });

  it("the 'Today' button is disabled on the current week", async () => {
    renderPage();
    await screen.findByText("No appointments this week");
    expect(screen.getByRole("button", { name: /today/i })).toBeDisabled();
  });

  it("clicking 'Next week' then 'Today' re-enables the button and returns to current week", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("No appointments this week");

    await user.click(screen.getByRole("button", { name: /next week/i }));
    const todayBtn = screen.getByRole("button", { name: /today/i });
    expect(todayBtn).not.toBeDisabled();

    await user.click(todayBtn);
    expect(screen.getByRole("button", { name: /today/i })).toBeDisabled();
  });

  it("clicking 'Previous week' shows an earlier week label", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("No appointments this week");

    const labelBefore = screen.getByText(currentWeekLabel()).textContent;
    await user.click(screen.getByRole("button", { name: /previous week/i }));
    const labelAfter = screen.getByText(/.+–.+/i).textContent;
    expect(labelBefore).not.toBe(labelAfter);
  });

  // ── AppointmentCard role-based actions ─────────────────────────────────────

  it("artist sees 'Confirm' button for a Pending appointment", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPT_TODAY]),
      ),
    );
    renderPage(Role.Artist);
    expect(await screen.findByRole("button", { name: /confirm/i })).toBeInTheDocument();
  });

  it("artist does NOT see 'Confirm' for a Confirmed appointment", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPT_CONFIRMED]),
      ),
    );
    renderPage(Role.Artist);
    await screen.findByText(/1 appointment/i);
    expect(screen.queryByRole("button", { name: /confirm/i })).not.toBeInTheDocument();
  });

  it("artist sees 'Complete' button for a Confirmed appointment", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPT_CONFIRMED]),
      ),
    );
    renderPage(Role.Artist);
    expect(await screen.findByRole("button", { name: /complete/i })).toBeInTheDocument();
  });

  it("artist sees cancel button (trash icon) for a confirmed appointment", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([{ ...APPT_TODAY, status: "Confirmed" }]),
      ),
    );
    renderPage(Role.Artist);
    expect(await screen.findByRole("button", { name: /cancel appointment/i })).toBeInTheDocument();
  });

  // A booking request is declined, not cancelled (28 Oct 2026).
  it("the trash button on a booking request declines it", async () => {
    let declined = false;
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPT_TODAY]),
      ),
      http.patch("http://localhost/api/v1/appointments/:id/decline", () => {
        declined = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const user = userEvent.setup();
    renderPage(Role.Artist);
    await user.click(await screen.findByRole("button", { name: /decline request/i }));
    expect(screen.getByText("Decline?")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /yes/i }));
    await waitFor(() => expect(declined).toBe(true));
  });

  // 28 Oct 2026: a no-deposit booking read "Deposit: ALL 0 · Pending" and offered "Charge".
  it("shows no deposit line and no Charge button when the booking has no deposit", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPT_TODAY]),
      ),
    );
    renderPage(Role.Owner);
    await screen.findByRole("button", { name: /decline request/i });
    expect(screen.queryByText(/deposit:/i)).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /charge/i })).not.toBeInTheDocument();
  });

  it("client does NOT see action buttons on the schedule (no artist access)", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPT_TODAY]),
      ),
    );
    renderPage(Role.Client);
    await screen.findAllByText("No appointments");
    // APPT_TODAY is for today but client has no action buttons
    expect(screen.queryByRole("button", { name: /confirm/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /cancel appointment/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /decline request/i })).not.toBeInTheDocument();
  });

  it("S03: an appointment opens from the keyboard — Tab to its named link, Enter", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([{ ...APPT_TODAY, clientName: "Ana Lopes" }]),
      ),
    );
    const user = userEvent.setup();
    renderPage(Role.Artist);
    const link = await screen.findByRole("link", { name: /ana lopes/i });
    expect(link).toHaveAttribute("href", "/appointments/appt-001");
    // The card is not itself a control, and its actions are siblings of the link, not inside it.
    expect(link.closest('[role="button"]')).toBeNull();
    expect(link.querySelector("button")).toBeNull();
    link.focus();
    await user.keyboard("{Enter}");
    expect(await screen.findByTestId("detail-page")).toBeInTheDocument();
  });

  it("a card's action button runs its action and does not open the appointment", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([{ ...APPT_TODAY, status: "Confirmed" }]),
      ),
    );
    const user = userEvent.setup();
    renderPage(Role.Artist);
    await user.click(await screen.findByRole("button", { name: /cancel appointment/i }));
    expect(screen.getByText("Cancel?")).toBeInTheDocument();
    expect(screen.queryByTestId("detail-page")).not.toBeInTheDocument();
  });

  it("confirming an appointment calls the confirm mutation", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPT_TODAY]),
      ),
    );
    const user = userEvent.setup();
    renderPage(Role.Artist);
    const confirmBtn = await screen.findByRole("button", { name: /confirm/i });
    await user.click(confirmBtn);
    // No error toast should appear
    expect(screen.queryByText(/failed/i)).not.toBeInTheDocument();
  });

  it("cancel button shows inline confirmation", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([{ ...APPT_TODAY, status: "Confirmed" }]),
      ),
    );
    const user = userEvent.setup();
    renderPage(Role.Artist);
    const cancelBtn = await screen.findByRole("button", { name: /cancel appointment/i });
    await user.click(cancelBtn);
    expect(screen.getByText("Cancel?")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /yes/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^no$/i })).toBeInTheDocument();
  });

  it("'No' on cancel inline confirmation dismisses it", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([{ ...APPT_TODAY, status: "Confirmed" }]),
      ),
    );
    const user = userEvent.setup();
    renderPage(Role.Artist);
    await user.click(await screen.findByRole("button", { name: /cancel appointment/i }));
    await user.click(screen.getByRole("button", { name: /^no$/i }));
    expect(screen.queryByText("Cancel?")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /cancel appointment/i })).toBeInTheDocument();
  });

  it("owner sees 'Charge' button when deposit is pending", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([{ ...APPT_TODAY, depositAmount: 50, depositStatus: "Pending" }]),
      ),
    );
    renderPage(Role.Owner);
    // It opens a page, so it is a link (docs/03: "links navigate"), styled as a button.
    const charge = await screen.findByRole("link", { name: /charge/i });
    expect(charge.getAttribute("href")).toMatch(/^\/payments\/new\?appointmentId=appt-001/);
  });

  it("'Deposit' status badge is shown in the card when deposit has been paid", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([{ ...APPT_TODAY, depositAmount: 50, depositStatus: "Paid" }]),
      ),
    );
    renderPage(Role.Artist);
    const card = await screen.findByText(/deposit:/i);
    expect(within(card.closest("[class]") as HTMLElement).getByText("Paid")).toBeInTheDocument();
  });

  // ── Quick Reminder ──────────────────────────────────────────────────────────

  it("clicking 'Quick reminder' opens the reminder dialog in raw-contact mode", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("No appointments this week");

    await user.click(screen.getByRole("button", { name: /quick reminder/i }));

    const dialog = screen.getByRole("dialog");
    expect(within(dialog).getByText(/send reminder/i)).toBeInTheDocument();
    // Raw-contact mode shows the name/phone inputs since there's no linked appointment/client.
    expect(within(dialog).getByLabelText(/^name$/i)).toBeInTheDocument();
    expect(within(dialog).getByLabelText(/^phone$/i)).toBeInTheDocument();
  });

  it("owner in the plain owner view does NOT see 'Quick reminder' (no artist context, no picker)", async () => {
    renderPage(Role.Owner);
    await screen.findByText("No appointments this week");

    expect(screen.queryByRole("button", { name: /quick reminder/i })).not.toBeInTheDocument();
  });

  it("owner in their own Artist view (?artistId=) DOES see 'Quick reminder'", async () => {
    renderPage(Role.Owner, "/?artistId=my-own-artist-id");
    await screen.findByText("No appointments this week");

    expect(screen.getByRole("button", { name: /quick reminder/i })).toBeInTheDocument();
  });

  it("owner's Quick reminder names their own artist in the request", async () => {
    let capturedBody: Record<string, unknown> | null = null;
    server.use(
      http.post("http://localhost/api/v1/reminders", async ({ request }) => {
        capturedBody = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({
          id: "r-1", status: "Sent", scheduledFor: new Date().toISOString(),
          recipientName: "Test", recipientPhone: "+355690000000", failureReason: null,
        });
      }),
    );
    const user = userEvent.setup();
    renderPage(Role.Owner, "/?artistId=my-own-artist-id");
    await screen.findByText("No appointments this week");

    await user.click(screen.getByRole("button", { name: /quick reminder/i }));
    const dialog = screen.getByRole("dialog");
    await user.type(within(dialog).getByLabelText(/^name$/i), "Test");
    await user.type(within(dialog).getByLabelText(/^phone$/i), "691234567"); // Albanian: the default when the studio has no country
    await user.click(within(dialog).getByRole("button", { name: /send now/i }));

    await waitFor(() => expect(capturedBody).toMatchObject({ artistId: "my-own-artist-id" }));
  });

  it("admin never sees 'Quick reminder', even with an artistId in the URL", async () => {
    renderPage(Role.Admin, "/?artistId=some-artist");
    await screen.findByText("No appointments this week");

    expect(screen.queryByRole("button", { name: /quick reminder/i })).not.toBeInTheDocument();
  });

  // ── Export CSV ──────────────────────────────────────────────────────────────

  it("owner sees an Export CSV button", async () => {
    renderPage(Role.Owner);
    await screen.findByText("No appointments this week");
    expect(screen.getByRole("button", { name: /export csv/i })).toBeInTheDocument();
  });

  it("artist does NOT see the Export CSV button", async () => {
    renderPage(Role.Artist);
    await screen.findByText("No appointments this week");
    expect(screen.queryByRole("button", { name: /export csv/i })).not.toBeInTheDocument();
  });

  it("clicking Export CSV downloads appointments.csv from the export endpoint", async () => {
    const user = userEvent.setup();
    renderPage(Role.Owner);
    await screen.findByText("No appointments this week");

    await user.click(screen.getByRole("button", { name: /export csv/i }));

    expect(downloadAuthenticatedFile).toHaveBeenCalledWith(
      "appointments/export.csv", "appointments.csv", "fake-token", "s-001",
    );
  });

  it("shows an error toast when the CSV export fails", async () => {
    vi.mocked(downloadAuthenticatedFile).mockRejectedValueOnce(new Error("boom"));
    const user = userEvent.setup();
    renderPage(Role.Owner);
    await screen.findByText("No appointments this week");

    await user.click(screen.getByRole("button", { name: /export csv/i }));

    expect(await screen.findByText(/couldn't export appointments/i)).toBeInTheDocument();
  });

  // ── Owner viewing via their own artist-mode nav (2026-09-17) ────────────────

  it("forwards ?artistId= from the URL to the appointments request", async () => {
    let capturedArtistId: string | null = null;
    server.use(
      http.get("http://localhost/api/v1/appointments", ({ request }) => {
        capturedArtistId = new URL(request.url).searchParams.get("artistId");
        return HttpResponse.json([]);
      }),
    );

    renderPage(Role.Owner, "/?artistId=my-own-artist-id");
    await screen.findByText("No appointments this week");

    expect(capturedArtistId).toBe("my-own-artist-id");
  });

  it("does not send an artistId when the URL has none", async () => {
    let capturedArtistId: string | null = null;
    server.use(
      http.get("http://localhost/api/v1/appointments", ({ request }) => {
        capturedArtistId = new URL(request.url).searchParams.get("artistId");
        return HttpResponse.json([]);
      }),
    );

    renderPage(Role.Owner, "/");
    await screen.findByText("No appointments this week");

    expect(capturedArtistId).toBeNull();
  });
});

// ── E04c (A06): availability is one step from the schedule ──────────────────────

describe("SchedulePage — Availability link (E04c)", () => {
  it("an artist gets a link to their working hours and time off", async () => {
    renderPage(Role.Artist);
    await screen.findByText("No appointments this week");

    const link = screen.getByRole("link", { name: /availability/i });
    expect(link).toHaveAttribute("href", "/schedule/availability");
    expect(link).toHaveAttribute("data-tour", "artist-availability-link");
  });

  it("an owner in their own artist view keeps their artist on the link", async () => {
    renderPage(Role.Owner, "/?artistId=my-own-artist-id");
    await screen.findByText("No appointments this week");

    expect(screen.getByRole("link", { name: /availability/i }))
      .toHaveAttribute("href", "/schedule/availability?artistId=my-own-artist-id");
  });

  it("the plain owner view has no artist context, so no link", async () => {
    renderPage(Role.Owner);
    await screen.findByText("No appointments this week");

    expect(screen.queryByRole("link", { name: /availability/i })).not.toBeInTheDocument();
  });
});
