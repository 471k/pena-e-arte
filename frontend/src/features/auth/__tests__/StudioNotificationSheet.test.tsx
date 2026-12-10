import { describe, it, expect, beforeAll, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { toast } from "sonner";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { authApi } from "@/features/auth/authApi";
import { StudioNotificationSheet } from "@/features/auth/components/StudioNotificationSheet";
import { Role } from "@/shared/types/roles";

vi.mock("sonner", () => ({ toast: { error: vi.fn(), success: vi.fn() } }));

const DEFAULT_PREFERENCES = [
  { type: "AppointmentCreated",   channel: "Email", isEnabled: true },
  { type: "AppointmentCreated",   channel: "Sms",   isEnabled: true },
  { type: "AppointmentConfirmed", channel: "Email", isEnabled: true },
  { type: "AppointmentConfirmed", channel: "Sms",   isEnabled: true },
  { type: "AppointmentCancelled", channel: "Email", isEnabled: true },
  { type: "AppointmentCancelled", channel: "Sms",   isEnabled: true },
  { type: "DepositCaptured",      channel: "Email", isEnabled: true },
  { type: "DepositCaptured",      channel: "Sms",   isEnabled: true },
  { type: "PaymentRefunded",      channel: "Email", isEnabled: true },
  { type: "PaymentRefunded",      channel: "Sms",   isEnabled: true },
];

let capturedStudioId: string | undefined;

const server = setupServer(
  http.get(
    "http://localhost/api/v1/auth/my-studios/:studioId/notification-preferences",
    ({ params }) => {
      capturedStudioId = params.studioId as string;
      return HttpResponse.json({ preferences: DEFAULT_PREFERENCES });
    },
  ),
  http.put(
    "http://localhost/api/v1/auth/my-studios/:studioId/notification-preferences",
    () => HttpResponse.json(null, { status: 204 }),
  ),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); capturedStudioId = undefined; });
afterAll(() => server.close());

