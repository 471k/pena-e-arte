import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { toast } from "sonner";

import authReducer from "@/features/auth/authSlice";
import { remindersApi } from "@/features/reminders/remindersApi";
import { artistsApi } from "@/features/artists/artistsApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { ReminderDialog } from "@/features/reminders/components/ReminderDialog";
import type { ManualReminderResponse } from "@/features/reminders/reminder.types";
import type { ArtistResponse } from "@/features/artists/artistsApi";

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

const SCHEDULED: ManualReminderResponse = {
  id: "rem-001", appointmentId: "appt-001", clientId: "client-001",
  recipientName: "Ana Silva", recipientPhone: "+351910000001",
  message: null, scheduledFor: "2026-09-01T10:00:00.000Z",
  status: "Scheduled", sentAt: null, createdAt: "2026-08-01T00:00:00.000Z",
};

const SENT: ManualReminderResponse = {
  ...SCHEDULED, id: "rem-002", status: "Sent", sentAt: "2026-08-01T10:00:00.000Z",
};

const FAILED_OPT_OUT: ManualReminderResponse = {
  ...SCHEDULED, id: "rem-003", status: "Failed", failureReason: "SmsOptOut",
};

const ARTIST: ArtistResponse = {
  id: "artist-001", studioId: "t1",
  firstName: "Luna", lastName: "Artista",
  email: "luna@studio.test", specializations: [],
  hourlyRate: null, portfolioImages: [],
  isActive: true, avatarUrl: null, slug: null,
  userId: null,
  createdAt: "2024-01-01T00:00:00Z", updatedAt: "2024-01-01T00:00:00Z",
};

const server = setupServer(
  http.get("http://localhost/api/v1/reminders", () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/artists", () => HttpResponse.json([ARTIST])),
  http.get("http://localhost/api/v1/studios/me", () =>
    HttpResponse.json({ id: "stud-0001", timezone: "Europe/Lisbon", currency: "EUR", countryCode: "PT" }),
  ),
  http.post("http://localhost/api/v1/reminders", async ({ request }) => {
    const body = (await request.json()) as Record<string, unknown>;
    return HttpResponse.json({
      id: "rem-new", appointmentId: body.appointmentId ?? null, clientId: body.clientId ?? null,
      recipientName: body.recipientName ?? "Ana Silva", recipientPhone: body.recipientPhone ?? "+351910000001",
      message: body.message ?? null, scheduledFor: body.scheduledFor ?? new Date().toISOString(),
      status: "Scheduled", sentAt: null, createdAt: new Date().toISOString(),
    });
  }),
  http.delete("http://localhost/api/v1/reminders/:id", () => new HttpResponse(null, { status: 204 })),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); vi.clearAllMocks(); });
afterAll(() => server.close());

function makeStore(role: string = "artist") {
  return configureStore({
    reducer: {
      auth: authReducer,
      [remindersApi.reducerPath]: remindersApi.reducer,
      [artistsApi.reducerPath]: artistsApi.reducer,
      [studiosApi.reducerPath]: studiosApi.reducer,
    },
    middleware: (gd) => gd().concat(remindersApi.middleware, artistsApi.middleware, studiosApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "test@test.com" }, token: "fake", tenantId: "t1", role } as any,
    },
  });
}

function renderDialog(props: Partial<React.ComponentProps<typeof ReminderDialog>> = {}, role: string = "artist") {
  const onOpenChange = vi.fn();
  render(
    <Provider store={makeStore(role)}>
      <ReminderDialog open onOpenChange={onOpenChange} {...props} />
    </Provider>,
  );
  return { onOpenChange };
}