function makeStore() {
  return configureStore({
    reducer: {
      auth: authReducer,
      ui: uiReducer,
      [authApi.reducerPath]: authApi.reducer,
    },
    middleware: (gd) => gd().concat(authApi.middleware),
    preloadedState: {
      auth: {
        user: { id: "u-001", email: "test@test.com" },
        token: "fake-token",
        refreshToken: null,
        tenantId: "studio-aaa",
        role: Role.Client,
        pendingReferralCode: null, impersonation: null,
      },
      ui: { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

function renderSheet(overrides: Partial<React.ComponentProps<typeof StudioNotificationSheet>> = {}) {
  const onClose = vi.fn();
  const utils = render(
    <Provider store={makeStore()}>
      <StudioNotificationSheet
        studioId="studio-aaa"
        studioName="Alpha Ink"
        open
        onClose={onClose}
        {...overrides}
      />
    </Provider>,
  );
  return { ...utils, onClose };
}

describe("StudioNotificationSheet", () => {
  it("renders the sheet title with the studio name when open", async () => {
    renderSheet();
    expect(await screen.findByText(/notifications — alpha ink/i)).toBeInTheDocument();
  });

  it("fetches preferences for the correct studioId when open", async () => {
    renderSheet();
    await screen.findByText(/notifications — alpha ink/i);
    await vi.waitFor(() => expect(capturedStudioId).toBe("studio-aaa"));
  });

  it("does not fetch preferences when closed", () => {
    renderSheet({ open: false });
    expect(capturedStudioId).toBeUndefined();
  });

  // ── OPT2: the five no-effect switches left the sheet ─────────────────────────

  it("shows none of the five transactional switches, even though the API still returns them", async () => {
    renderSheet();
    await screen.findByRole("switch", { name: "Automatic reminder emails" });
    for (const label of ["Appointment confirmed", "Appointment cancelled", "Deposit captured", "Payment refunded"]) {
      expect(screen.queryByText(label)).not.toBeInTheDocument();
    }
    expect(screen.queryByText(/via sms/i)).not.toBeInTheDocument();
    expect(screen.queryByRole("columnheader")).not.toBeInTheDocument();
    expect(screen.getAllByRole("switch")).toHaveLength(2);
  });

  it("never labels a switch \"Appointment reminder\" (the old label sat on the confirmation email)", async () => {
    renderSheet();
    await screen.findByRole("switch", { name: "Automatic reminder emails" });
    expect(screen.queryByText("Appointment reminder")).not.toBeInTheDocument();
    expect(screen.getAllByRole("switch").map((el) => el.getAttribute("aria-label"))).toEqual([
      "Automatic reminder emails",
      "Reminder emails from the studio",
    ]);
  });

  it("says which emails always come", async () => {
    renderSheet();
    expect(await screen.findByText(
      "Booking confirmations, changes, cancellations and receipts always come by email.",
    )).toBeInTheDocument();
  });

  it("disables the Save button until a toggle is changed", async () => {
    renderSheet();
    await screen.findByRole("switch", { name: "Automatic reminder emails" });
    expect(screen.getByRole("button", { name: /save preferences/i })).toBeDisabled();
  });

  it("enables the Save button after a toggle is changed", async () => {
    const user = userEvent.setup();
    renderSheet();

    await user.click(await screen.findByRole("switch", { name: "Automatic reminder emails" }));

    expect(screen.getByRole("button", { name: /save preferences/i })).toBeEnabled();
  });

  it("saves only the two reminder emails, never the five transactional types", async () => {
    let capturedBody: unknown;
    server.use(
      http.put(
        "http://localhost/api/v1/auth/my-studios/:studioId/notification-preferences",
        async ({ request }) => {
          capturedBody = await request.json();
          return HttpResponse.json(null, { status: 204 });
        },
      ),
    );
    const user = userEvent.setup();
    renderSheet();

    await user.click(await screen.findByRole("switch", { name: "Reminder emails from the studio" }));
    await user.click(screen.getByRole("button", { name: /save preferences/i }));

    await vi.waitFor(() => expect(capturedBody).toBeDefined());
    const body = capturedBody as { preferences: { type: string; channel: string; isEnabled: boolean }[] };
    expect(body.preferences).toEqual([
      { type: "AppointmentReminder", channel: "Email", isEnabled: true },
      { type: "ManualReminder",      channel: "Email", isEnabled: false },
    ]);
  });

  it("shows a success toast and closes the sheet on successful save", async () => {
    const user = userEvent.setup();
    const { onClose } = renderSheet();

    await user.click(await screen.findByRole("switch", { name: "Automatic reminder emails" }));
    await user.click(screen.getByRole("button", { name: /save preferences/i }));

    await vi.waitFor(() => expect(toast.success).toHaveBeenCalledWith("Notification preferences saved."));
    expect(onClose).toHaveBeenCalled();
  });

  it("shows an error toast on save failure", async () => {
    server.use(
      http.put(
        "http://localhost/api/v1/auth/my-studios/:studioId/notification-preferences",
        () => HttpResponse.json({ message: "error" }, { status: 500 }),
      ),
    );
    const user = userEvent.setup();
    renderSheet();

    await user.click(await screen.findByRole("switch", { name: "Automatic reminder emails" }));
    await user.click(screen.getByRole("button", { name: /save preferences/i }));

    await vi.waitFor(() => expect(toast.error).toHaveBeenCalledWith("Failed to save preferences."));
  });

  // ── OPT1: reminder emails ───────────────────────────────────────────────────

  it("shows the two reminder email switches, each with one line of explanation, on when nothing is saved", async () => {
    renderSheet();
    const automatic = await screen.findByRole("switch", { name: "Automatic reminder emails" });
    const manual = screen.getByRole("switch", { name: "Reminder emails from the studio" });
    expect(automatic).toHaveAttribute("aria-checked", "true");
    expect(manual).toHaveAttribute("aria-checked", "true");
    expect(automatic).toHaveAccessibleDescription(/48 and 24 hours before your appointment\. Reminder texts still come\./i);
    expect(manual).toHaveAccessibleDescription(/can't go by text/i);
  });

  it("shows a saved 'off' for a reminder email", async () => {
    server.use(
      http.get(
        "http://localhost/api/v1/auth/my-studios/:studioId/notification-preferences",
        () => HttpResponse.json({
          preferences: [
            ...DEFAULT_PREFERENCES,
            { type: "AppointmentReminder", channel: "Email", isEnabled: false },
            { type: "ManualReminder",      channel: "Email", isEnabled: true },
          ],
        }),
      ),
    );
    renderSheet();
    expect(await screen.findByRole("switch", { name: "Automatic reminder emails" }))
      .toHaveAttribute("aria-checked", "false");
    expect(screen.getByRole("switch", { name: "Reminder emails from the studio" }))
      .toHaveAttribute("aria-checked", "true");
  });

  it("saves a turned-off reminder email by email only, with no SMS item for the reminder types", async () => {
    let capturedBody: unknown;
    server.use(
      http.put(
        "http://localhost/api/v1/auth/my-studios/:studioId/notification-preferences",
        async ({ request }) => {
          capturedBody = await request.json();
          return HttpResponse.json(null, { status: 204 });
        },
      ),
    );
    const user = userEvent.setup();
    renderSheet();

    await user.click(await screen.findByRole("switch", { name: "Automatic reminder emails" }));
    expect(screen.getByRole("switch", { name: "Automatic reminder emails" })).toHaveAttribute("aria-checked", "false");
    await user.click(screen.getByRole("button", { name: /save preferences/i }));

    await vi.waitFor(() => expect(capturedBody).toBeDefined());
    const body = capturedBody as { preferences: { type: string; channel: string; isEnabled: boolean }[] };
    const reminders = body.preferences.filter((p) => p.type === "AppointmentReminder" || p.type === "ManualReminder");
    expect(reminders).toEqual([
      { type: "AppointmentReminder", channel: "Email", isEnabled: false },
      { type: "ManualReminder",      channel: "Email", isEnabled: true },
    ]);
    await vi.waitFor(() => expect(toast.success).toHaveBeenCalledWith("Notification preferences saved."));
  });

  it("disables Save while the save is in flight", async () => {
    let release: () => void = () => {};
    server.use(
      http.put(
        "http://localhost/api/v1/auth/my-studios/:studioId/notification-preferences",
        () => new Promise<Response>((resolve) => {
          release = () => resolve(HttpResponse.json(null, { status: 204 }));
        }),
      ),
    );
    const user = userEvent.setup();
    renderSheet();

    await user.click(await screen.findByRole("switch", { name: "Reminder emails from the studio" }));
    await user.click(screen.getByRole("button", { name: /save preferences/i }));

    await vi.waitFor(() => expect(screen.getByRole("button", { name: /save preferences/i })).toBeDisabled());
    release();
    await vi.waitFor(() => expect(toast.success).toHaveBeenCalled());
  });

  it("says the settings couldn't load, instead of showing every switch as on, and retries", async () => {
    let calls = 0;
    server.use(
      http.get(
        "http://localhost/api/v1/auth/my-studios/:studioId/notification-preferences",
        () => {
          calls += 1;
          return calls === 1
            ? HttpResponse.json({ message: "error" }, { status: 500 })
            : HttpResponse.json({ preferences: DEFAULT_PREFERENCES });
        },
      ),
    );
    const user = userEvent.setup();
    renderSheet();

    expect(await screen.findByRole("alert")).toHaveTextContent(/couldn't load your notification settings/i);
    expect(screen.queryByRole("switch")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /save preferences/i })).toBeDisabled();

    await user.click(screen.getByRole("button", { name: /try again/i }));
    expect(await screen.findByRole("switch", { name: "Automatic reminder emails" })).toBeInTheDocument();
  });

  // ── OPT3: the campaign switch, and what the link set ────────────────────────────

  function respondWith(body: object, onPut?: (body: unknown) => void) {
    server.use(
      http.get(
        "http://localhost/api/v1/auth/my-studios/:studioId/notification-preferences",
        () => HttpResponse.json(body),
      ),
      http.put(
        "http://localhost/api/v1/auth/my-studios/:studioId/notification-preferences",
        async ({ request }) => {
          onPut?.(await request.json());
          return HttpResponse.json(null, { status: 204 });
        },
      ),
    );
  }

  it("shows the News and offers switch with the same words as the email link page, off when the link turned it off (OPT3)", async () => {
    respondWith({
      preferences: [
        ...DEFAULT_PREFERENCES,
        { type: "AppointmentReminder", channel: "Email", isEnabled: false },
        { type: "ManualReminder",      channel: "Email", isEnabled: true },
      ],
      campaignEmails: false,
    });
    renderSheet();

    const campaign = await screen.findByRole("switch", { name: "News and offers" });
    expect(campaign).toHaveAttribute("aria-checked", "false");
    expect(screen.getByText("Marketing emails the studio sends to its clients, such as flash days and offers."))
      .toBeInTheDocument();
    // A reminder turned off through the link shows off here too.
    expect(screen.getByRole("switch", { name: "Automatic reminder emails" })).toHaveAttribute("aria-checked", "false");
    expect(screen.getAllByRole("switch")).toHaveLength(3);
  });

  it("saves the campaign switch with the reminder emails (OPT3)", async () => {
    let captured: unknown;
    respondWith({ preferences: DEFAULT_PREFERENCES, campaignEmails: true }, (b) => { captured = b; });
    const user = userEvent.setup();
    renderSheet();

    await user.click(await screen.findByRole("switch", { name: "News and offers" }));
    expect(screen.getByRole("switch", { name: "News and offers" })).toHaveAttribute("aria-checked", "false");
    await user.click(screen.getByRole("button", { name: /save preferences/i }));

    await vi.waitFor(() => expect(captured).toBeDefined());
    expect(captured).toEqual({
      preferences: [
        { type: "AppointmentReminder", channel: "Email", isEnabled: true },
        { type: "ManualReminder",      channel: "Email", isEnabled: true },
      ],
      campaignEmails: false,
    });
  });

  it("has no campaign switch, and sends none, where the user has no client record (OPT3)", async () => {
    let captured: unknown;
    respondWith({ preferences: DEFAULT_PREFERENCES, campaignEmails: null }, (b) => { captured = b; });
    const user = userEvent.setup();
    renderSheet();

    await user.click(await screen.findByRole("switch", { name: "Automatic reminder emails" }));
    expect(screen.queryByRole("switch", { name: "News and offers" })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /save preferences/i }));

    await vi.waitFor(() => expect(captured).toBeDefined());
    expect(captured).not.toHaveProperty("campaignEmails");
  });
});