describe("ReminderDialog", () => {
  // ── Raw-contact vs linked mode ──────────────────────────────────────────────

  it("raw-contact mode (no appointmentId/clientId) shows name/phone inputs", () => {
    renderDialog();
    expect(screen.getByLabelText(/^name$/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/^phone$/i)).toBeInTheDocument();
  });

  it("appointment-linked mode does not show name/phone inputs", () => {
    renderDialog({ appointmentId: "appt-001" });
    expect(screen.queryByLabelText(/^name$/i)).not.toBeInTheDocument();
    expect(screen.queryByLabelText(/^phone$/i)).not.toBeInTheDocument();
  });

  it("client-linked mode does not show name/phone inputs", () => {
    renderDialog({ clientId: "client-001" });
    expect(screen.queryByLabelText(/^name$/i)).not.toBeInTheDocument();
  });

  it("names an appointment only when there is one", () => {
    renderDialog({ clientId: "client-001" });
    expect(screen.getByText("Send this client a text message.")).toBeInTheDocument();
    expect(screen.queryByText(/about this appointment/i)).not.toBeInTheDocument();
    cleanup();
    renderDialog({ clientId: "client-001", appointmentId: "appt-001" });
    expect(screen.getByText("Send a one-off SMS reminder about this appointment.")).toBeInTheDocument();
  });

  // ── Artist picker (client-linked, no authoritative artist source) ──────────

  it("owner sending to a client with no assigned artist sees an Artist picker", async () => {
    renderDialog({ clientId: "client-001" }, "owner");
    expect(await screen.findByLabelText("Artist")).toBeInTheDocument();
  });

  it("does not show an Artist picker when the caller is an artist", () => {
    renderDialog({ clientId: "client-001" }, "artist");
    expect(screen.queryByLabelText("Artist")).not.toBeInTheDocument();
  });

  it("does not show an Artist picker when artistId is already known", () => {
    renderDialog({ clientId: "client-001", artistId: "artist-001" }, "owner");
    expect(screen.queryByLabelText("Artist")).not.toBeInTheDocument();
  });

  it("does not show an Artist picker in raw-contact mode", () => {
    renderDialog({}, "owner");
    expect(screen.queryByLabelText("Artist")).not.toBeInTheDocument();
  });

  it("submit is disabled until an artist is picked, then enabled once one is chosen", async () => {
    const user = userEvent.setup();
    renderDialog({ clientId: "client-001" }, "owner");

    expect(screen.getByRole("button", { name: /send now/i })).toBeDisabled();

    await user.click(await screen.findByLabelText("Artist"));
    await user.click(await screen.findByRole("option", { name: "Luna Artista" }));

    expect(screen.getByRole("button", { name: /send now/i })).not.toBeDisabled();
  });

  it("submitting with a picked artist includes its id in the create request", async () => {
    let capturedBody: Record<string, unknown> | null = null;
    server.use(
      http.post("http://localhost/api/v1/reminders", async ({ request }) => {
        capturedBody = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ ...SCHEDULED, id: "rem-new" });
      }),
    );
    const user = userEvent.setup();
    renderDialog({ clientId: "client-001" }, "owner");

    await user.click(await screen.findByLabelText("Artist"));
    await user.click(await screen.findByRole("option", { name: "Luna Artista" }));
    await user.click(screen.getByRole("button", { name: /send now/i }));

    await waitFor(() => expect(capturedBody).toMatchObject({ artistId: "artist-001" }));
  });

  // ── Send now / Schedule toggle ──────────────────────────────────────────────

  it("date picker is hidden until 'Schedule for later' is toggled on", () => {
    renderDialog({ appointmentId: "appt-001" });
    expect(screen.queryByLabelText(/send at/i)).not.toBeInTheDocument();
  });

  it("toggling 'Schedule for later' reveals the date picker", async () => {
    const user = userEvent.setup();
    renderDialog({ appointmentId: "appt-001" });

    await user.click(screen.getByRole("switch"));

    expect(screen.getByLabelText(/send at/i)).toBeInTheDocument();
  });

  it("submit button reads 'Send now' by default and 'Schedule reminder' once scheduled", async () => {
    const user = userEvent.setup();
    renderDialog({ appointmentId: "appt-001" });

    expect(screen.getByRole("button", { name: /send now/i })).toBeInTheDocument();

    await user.click(screen.getByRole("switch"));

    expect(screen.getByRole("button", { name: /schedule reminder/i })).toBeInTheDocument();
  });

  it("clearing the scheduled-for date disables submit instead of leaving it enabled", async () => {
    const user = userEvent.setup();
    renderDialog({ appointmentId: "appt-001" });

    await user.click(screen.getByRole("switch"));
    const dateInput = screen.getByLabelText(/send at/i);
    await user.clear(dateInput);

    expect(screen.getByRole("button", { name: /schedule reminder/i })).toBeDisabled();
  });

  it("S01: 'Send at' is read on the studio's clock — 22:00 at a Tokyo studio schedules 13:00 UTC", async () => {
    let scheduledFor: unknown = null;
    server.use(
      http.get("http://localhost/api/v1/studios/me", () =>
        HttpResponse.json({ id: "stud-0001", timezone: "Asia/Tokyo", currency: "EUR", countryCode: "PT" })),
      http.post("http://localhost/api/v1/reminders", async ({ request }) => {
        scheduledFor = ((await request.json()) as Record<string, unknown>).scheduledFor;
        return HttpResponse.json({ ...SCHEDULED, id: "rem-tokyo" });
      }),
    );
    const user = userEvent.setup();
    renderDialog({ appointmentId: "appt-001" });

    await user.click(screen.getByRole("switch"));
    expect(await screen.findByText(/studio time, Asia\/Tokyo/)).toBeInTheDocument();
    const dateInput = screen.getByLabelText(/send at/i);
    await waitFor(() => expect(dateInput).toBeEnabled());
    await user.clear(dateInput);
    await user.type(dateInput, "2030-03-05T22:00");
    await user.click(screen.getByRole("button", { name: /schedule reminder/i }));

    await waitFor(() => expect(scheduledFor).toBe("2030-03-05T13:00:00.000Z"));
  });

  it("S01: until the studio's zone loads the 'Send at' field is disabled and says so", async () => {
    server.use(
      http.get("http://localhost/api/v1/studios/me", async () => {
        await new Promise((r) => setTimeout(r, 5000));
        return HttpResponse.json({ id: "stud-0001", timezone: "Asia/Tokyo" });
      }),
    );
    const user = userEvent.setup();
    renderDialog({ appointmentId: "appt-001" });

    await user.click(screen.getByRole("switch"));
    expect(screen.getByLabelText(/send at/i)).toBeDisabled();
    expect(screen.getByText(/Loading the studio.s time zone/)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /schedule reminder/i })).toBeDisabled();
  });

  // ── Submit gating ────────────────────────────────────────────────────────────

  it("submit is disabled in raw-contact mode until both name and phone are filled", async () => {
    const user = userEvent.setup();
    renderDialog();

    expect(screen.getByRole("button", { name: /send now/i })).toBeDisabled();

    await user.type(screen.getByLabelText(/^name$/i), "Wendy");
    expect(screen.getByRole("button", { name: /send now/i })).toBeDisabled();

    await user.type(screen.getByLabelText(/^phone$/i), "912345678");
    expect(screen.getByRole("button", { name: /send now/i })).not.toBeDisabled();
  });

  it("submit stays disabled and shows an inline error while the phone is invalid, then enables once valid", async () => {
    const user = userEvent.setup();
    renderDialog();

    await user.type(screen.getByLabelText(/^name$/i), "Wendy");
    await user.type(screen.getByLabelText(/^phone$/i), "912");

    expect(await screen.findByText(/enter a valid phone number/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /send now/i })).toBeDisabled();

    await user.type(screen.getByLabelText(/^phone$/i), "345678");

    expect(screen.queryByText(/enter a valid phone number/i)).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /send now/i })).not.toBeDisabled();
  });

  it("submit is enabled immediately in appointment-linked mode (recipient is implicit)", () => {
    renderDialog({ appointmentId: "appt-001" });
    expect(screen.getByRole("button", { name: /send now/i })).not.toBeDisabled();
  });

  // ── Submit flow ──────────────────────────────────────────────────────────────

  it("submitting a raw-contact reminder calls the create mutation and shows a success toast", async () => {
    const user = userEvent.setup();
    renderDialog();

    await user.type(screen.getByLabelText(/^name$/i), "Wendy");
    await user.type(screen.getByLabelText(/^phone$/i), "912345678");
    await user.click(screen.getByRole("button", { name: /send now/i }));

    await waitFor(() => expect(toast.success).toHaveBeenCalledWith("Reminder sent."));
  });

  it("submitting a raw-contact reminder sends the correct E.164 phone value", async () => {
    let capturedBody: Record<string, unknown> | null = null;
    server.use(
      http.post("http://localhost/api/v1/reminders", async ({ request }) => {
        capturedBody = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json({ ...SCHEDULED, id: "rem-new" });
      }),
    );
    const user = userEvent.setup();
    renderDialog();

    await user.type(screen.getByLabelText(/^name$/i), "Wendy");
    await user.type(screen.getByLabelText(/^phone$/i), "912345678");
    await user.click(screen.getByRole("button", { name: /send now/i }));

    await waitFor(() => expect(capturedBody).toMatchObject({ recipientPhone: "+351912345678" }));
  });

  it("a failed create shows an error toast", async () => {
    server.use(
      http.post("http://localhost/api/v1/reminders", () =>
        HttpResponse.json({ message: "Quota exceeded" }, { status: 429 })),
    );
    const user = userEvent.setup();
    renderDialog();

    await user.type(screen.getByLabelText(/^name$/i), "Wendy");
    await user.type(screen.getByLabelText(/^phone$/i), "912345678");
    await user.click(screen.getByRole("button", { name: /send now/i }));

    await waitFor(() => expect(toast.error).toHaveBeenCalledWith("Quota exceeded"));
  });

  // ── History list ─────────────────────────────────────────────────────────────

  it("renders the history list with status badges", async () => {
    server.use(
      http.get("http://localhost/api/v1/reminders", () => HttpResponse.json([SCHEDULED, SENT])),
    );
    renderDialog({ appointmentId: "appt-001" });

    expect(await screen.findByText("Scheduled")).toBeInTheDocument();
    expect(screen.getByText("Sent")).toBeInTheDocument();
  });

  it("shows why a Failed reminder failed, in plain language", async () => {
    server.use(
      http.get("http://localhost/api/v1/reminders", () => HttpResponse.json([FAILED_OPT_OUT])),
    );
    renderDialog({ appointmentId: "appt-001" });

    expect(await screen.findByText("Failed")).toBeInTheDocument();
    expect(screen.getByText("Client has opted out of SMS")).toBeInTheDocument();
  });

  it("explains a reminder stopped by the used-up SMS allowance (K6)", async () => {
    server.use(
      http.get("http://localhost/api/v1/reminders", () =>
        HttpResponse.json([{ ...FAILED_OPT_OUT, failureReason: "PlanLimit" }])),
    );
    renderDialog({ appointmentId: "appt-001" });

    expect(await screen.findByText("Failed")).toBeInTheDocument();
    expect(screen.getByText("Couldn't send: this month's SMS allowance is used up, and there's no email address to send it to instead.")).toBeInTheDocument();
  });

  it("says a reminder was not sent because the client turned off reminder emails (OPT1)", async () => {
    server.use(
      http.get("http://localhost/api/v1/reminders", () =>
        HttpResponse.json([{ ...FAILED_OPT_OUT, failureReason: "ClientEmailOptOut" }])),
    );
    renderDialog({ appointmentId: "appt-001" });

    expect(await screen.findByText("Failed")).toBeInTheDocument();
    expect(screen.getByText("Not sent: the client turned off reminder emails")).toBeInTheDocument();
    expect(screen.queryByText("Sent")).not.toBeInTheDocument();
  });

  it("shows the same neutral K6 label on a failed quick reminder to a typed-in contact", async () => {
    server.use(
      http.get("http://localhost/api/v1/reminders", () =>
        HttpResponse.json([{
          ...FAILED_OPT_OUT, id: "q-k6", failureReason: "PlanLimit",
          recipientName: "Wendy", recipientPhone: "+351912345678", appointmentId: null, clientId: null,
        }]),
      ),
    );
    renderDialog();

    expect(await screen.findByText(/recent quick reminders/i)).toBeInTheDocument();
    expect(await screen.findByText("Failed")).toBeInTheDocument();
    expect(screen.getByText("Couldn't send: this month's SMS allowance is used up, and there's no email address to send it to instead.")).toBeInTheDocument();
    expect(screen.queryByText(/this client/i)).not.toBeInTheDocument();
  });

  it("shows no reason text for Sent rows", async () => {
    server.use(
      http.get("http://localhost/api/v1/reminders", () => HttpResponse.json([SENT])),
    );
    renderDialog({ appointmentId: "appt-001" });

    await screen.findByText("Sent");
    expect(screen.queryByText(/opted out|limit reached|couldn't/i)).not.toBeInTheDocument();
  });

  it("shows a Cancel action only for Scheduled rows, not Sent ones", async () => {
    server.use(
      http.get("http://localhost/api/v1/reminders", () => HttpResponse.json([SCHEDULED, SENT])),
    );
    renderDialog({ appointmentId: "appt-001" });

    await screen.findByText("Scheduled");
    const cancelButtons = screen.getAllByRole("button", { name: /cancel reminder/i });
    expect(cancelButtons).toHaveLength(1);
  });

  it("clicking Cancel on a Scheduled row calls the cancel mutation", async () => {
    server.use(
      http.get("http://localhost/api/v1/reminders", () => HttpResponse.json([SCHEDULED])),
    );
    const user = userEvent.setup();
    renderDialog({ appointmentId: "appt-001" });

    await user.click(await screen.findByRole("button", { name: /cancel reminder/i }));

    await waitFor(() => expect(toast.success).toHaveBeenCalledWith("Reminder cancelled."));
  });

  it("shows an empty-history message when no reminders exist yet", async () => {
    renderDialog({ appointmentId: "appt-001" });
    expect(await screen.findByText(/no reminders sent yet/i)).toBeInTheDocument();
  });

  // -- Quick reminders: raw-contact mode now has its own history -------------------------------

  it("raw-contact mode lists the caller's recent quick reminders with the recipient's name", async () => {
    server.use(
      http.get("http://localhost/api/v1/reminders", () =>
        HttpResponse.json([{ ...SENT, id: "q-1", recipientName: "Wendy", appointmentId: null, clientId: null }]),
      ),
    );
    renderDialog();

    expect(await screen.findByText(/recent quick reminders/i)).toBeInTheDocument();
    expect(await screen.findByText("Wendy")).toBeInTheDocument();
    expect(screen.getByText("Sent")).toBeInTheDocument();
  });

  it("raw-contact mode asks the server for quick reminders, not for an appointment or client", async () => {
    let capturedUrl = "";
    server.use(
      http.get("http://localhost/api/v1/reminders", ({ request }) => {
        capturedUrl = request.url;
        return HttpResponse.json([]);
      }),
    );
    renderDialog();

    await waitFor(() => expect(capturedUrl).not.toBe(""));
    const params = new URL(capturedUrl).searchParams;
    expect(params.get("quick")).toBe("true");
    expect(params.get("appointmentId")).toBeNull();
    expect(params.get("clientId")).toBeNull();
  });

  it("raw-contact mode passes the artist id so an owner sees that artist's quick reminders", async () => {
    let capturedUrl = "";
    server.use(
      http.get("http://localhost/api/v1/reminders", ({ request }) => {
        capturedUrl = request.url;
        return HttpResponse.json([]);
      }),
    );
    renderDialog({ artistId: "artist-007" }, "owner");

    await waitFor(() => expect(capturedUrl).not.toBe(""));
    expect(new URL(capturedUrl).searchParams.get("artistId")).toBe("artist-007");
  });

  it("raw-contact mode shows an empty message when no quick reminders were sent yet", async () => {
    renderDialog();
    expect(await screen.findByText(/no quick reminders sent yet/i)).toBeInTheDocument();
  });

  it("does not fetch quick reminders while the dialog is closed", async () => {
    let requested = false;
    server.use(
      http.get("http://localhost/api/v1/reminders", () => {
        requested = true;
        return HttpResponse.json([]);
      }),
    );
    renderDialog({ open: false });

    await new Promise((resolve) => setTimeout(resolve, 300));
    expect(requested).toBe(false);
  });

  it("a successful quick reminder keeps the dialog open so the new row shows in the history", async () => {
    const user = userEvent.setup();
    const { onOpenChange } = renderDialog();

    await user.type(screen.getByLabelText(/^name$/i), "Wendy");
    await user.type(screen.getByLabelText(/^phone$/i), "912345678");
    await user.click(screen.getByRole("button", { name: /send now/i }));

    await waitFor(() => expect(toast.success).toHaveBeenCalledWith("Reminder sent."));
    expect(onOpenChange).not.toHaveBeenCalledWith(false);
  });
});
