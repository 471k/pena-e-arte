import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { studioWallInstant } from "@/shared/utils/studioDay";
import { render, screen, cleanup, waitFor, fireEvent, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { Toaster } from "sonner";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { artistsApi } from "@/features/artists/artistsApi";
import { clientsApi } from "@/features/clients/clientsApi";
import { depositRulesApi } from "@/features/deposit-rules/depositRulesApi";
import { servicesApi } from "@/features/services/servicesApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { publicApi } from "@/features/public/publicApi";
import { authApi } from "@/features/auth/authApi";
import { filesApi } from "@/shared/api/filesApi";
import { packagesApi } from "@/features/session-packages/packagesApi";
import { waitlistApi } from "@/features/waitlist/waitlistApi";
import { giftCardsApi } from "@/features/gift-cards/giftCardsApi";
import { clientReferralsApi } from "@/features/client-referrals/clientReferralsApi";
import { designsApi } from "@/features/designs/designsApi";
import { savedPaymentMethodsApi } from "@/features/saved-payment-methods/savedPaymentMethodsApi";

import { BookPage } from "@/features/appointments/components/BookPage";
import { BookAppointmentForm } from "@/features/appointments/components/BookAppointmentForm";
import { MyBookingsSection } from "@/features/appointments/components/MyBookingsSection";

import type { ArtistResponse } from "@/features/artists/artistsApi";
import type { ClientResponse } from "@/features/clients/clientsApi";
import type { DepositRuleResponse } from "@/features/deposit-rules/depositRule.types";
import type { AppointmentResponse, CancellationPreviewResponse } from "@/features/appointments/appointment.types";
import type { StudioResponse } from "@/features/studios/studiosApi";
import { Role } from "@/shared/types/roles";

// ── Seed data ──────────────────────────────────────────────────────────────────

const STUDIO: StudioResponse = {
  id: "s-001", name: "Test Studio", slug: "test-studio",
  city: "Tirana", latitude: 41.3, longitude: 19.8,
  showPlatformBranding: false, allowBrandingRemoval: false, allowApiAccess: false,
  trialExpiresAt: "2030-01-01T00:00:00Z",
  createdAt: "2024-01-01T00:00:00Z", isActive: true,
  slugLockedAt: null,
  phoneNumber: null,
  instagramHandle: null,
  nipt: null,
  isSolo: false,
  isPublished: true,
  timezone: "Europe/Tirane",
  addressLine1: null,
  addressLine2: null,
  postalCode: null,
  countryCode: "AL",
  currency: "EUR",
  currencyLocked: false,
};

const ARTIST: ArtistResponse = {
  id: "a-001", studioId: "s-001",
  firstName: "Luna", lastName: "Artista",
  email: "luna@studio.test", specializations: ["neo-traditional"],
  hourlyRate: 80, portfolioImages: [],
  isActive: true,
  avatarUrl: null,
  slug: null,
  userId:    null,
  createdAt: "2024-01-01T00:00:00Z",
  updatedAt: "2024-01-01T00:00:00Z",
};

// Two artists, so the form asks who. With one it does not: "a studio with one artist" below.
const SECOND_ARTIST: ArtistResponse = { ...ARTIST, id: "a-002", firstName: "Marco", lastName: "Artista", email: "marco.artista@studio.test" };

const MY_CLIENT: ClientResponse = {
  id: "c-001", studioId: "s-001",
  firstName: "Marco", lastName: "Cliente",
  email: "marco@test.com", phone: null,
  createdAt: "2024-01-01T00:00:00Z", userId: "u-001",
  artistId: null, artistName: null, erasureRequestedAt: null, archivedAt: null,
};

const STAFF_CLIENT: ClientResponse = {
  ...MY_CLIENT, id: "c-002", firstName: "Besa", lastName: "Klienti",
  email: "besa@test.com",
};

const ACTIVE_RULE: DepositRuleResponse = {
  id: "dr-001", studioId: "s-001",
  name: "Standard (€50)", amountFixed: 50, amountPercent: null,
  isActive: true, createdAt: "2024-01-01T00:00:00Z",
  updatedAt: "2024-01-01T00:00:00Z",
  cancellationWindowHours: null, refundPercentOnLateCancel: 0,
};

const INACTIVE_RULE: DepositRuleResponse = {
  id: "dr-002", studioId: "s-001",
  name: "Old rule", amountFixed: 100, amountPercent: null,
  isActive: false, createdAt: "2024-01-01T00:00:00Z",
  updatedAt: "2024-01-01T00:00:00Z",
  cancellationWindowHours: null, refundPercentOnLateCancel: 0,
};

const FUTURE = new Date(Date.now() + 7 * 86_400_000).toISOString();
const FUTURE_END = new Date(Date.now() + 7 * 86_400_000 + 3_600_000).toISOString();
const PAST = new Date(Date.now() - 7 * 86_400_000).toISOString();
const PAST_END = new Date(Date.now() - 7 * 86_400_000 + 3_600_000).toISOString();

const APPT_UPCOMING: AppointmentResponse = {
  id: "appt-001", studioId: "s-001",
  artistId: "a-001", clientId: "c-001",
  date: FUTURE, endDate: FUTURE_END,
  durationMinutes: 60, status: "Pending",
  depositStatus: "Pending", depositAmount: 0,
  notes: null, createdAt: "2024-01-01T00:00:00Z",
  // What GET /appointments/mine reports for a booking a week away (server default window, 48 h).
  selfService: { noticeWindowHours: 48, isWithinNoticeWindow: true },
};

// GET /appointments/mine's self-service value for a booking with less notice than the window.
const LATE = { noticeWindowHours: 48, isWithinNoticeWindow: false };

// GET /appointments/{id}/cancellation-preview — the server's projection (default: nothing collected).
function preview(overrides: Partial<CancellationPreviewResponse> = {}): CancellationPreviewResponse {
  return {
    appointmentId: "appt-001", noticeWindowHours: 48, isWithinNoticeWindow: true, noticeWindowApplies: true,
    refundPercent: 100, depositAmount: 50, currency: "EUR", refundAmount: 0, keptAmount: 0,
    outcome: "NothingCollected", isProjection: true,
    ...overrides,
  };
}

function previewReturns(body: CancellationPreviewResponse) {
  return http.get("http://localhost/api/v1/appointments/:id/cancellation-preview", () => HttpResponse.json(body));
}

// The confirmation only enables "Yes, cancel" once the server's projection has arrived.
async function confirmCancel(user: ReturnType<typeof userEvent.setup>) {
  const yes = screen.getByRole("button", { name: /yes, cancel/i });
  await waitFor(() => expect(yes).toBeEnabled());
  await user.click(yes);
}

const APPT_PAST: AppointmentResponse = {
  id: "appt-002", studioId: "s-001",
  artistId: "a-001", clientId: "c-001",
  date: PAST, endDate: PAST_END,
  durationMinutes: 60, status: "Completed",
  depositStatus: "Paid", depositAmount: 0,
  notes: null, createdAt: "2024-01-01T00:00:00Z",
};

const CREATED_APPT: AppointmentResponse = {
  id: "appt-new", studioId: "s-001",
  artistId: "a-001", clientId: "c-001",
  date: FUTURE, endDate: FUTURE_END,
  durationMinutes: 60, status: "Pending",
  depositStatus: "Pending", depositAmount: 0,
  notes: null, createdAt: "2024-01-01T00:00:00Z",
};

/** The part of the public studio that the page reads. */
function publicStudio(slug: string, showBookingCta: boolean): Record<string, unknown> {
  return {
    studioId: "s-001", name: "Test Studio", slug, city: "Tirana", timezone: "Europe/Tirane", currency: "EUR", countryCode: "AL",
    phoneNumber: "+355691234567", socialLinks: [], artists: [], showBookingCta,
  };
}

// ── MSW server ─────────────────────────────────────────────────────────────────

// The presigned upload URL must be resolvable by MSW (i.e., absolute localhost URL).
const PRESIGN_UPLOAD_URL = "http://localhost/r2-upload";
const PRESIGN_PUBLIC_URL = "https://cdn.example.com/appointments/pending/ref.png";

const server = setupServer(
  http.get("http://localhost/api/v1/studios/me",              () => HttpResponse.json(STUDIO)),
  // DepositArea reads it to know whether "card payment opens on …" applies (2 Dec 2026): card available by default.
  http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json({
    cardPaymentsAvailable: true, pokEnvironment: "staging", currency: "EUR", cardUnavailableReason: null, savedCardsAvailable: false,
  })),
  http.get("http://localhost/api/v1/artists",                 () => HttpResponse.json([ARTIST, SECOND_ARTIST])),
  // BookPage asks whether anyone at the client's studio can be booked.
  http.get("http://localhost/api/v1/public/studios/:slug",    ({ params }) => HttpResponse.json(publicStudio(String(params.slug), true))),
  http.get("http://localhost/api/v1/clients/me",              () => HttpResponse.json(MY_CLIENT)),
  http.get("http://localhost/api/v1/clients",                 () => HttpResponse.json([MY_CLIENT, STAFF_CLIENT])),
  http.get("http://localhost/api/v1/deposit-rules",           () => HttpResponse.json([ACTIVE_RULE, INACTIVE_RULE])),
  http.get("http://localhost/api/v1/deposit-rules/defaults",  () => HttpResponse.json({ cancellationWindowHours: 48, refundPercentOnLateCancel: 0 })),
  http.get("http://localhost/api/v1/services",                () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/saved-payment-methods",   () => HttpResponse.json([])),
  http.get("http://localhost/api/v1/appointments/mine",       () => HttpResponse.json([])),
  // The slot list (C03): none by default, so the picker shows its empty state and the typed field is used.
  http.get("http://localhost/api/v1/appointments/available-slots", () => HttpResponse.json({ from: "2026-01-01", to: "2026-01-07", durationMinutes: 60, stepMinutes: 60, days: [], nextAvailable: null })),
  http.get("http://localhost/api/v1/appointments/check-slot", () => HttpResponse.json({ available: true, reason: null })),
  // BookAppointmentForm's package toggle — empty means the toggle simply doesn't render,
  // matching a client with no purchased packages (the common case these existing tests exercise).
  http.get("http://localhost/api/v1/packages/purchases/mine", () => HttpResponse.json([])),
  http.post("http://localhost/api/v1/appointments",           () => HttpResponse.json(CREATED_APPT, { status: 201 })),
  http.get("http://localhost/api/v1/clients/me/referrals/rewards", () => HttpResponse.json([])),
  // Saved booking drafts (S04): none by default.
  http.get("http://localhost/api/v1/booking-drafts/mine", () => new HttpResponse(null, { status: 204 })),
  http.put("http://localhost/api/v1/booking-drafts/mine", async ({ request }) => {
    const body = (await request.json()) as { payload: string; images: unknown[] };
    return HttpResponse.json({ payload: body.payload, images: body.images, savedAt: new Date().toISOString(), expiresAt: new Date().toISOString() });
  }),
  http.delete("http://localhost/api/v1/booking-drafts/mine", () => new HttpResponse(null, { status: 204 })),
  http.post("http://localhost/api/v1/clients/me/referrals/code", () => HttpResponse.json({
    id: "ref-code-001", code: "TESTREF1", shareUrl: "https://tattooos.co/book?studio=test-studio&referral=TESTREF1",
    rewardPercent: 10, redemptionCount: 0,
  })),
  http.get("http://localhost/api/v1/appointments/:id/cancellation-preview", () => HttpResponse.json(preview())),
  http.delete("http://localhost/api/v1/appointments/:id",     () => new HttpResponse(null, { status: 204 })),
  http.patch("http://localhost/api/v1/appointments/:id/reschedule", () =>
    HttpResponse.json(APPT_UPCOMING)),
  http.post("http://localhost/api/v1/files/presign", () =>
    HttpResponse.json({ uploadUrl: PRESIGN_UPLOAD_URL, publicUrl: PRESIGN_PUBLIC_URL })),
  http.put(PRESIGN_UPLOAD_URL, () => new HttpResponse(null, { status: 200 })),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore(role: Role = Role.Client, emailVerified?: boolean) {
  return configureStore({
    reducer: {
      auth:                              authReducer,
      ui:                                uiReducer,
      [appointmentsApi.reducerPath]:     appointmentsApi.reducer,
      [artistsApi.reducerPath]:          artistsApi.reducer,
      [clientsApi.reducerPath]:          clientsApi.reducer,
      [depositRulesApi.reducerPath]:     depositRulesApi.reducer,
      [servicesApi.reducerPath]:         servicesApi.reducer,
      [studiosApi.reducerPath]:          studiosApi.reducer,
      [paymentsApi.reducerPath]:         paymentsApi.reducer,
      [publicApi.reducerPath]:           publicApi.reducer,
      [authApi.reducerPath]:             authApi.reducer,
      [filesApi.reducerPath]:            filesApi.reducer,
      [packagesApi.reducerPath]:         packagesApi.reducer,
      [waitlistApi.reducerPath]:         waitlistApi.reducer,
      [giftCardsApi.reducerPath]:       giftCardsApi.reducer,
      [clientReferralsApi.reducerPath]:  clientReferralsApi.reducer,
      [designsApi.reducerPath]:          designsApi.reducer,
      [savedPaymentMethodsApi.reducerPath]: savedPaymentMethodsApi.reducer,
    },
    middleware: (gd) =>
      gd()
        .concat(appointmentsApi.middleware)
        .concat(artistsApi.middleware)
        .concat(clientsApi.middleware)
        .concat(depositRulesApi.middleware)
        .concat(servicesApi.middleware)
        .concat(studiosApi.middleware)
        .concat(paymentsApi.middleware)
        .concat(publicApi.middleware)
        .concat(authApi.middleware)
        .concat(filesApi.middleware)
        .concat(packagesApi.middleware)
        .concat(waitlistApi.middleware)
        .concat(giftCardsApi.middleware)
        .concat(clientReferralsApi.middleware)
        .concat(designsApi.middleware)
        .concat(savedPaymentMethodsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u-001", email: "test@test.com", emailVerified }, token: "fake-token", tenantId: "s-001", role, pendingReferralCode: null, impersonation: null } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

/** An unsigned access token for `studioId`: decodeToken reads the claims, it doesn't check the signature. */
function tokenFor(studioId: string): string {
  const claims = { sub: "u-001", email: "test@test.com", role: "client", tenant_id: studioId, exp: 4_102_444_800 };
  return ["{}", JSON.stringify(claims), "x"].map((part) => btoa(part).replace(/=+$/, "")).join(".");
}

function renderBookPage(role: Role = Role.Client, emailVerified?: boolean) {
  render(
    <Provider store={makeStore(role, emailVerified)}>
      <MemoryRouter>
        <BookPage />
      </MemoryRouter>
    </Provider>,
  );
}

function renderForm(role: Role = Role.Client) {
  render(
    <Provider store={makeStore(role)}>
      <MemoryRouter>
        <BookAppointmentForm />
      </MemoryRouter>
    </Provider>,
  );
}

// A studio-less client (signed up with no studio, never booked anywhere) has no
// active tenant — simulates that state to test the "browse studios" empty state.
function renderFormWithNoTenant() {
  const store = configureStore({
    reducer: {
      auth:                          authReducer,
      ui:                            uiReducer,
      [appointmentsApi.reducerPath]: appointmentsApi.reducer,
      [artistsApi.reducerPath]:      artistsApi.reducer,
      [clientsApi.reducerPath]:      clientsApi.reducer,
      [depositRulesApi.reducerPath]: depositRulesApi.reducer,
      [servicesApi.reducerPath]:     servicesApi.reducer,
      [studiosApi.reducerPath]:      studiosApi.reducer,
      [paymentsApi.reducerPath]:     paymentsApi.reducer,
      [publicApi.reducerPath]:       publicApi.reducer,
      [authApi.reducerPath]:         authApi.reducer,
      [filesApi.reducerPath]:        filesApi.reducer,
      [packagesApi.reducerPath]:     packagesApi.reducer,
      [waitlistApi.reducerPath]:     waitlistApi.reducer,
      [giftCardsApi.reducerPath]:    giftCardsApi.reducer,
      [clientReferralsApi.reducerPath]: clientReferralsApi.reducer,
      [savedPaymentMethodsApi.reducerPath]: savedPaymentMethodsApi.reducer,
    },
    middleware: (gd) =>
      gd()
        .concat(appointmentsApi.middleware)
        .concat(artistsApi.middleware)
        .concat(clientsApi.middleware)
        .concat(depositRulesApi.middleware)
        .concat(servicesApi.middleware)
        .concat(studiosApi.middleware)
        .concat(paymentsApi.middleware)
        .concat(publicApi.middleware)
        .concat(authApi.middleware)
        .concat(filesApi.middleware)
        .concat(packagesApi.middleware)
        .concat(waitlistApi.middleware)
        .concat(giftCardsApi.middleware)
        .concat(clientReferralsApi.middleware)
        .concat(savedPaymentMethodsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u-001", email: "test@test.com" }, token: "fake-token", tenantId: null, role: Role.Client, pendingReferralCode: null, impersonation: null } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
  render(
    <Provider store={store}>
      <MemoryRouter>
        <BookAppointmentForm />
      </MemoryRouter>
    </Provider>,
  );
}

function renderMyBookings(role: Role = Role.Client) {
  render(
    <Provider store={makeStore(role)}>
      <Toaster />
      <MemoryRouter>
        <MyBookingsSection />
      </MemoryRouter>
    </Provider>,
  );
}

// ── BookPage layout ────────────────────────────────────────────────────────────

describe("BookPage", () => {
  it("a signed-in client's page has one main landmark, and the form stands in it", async () => {
    renderBookPage(Role.Client, true);
    const mains = screen.getAllByRole("main");
    expect(mains).toHaveLength(1);
    expect(within(mains[0]).getByRole("heading", { level: 1, name: "Book an appointment" })).toBeInTheDocument();
  });

  describe("a client whose email isn't confirmed", () => {
    const NOT_CONFIRMED = { status: 422, code: "EMAIL_NOT_CONFIRMED", message: "Confirm your email first. We sent a link to it." };

    it("sees the notice above the card, in its column", () => {
      renderBookPage(Role.Client, false);
      expect(screen.getByText(/we sent a link to test@test\.com/i)).toBeInTheDocument();
      cleanup();
      renderBookPage(Role.Client, true);
      expect(screen.queryByText(/we sent a link to/i)).not.toBeInTheDocument();
    });

    it("keeps everything typed when the server asks for it first, and can send the link from there", async () => {
      let resent = 0;
      server.use(
        http.post("http://localhost/api/v1/appointments", () => HttpResponse.json(NOT_CONFIRMED, { status: 422 })),
        http.post("http://localhost/api/v1/auth/resend-verification", () => { resent += 1; return new HttpResponse(null, { status: 204 }); }),
      );
      const user = userEvent.setup();
      renderBookPage(Role.Client, false);
      await screen.findByText("Luna Artista");
      await user.click(screen.getByLabelText("Select artist"));
      await user.click(await screen.findByRole("option", { name: "Luna Artista" }));
      const when = new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16);
      await user.type(screen.getByLabelText(/date.*time/i), when);
      await fillTattooDescription(user);
      await user.click(screen.getByRole("button", { name: /send request/i }));

      const refusal = (await screen.findByText(NOT_CONFIRMED.message)).closest<HTMLElement>("[role=alert]")!;
      expect(screen.getByLabelText("Select artist")).toHaveTextContent("Luna Artista");
      expect(screen.getByLabelText(/date.*time/i)).toHaveValue(when);
      expect(screen.getByRole("button", { name: /send request/i })).toBeEnabled();
      await user.click(within(refusal).getByRole("button", { name: "Send the link again" }));
      expect(await within(refusal).findByText("Sent. Check your inbox and spam.")).toBeInTheDocument();
      expect(resent).toBe(1);
    });
  });

  it("renders the 'Book an appointment' page heading", () => {
    renderBookPage();
    expect(screen.getByRole("heading", { name: /book an appointment/i })).toBeInTheDocument();
  });

  it("renders descriptive subtitle about the request flow", () => {
    renderBookPage();
    expect(screen.getByText("Send a request, and the studio replies within 24 hours.")).toBeInTheDocument();
  });

  it("renders a back navigation link", () => {
    renderBookPage();
    expect(screen.getByRole("link", { name: /back/i })).toBeInTheDocument();
  });

  it("links to the client's bookings, which moved to their home (C01)", () => {
    renderBookPage();
    expect(screen.getByRole("link", { name: "See my bookings" })).toHaveAttribute("href", "/my-appointments");
  });

  it("where nobody can be booked it says so instead of showing the form", async () => {
    server.use(http.get("http://localhost/api/v1/public/studios/:slug", ({ params }) =>
      HttpResponse.json(publicStudio(String(params.slug), false))));
    renderBookPage();
    expect(await screen.findByRole("heading", { name: "No online booking yet" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: "Call +355691234567" })).toHaveAttribute("href", "tel:+355691234567");
    expect(screen.queryByRole("button", { name: /send request/i })).not.toBeInTheDocument();
    expect(screen.queryByText(/replies within 24 hours/)).not.toBeInTheDocument();
  });
});

// ── BookAppointmentForm ────────────────────────────────────────────────────────

describe("BookAppointmentForm", () => {
  it("shows a 'browse studios' empty state for a studio-less client with no active tenant", () => {
    renderFormWithNoTenant();
    expect(
      screen.getByText(/haven.t joined a studio yet/i),
    ).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /browse studios/i })).toHaveAttribute(
      "href", "/discover",
    );
    expect(screen.queryByLabelText("Select artist")).not.toBeInTheDocument();
  });

  it("renders the Artist label and selector", async () => {
    renderForm();
    expect(screen.getByLabelText("Select artist")).toBeInTheDocument();
    expect(await screen.findByText("Luna Artista")).toBeInTheDocument();
  });

  it("renders the date and time field", () => {
    renderForm();
    expect(screen.getByLabelText(/date.*time/i)).toBeInTheDocument();
  });

  it("Duration field is a select not a number input", async () => {
    renderForm();
    await screen.findByText("Luna Artista");
    expect(screen.getByRole("combobox", { name: /session length/i })).toBeInTheDocument();
  });

  it("Duration select default shows '1 hour'", async () => {
    renderForm();
    await screen.findByText("Luna Artista");
    const durationSelect = screen.getByRole("combobox", { name: /session length/i });
    expect(durationSelect).toHaveTextContent(/1 hour/i);
  });

  it("Duration select shows preset durations including '1 hour'", async () => {
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");
    await user.click(screen.getByRole("combobox", { name: /session length/i }));
    expect(await screen.findByRole("option", { name: /1 hour/i })).toBeInTheDocument();
    expect(screen.getByRole("option", { name: /30 min/i })).toBeInTheDocument();
  });

  it("renders the Notes field", () => {
    renderForm();
    expect(screen.getByLabelText(/notes/i)).toBeInTheDocument();
  });

  it("Notes placeholder provides helpful guidance", async () => {
    renderForm();
    expect(screen.getByPlaceholderText(/anything else for the studio/i)).toBeInTheDocument();
  });

  it("Notes hint sends health details to the intake question, and says notes are emailed", () => {
    renderForm();
    // Option B (5 Dec 2026): a note reaches the studio's and artist's emails, so health details belong in the
    // intake's "Anything your artist should know?" (never emailed). The hint is the field's accessible description.
    const notes = screen.getByLabelText(/^notes$/i);
    expect(notes).toHaveAccessibleDescription(/health details.*anything your artist should know\?.*emailed to the studio and your artist/i);
  });

  it("renders the 'Send request' submit button", () => {
    renderForm();
    expect(screen.getByRole("button", { name: /send request/i })).toBeInTheDocument();
  });

  it("helper text below button explains 24-hour confirmation", async () => {
    renderForm();
    await screen.findByText("Luna Artista");
    expect(screen.getByText("The studio replies within 24 hours.")).toBeInTheDocument();
  });

  it("required fields have required asterisk in their label", async () => {
    renderForm();
    await screen.findByText("Luna Artista");
    const artistLabel = screen.getByText("Artist", { selector: "label" });
    expect(artistLabel.textContent).toContain("*");
  });

  it("does NOT render the Client selector for client role", async () => {
    renderForm(Role.Client);
    await screen.findByText("Luna Artista");
    expect(screen.queryByLabelText("Client")).not.toBeInTheDocument();
  });

  it("renders the Client selector for admin (staff) role", async () => {
    renderForm(Role.Admin);
    // Client selector is a combobox labelled "Client" (accessible name from the associated label)
    expect(await screen.findByRole("combobox", { name: /client/i })).toBeInTheDocument();
  });

  // C-11 production test (28 Oct 2026): the form offered a "Deposit rule" picker preset to
  // "No deposit", but the server always applies the studio's active rule, so clients were
  // charged after seemingly choosing none. The deposit is now shown read-only.
  // C02: the estimate now lives in the review, stated once, and is always called an estimate.
  it("shows the studio's active deposit as a read-only estimate, with no rule picker", async () => {
    renderForm();
    const row = screen.getByTestId("review-deposit");
    await waitFor(() => expect(row).toHaveTextContent("50"));
    expect(row).toHaveTextContent(/estimated/i);
    expect(row).toHaveTextContent("doesn't charge you anything");
    expect(row).not.toHaveTextContent("100");
    expect(screen.queryByLabelText("Deposit rule")).not.toBeInTheDocument();
    expect(screen.queryByText("No deposit")).not.toBeInTheDocument();
  });

  it("shows staff the same read-only deposit estimate", async () => {
    renderForm(Role.Owner);
    const row = screen.getByTestId("review-deposit");
    await waitFor(() => expect(row).toHaveTextContent(/estimated/i));
    expect(row).toHaveTextContent("charges nothing");
    expect(screen.queryByLabelText("Deposit rule")).not.toBeInTheDocument();
  });

  it("says no deposit is expected when the studio has no active rule", async () => {
    server.use(
      http.get("http://localhost/api/v1/deposit-rules", () => HttpResponse.json([INACTIVE_RULE])),
    );
    renderForm();
    await screen.findByText("Luna Artista");
    await waitFor(() => expect(screen.getByTestId("review-deposit")).toHaveTextContent("None expected for this booking."));
  });

  it("artist dropdown includes a search input", async () => {
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");
    await user.click(screen.getByLabelText("Select artist"));
    expect(screen.getByPlaceholderText(/search artists/i)).toBeInTheDocument();
  });

  it("artist dropdown items include artist specializations", async () => {
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");
    await user.click(screen.getByLabelText("Select artist"));
    const option = await screen.findByRole("option", { name: "Luna Artista" });
    expect(within(option).getByText("Neo-Traditional")).toBeInTheDocument();
  });

  it("artist search filters by name", async () => {
    server.use(
      http.get("http://localhost/api/v1/artists", () =>
        HttpResponse.json([
          ARTIST,
          { ...ARTIST, id: "a-002", firstName: "Marco", lastName: "Rivera",
            specializations: ["blackwork"] },
        ]),
      ),
    );
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");
    await user.click(screen.getByLabelText("Select artist"));
    await user.type(screen.getByPlaceholderText(/search artists/i), "marco");
    // Use role query to avoid matching the hidden native <option> that Radix renders alongside visible items
    expect(screen.getByRole("option", { name: "Marco Rivera" })).toBeInTheDocument();
    expect(screen.queryByRole("option", { name: "Luna Artista" })).not.toBeInTheDocument();
  });

  it("shows validation error when submitted without an artist", async () => {
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");
    await user.click(screen.getByRole("button", { name: /send request/i }));
    const errorP = await screen.findByText("Select an artist", { selector: "p" });
    expect(errorP).toBeInTheDocument();
  });

  it("shows 'This slot is available' indicator after artist + date + duration are set", async () => {
    const user = userEvent.setup();
    renderForm();

    await screen.findByText("Luna Artista");
    await user.click(screen.getByLabelText("Select artist"));
    await user.click(await screen.findByRole("option", { name: "Luna Artista" }));

    const futureDate = new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16);
    await user.type(screen.getByLabelText(/date.*time/i), futureDate);

    expect(await screen.findByText(/this slot is available/i)).toBeInTheDocument();
  });

  it("shows unavailable reason when slot check returns false", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/check-slot", () =>
        HttpResponse.json({ available: false, reason: "That slot is already booked." }),
      ),
    );
    const user = userEvent.setup();
    renderForm();

    await screen.findByText("Luna Artista");
    await user.click(screen.getByLabelText("Select artist"));
    await user.click(await screen.findByRole("option", { name: "Luna Artista" }));

    const futureDate = new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16);
    await user.type(screen.getByLabelText(/date.*time/i), futureDate);

    expect(await screen.findByText(/that slot is already booked/i)).toBeInTheDocument();
  });

  it("submit button is disabled when slot is unavailable", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/check-slot", () =>
        HttpResponse.json({ available: false, reason: "Slot already booked." }),
      ),
    );
    const user = userEvent.setup();
    renderForm();

    await screen.findByText("Luna Artista");
    await user.click(screen.getByLabelText("Select artist"));
    await user.click(await screen.findByRole("option", { name: "Luna Artista" }));
    await user.type(
      screen.getByLabelText(/date.*time/i),
      new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16),
    );

    await screen.findByText(/slot already booked/i);
    expect(screen.getByRole("button", { name: /send request/i }))
      .toBeDisabled();
  });

  it("shows confirmation after successful submit with no deposit", async () => {
    const user = userEvent.setup();
    renderForm();

    await screen.findByText("Luna Artista");
    await user.click(screen.getByLabelText("Select artist"));
    await user.click(await screen.findByRole("option", { name: "Luna Artista" }));

    const futureDate = new Date(Date.now() + 7 * 86_400_000);
    const formatted = futureDate.toISOString().slice(0, 16);
    await user.type(screen.getByLabelText(/date.*time/i), formatted);
    await fillTattooDescription(user);

    await user.click(screen.getByRole("button", { name: /send request/i }));
    expect(await screen.findByText("Appointment requested!")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /book another/i })).toBeInTheDocument();
  });

  it("shows deposit step after submit when appointment has a deposit", async () => {
    server.use(
      http.post("http://localhost/api/v1/appointments", () =>
        HttpResponse.json({ ...CREATED_APPT, depositAmount: 50 }, { status: 201 }),
      ),
    );
    const user = userEvent.setup();
    renderForm(Role.Client);

    await screen.findByText("Luna Artista");
    await user.click(screen.getByLabelText("Select artist"));
    await user.click(await screen.findByRole("option", { name: "Luna Artista" }));

    const futureDate = new Date(Date.now() + 7 * 86_400_000);
    await user.type(screen.getByLabelText(/date.*time/i), futureDate.toISOString().slice(0, 16));
    await fillTattooDescription(user);

    await user.click(screen.getByRole("button", { name: /send request/i }));
    expect(await screen.findByText(/secure your slot with a deposit/i)).toBeInTheDocument();
    expect(screen.getByText("€50")).toBeInTheDocument();
  });

  it("skipping deposit shows final confirmation", async () => {
    server.use(
      http.post("http://localhost/api/v1/appointments", () =>
        HttpResponse.json({ ...CREATED_APPT, depositAmount: 50 }, { status: 201 }),
      ),
    );
    const user = userEvent.setup();
    renderForm(Role.Client);

    await screen.findByText("Luna Artista");
    await user.click(screen.getByLabelText("Select artist"));
    await user.click(await screen.findByRole("option", { name: "Luna Artista" }));
    await user.type(screen.getByLabelText(/date.*time/i), new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16));
    await fillTattooDescription(user);
    await user.click(screen.getByRole("button", { name: /send request/i }));
    await screen.findByText(/secure your slot/i);
    await user.click(screen.getByText(/sort the deposit out later/i));
    expect(await screen.findByText("The studio will contact you about the deposit. The artist will confirm soon.")).toBeInTheDocument();
  });

  it("'Book another' resets the form", async () => {
    const user = userEvent.setup();
    renderForm();

    await screen.findByText("Luna Artista");
    await user.click(screen.getByLabelText("Select artist"));
    await user.click(await screen.findByRole("option", { name: "Luna Artista" }));
    await user.type(screen.getByLabelText(/date.*time/i), new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16));
    await fillTattooDescription(user);
    await user.click(screen.getByRole("button", { name: /send request/i }));
    await screen.findByText("Appointment requested!");
    await user.click(screen.getByRole("button", { name: /book another/i }));
    expect(screen.getByRole("button", { name: /send request/i })).toBeInTheDocument();
  });

  // ── Let the studio choose ───────────────────────────────────────────────────

  it("toggling 'Let the studio choose my artist' hides the artist selector", async () => {
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");

    await user.click(screen.getByRole("switch", { name: /let the studio choose my artist/i }));

    expect(screen.queryByLabelText("Select artist")).not.toBeInTheDocument();
  });

  it("submitting with the toggle on and no artist ever picked succeeds with artistId: null", async () => {
    let capturedBody: unknown = null;
    server.use(
      http.post("http://localhost/api/v1/appointments", async ({ request }) => {
        capturedBody = await request.json();
        return HttpResponse.json({ ...CREATED_APPT, artistId: null, artistName: null }, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");

    await user.click(screen.getByRole("switch", { name: /let the studio choose my artist/i }));
    await user.type(
      screen.getByLabelText(/date.*time/i),
      new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16),
    );
    await fillTattooDescription(user);
    await user.click(screen.getByRole("button", { name: /send request/i }));

    await screen.findByText("Appointment requested!");
    expect(capturedBody).toMatchObject({ artistId: null });
  });

  it("submitting with a style selected includes it in the request", async () => {
    let capturedBody: unknown = null;
    server.use(
      http.post("http://localhost/api/v1/appointments", async ({ request }) => {
        capturedBody = await request.json();
        return HttpResponse.json(CREATED_APPT, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");

    await user.click(screen.getByRole("switch", { name: /let the studio choose my artist/i }));
    await user.type(
      screen.getByLabelText(/date.*time/i),
      new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16),
    );
    await fillTattooDescription(user);
    await user.click(screen.getByLabelText(/style \(optional\)/i));
    await user.click(await screen.findByRole("option", { name: "Japanese" }));
    await user.click(screen.getByRole("button", { name: /send request/i }));

    await screen.findByText("Appointment requested!");
    expect(capturedBody).toMatchObject({ style: "japanese" });
  });

  it("submitting without a style sends null, not an empty string", async () => {
    let capturedBody: unknown = null;
    server.use(
      http.post("http://localhost/api/v1/appointments", async ({ request }) => {
        capturedBody = await request.json();
        return HttpResponse.json(CREATED_APPT, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");

    await user.click(screen.getByRole("switch", { name: /let the studio choose my artist/i }));
    await user.type(
      screen.getByLabelText(/date.*time/i),
      new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16),
    );
    await fillTattooDescription(user);
    await user.click(screen.getByRole("button", { name: /send request/i }));

    await screen.findByText("Appointment requested!");
    expect(capturedBody).toMatchObject({ style: null });
  });

  it("S01: date & time is read on the studio's clock — 22:00 at a Tokyo studio books and checks 13:00 UTC", async () => {
    let capturedBody: { date?: string } | null = null;
    const checkedDates: string[] = [];
    server.use(
      http.get("http://localhost/api/v1/studios/me", () => HttpResponse.json({ ...STUDIO, timezone: "Asia/Tokyo" })),
      http.get("http://localhost/api/v1/appointments/check-slot", ({ request }) => {
        checkedDates.push(new URL(request.url).searchParams.get("date") ?? "");
        return HttpResponse.json({ available: true, reason: null });
      }),
      http.post("http://localhost/api/v1/appointments", async ({ request }) => {
        capturedBody = (await request.json()) as { date?: string };
        return HttpResponse.json(CREATED_APPT, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");
    expect(await screen.findByText(/^Times are the studio's/)).toBeInTheDocument();

    await user.click(screen.getByRole("switch", { name: /let the studio choose my artist/i }));
    await user.type(screen.getByLabelText(/date.*time/i), "2030-03-05T22:00");
    await fillTattooDescription(user);
    await waitFor(() => expect(checkedDates).toContain("2030-03-05T13:00:00.000Z"), { timeout: 3000 });
    await user.click(screen.getByRole("button", { name: /send request/i }));

    await screen.findByText("Appointment requested!");
    expect(capturedBody).toMatchObject({ date: "2030-03-05T13:00:00.000Z" });
  });

  it("S01: a past studio time is refused with the form's own message (the input's min can go stale)", async () => {
    // The input's `min` stops a past time natively; this is the check behind it, for a page left open past
    // its own minimum. Submitting the form element directly skips the browser's constraint validation.
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");
    await user.click(screen.getByRole("switch", { name: /let the studio choose my artist/i }));
    fireEvent.change(screen.getByLabelText(/date.*time/i), { target: { value: "2020-01-01T10:00" } });
    await fillTattooDescription(user);
    fireEvent.submit(screen.getByRole("button", { name: /send request/i }).closest("form")!);
    expect(await screen.findByText("Appointment must be in the future")).toBeInTheDocument();
  });

  it("the slot-check call omits artistId when the toggle is on", async () => {
    let sawArtistIdParam = false;
    server.use(
      http.get("http://localhost/api/v1/appointments/check-slot", ({ request }) => {
        sawArtistIdParam = new URL(request.url).searchParams.has("artistId");
        return HttpResponse.json({ available: true, reason: null });
      }),
    );
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");

    await user.click(screen.getByRole("switch", { name: /let the studio choose my artist/i }));
    await user.type(
      screen.getByLabelText(/date.*time/i),
      new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16),
    );

    await screen.findByText(/this slot is available/i);
    expect(sawArtistIdParam).toBe(false);
  });

  it("the slot-check call sends the slot as a UTC instant, exactly like the submit (G-1)", async () => {
    let sentDate: string | null = null;
    server.use(
      http.get("http://localhost/api/v1/appointments/check-slot", ({ request }) => {
        sentDate = new URL(request.url).searchParams.get("date");
        return HttpResponse.json({ available: true, reason: null });
      }),
    );
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");

    const typed = new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16);
    await user.click(screen.getByRole("switch", { name: /let the studio choose my artist/i }));
    await user.type(screen.getByLabelText(/date.*time/i), typed);

    await screen.findByText(/this slot is available/i);
    // The typed value is read on the studio's clock (S01; STUDIO is in Europe/Tirane), not the runner's.
    // Before S01 this expected new Date(typed), which only passed where the runner shared Tirane's offset.
    expect(sentDate).toBe(studioWallInstant(typed, STUDIO.timezone)!.toISOString());
  });

  it("shows studio-assigns-artist confirmation copy for a studio-choice booking", async () => {
    server.use(
      http.post("http://localhost/api/v1/appointments", () =>
        HttpResponse.json({ ...CREATED_APPT, artistId: null, artistName: null }, { status: 201 }),
      ),
    );
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");

    await user.click(screen.getByRole("switch", { name: /let the studio choose my artist/i }));
    await user.type(
      screen.getByLabelText(/date.*time/i),
      new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16),
    );
    await fillTattooDescription(user);
    await user.click(screen.getByRole("button", { name: /send request/i }));

    expect(await screen.findByText("The studio will assign an artist and confirm soon.")).toBeInTheDocument();
  });
});

// ── BookAppointmentForm — reference images ─────────────────────────────────────

// Two CategorizedImagesField instances now render (Photo of the area, then Reference images) —
// this block exercises the Reference one specifically, matching its original intent.
function getImageFileInput() {
  return document.querySelectorAll<HTMLInputElement>("input[type=file]")[1]!;
}

function makePng(name = "ref.png") {
  return new File(["img-bytes"], name, { type: "image/png" });
}

// TattooIntakeFields' description field is required for submit to succeed (Part 3i) — every
// test that submits the form needs it filled, whether via this helper or inline.
async function fillTattooDescription(user: ReturnType<typeof userEvent.setup>) {
  await user.type(
    screen.getByLabelText(/what would you like done/i),
    "A small rose on the forearm",
  );
}

async function fillMinimalValidForm(user: ReturnType<typeof userEvent.setup>) {
  await screen.findByText("Luna Artista");
  await user.click(screen.getByLabelText("Select artist"));
  await user.click(await screen.findByRole("option", { name: "Luna Artista" }));
  await user.type(
    screen.getByLabelText(/date.*time/i),
    new Date(Date.now() + 7 * 86_400_000).toISOString().slice(0, 16),
  );
  await fillTattooDescription(user);
}

// ── C02: one sectioned page with a final review (not a wizard) ────────────────

describe("BookAppointmentForm — C02 sections and review", () => {
  const review = () => screen.getByRole("region", { name: "3. Check and send" });

  it("is one page in three sections ending in a review, with no step navigation", async () => {
    renderForm();
    await screen.findByText("Luna Artista");
    expect(screen.getByRole("heading", { level: 2, name: "1. Session" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 2, name: "2. Idea and photos" })).toBeInTheDocument();
    expect(screen.getByRole("heading", { level: 2, name: "3. Check and send" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^(continue|next)$/i })).toBeNull();
    // Every field is mounted at once, so nothing entered can be lost by moving between sections.
    expect(screen.getByLabelText(/what would you like done/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/date.*time/i)).toBeInTheDocument();
  });

  it("says a request is not a confirmed appointment", async () => {
    renderForm();
    await screen.findByText("Luna Artista");
    expect(screen.getByTestId("review-request")).toHaveTextContent("This is a request, not a confirmed appointment. The studio replies by email.");
  });

  it("reflects what was entered, in the studio's own time", async () => {
    const user = userEvent.setup();
    renderForm();
    await fillMinimalValidForm(user);
    const r = within(review());
    expect(r.getByText("Luna Artista")).toBeInTheDocument();
    expect(r.getByText("A small rose on the forearm")).toBeInTheDocument();
    expect(r.getByText(/studio time, Europe\/Tirane/)).toBeInTheDocument();
    expect(r.getByText("1 hour")).toBeInTheDocument();
  });

  it("Change moves focus to the section and keeps what was entered; Back to review returns", async () => {
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");
    await fillTattooDescription(user);
    expect(screen.queryByRole("button", { name: "Back to review" })).toBeNull();

    await user.click(within(review()).getByRole("button", { name: "Change idea and photos" }));
    expect(screen.getByRole("heading", { name: "2. Idea and photos" })).toHaveFocus();
    expect(screen.getByLabelText(/what would you like done/i)).toHaveValue("A small rose on the forearm");
    // Only the section opened from the review offers the way back.
    expect(screen.getAllByRole("button", { name: "Back to review" })).toHaveLength(1);

    await user.click(screen.getByRole("button", { name: "Back to review" }));
    expect(screen.getByRole("heading", { name: "3. Check and send" })).toHaveFocus();
    expect(screen.queryByRole("button", { name: "Back to review" })).toBeNull();
    expect(within(review()).getByText("A small rose on the forearm")).toBeInTheDocument();
  });

  it("keeps promo and referral codes behind a closed disclosure, and shows an entered code in the review", async () => {
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");
    const details = screen.getByText("Promo or referral code (optional)").closest("details")!;
    expect(details).not.toHaveAttribute("open");
    expect(within(details).getByLabelText("Promo code")).toBeInTheDocument();
    expect(within(details).getByLabelText(/referral code/i)).toBeInTheDocument();

    await user.type(within(details).getByLabelText("Promo code"), "SPRING");
    expect(within(review()).getByText("Promo code SPRING")).toBeInTheDocument();
    await waitFor(() => expect(screen.getByTestId("review-deposit")).toHaveTextContent("after any code or credit"));
  });

  it("with a percentage rule and the studio choosing, says the deposit follows the studio's assignment", async () => {
    server.use(http.get("http://localhost/api/v1/deposit-rules", () => HttpResponse.json([
      { ...ACTIVE_RULE, amountFixed: null, amountPercent: 20 },
    ])));
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");
    await user.click(screen.getByRole("switch", { name: /let the studio choose my artist/i }));
    await waitFor(() => expect(screen.getByTestId("review-deposit")).toHaveTextContent("once the studio assigns one"));
    expect(screen.getByTestId("review-request")).toHaveTextContent("This is a request, not a confirmed appointment. The studio picks an artist and replies by email.");
  });

  it("with a percentage rule and a chosen artist, estimates from that artist's rate", async () => {
    server.use(http.get("http://localhost/api/v1/deposit-rules", () => HttpResponse.json([
      { ...ACTIVE_RULE, amountFixed: null, amountPercent: 20 },
    ])));
    const user = userEvent.setup();
    renderForm();
    await screen.findByText("Luna Artista");
    expect(screen.getByTestId("review-deposit")).toHaveTextContent("once you choose one");
    await user.click(screen.getByLabelText("Select artist"));
    await user.click(await screen.findByRole("option", { name: "Luna Artista" }));
    // 20% of one hour at 80.
    await waitFor(() => expect(screen.getByTestId("review-deposit")).toHaveTextContent("16"));
  });
});

describe("BookAppointmentForm — reference images", () => {
  it("renders the reference images dropzone", () => {
    renderForm();
    expect(screen.getByText(/reference images/i)).toBeInTheDocument();
    expect(getImageFileInput()).toBeInTheDocument();
  });

  it("shows a thumbnail after picking an image", async () => {
    const user = userEvent.setup();
    renderForm();
    await user.upload(getImageFileInput(), makePng());
    expect(await screen.findByRole("img")).toBeInTheDocument();
  });

  it("shows an error for an unsupported file type", () => {
    renderForm();
    const pdf = new File(["pdf"], "consent.pdf", { type: "application/pdf" });
    const input = getImageFileInput();
    Object.defineProperty(input, "files", { value: [pdf], configurable: true });
    fireEvent.change(input);
    expect(screen.getByText("Only JPEG, PNG, and WebP images are accepted.")).toBeInTheDocument();
  });

  it("removes a thumbnail when its remove button is clicked", async () => {
    const user = userEvent.setup();
    renderForm();
    await user.upload(getImageFileInput(), makePng());
    await screen.findByRole("img");
    await user.click(screen.getByRole("button", { name: /remove image/i }));
    expect(screen.queryByRole("img")).not.toBeInTheDocument();
  });

  it("rejects a 7th image with a limit error", async () => {
    const user = userEvent.setup();
    renderForm();
    const files = Array.from({ length: 7 }, (_, i) => makePng(`ref-${i}.png`));
    await user.upload(getImageFileInput(), files);
    expect(await screen.findByText(/you can attach up to 6 images/i)).toBeInTheDocument();
    expect(await screen.findAllByRole("img")).toHaveLength(6);
  });

  it("submit button shows 'Uploading images…' while an upload is in flight", async () => {
    let resolvePresign!: (v: Response) => void;
    server.use(
      http.post("http://localhost/api/v1/files/presign", () =>
        new Promise<Response>((r) => { resolvePresign = r; }),
      ),
    );
    const user = userEvent.setup();
    renderForm();
    await fillMinimalValidForm(user);
    await user.upload(getImageFileInput(), makePng());

    expect(await screen.findByRole("button", { name: /uploading images/i })).toBeDisabled();

    resolvePresign(
      HttpResponse.json({ uploadUrl: PRESIGN_UPLOAD_URL, publicUrl: PRESIGN_PUBLIC_URL }) as unknown as Response,
    );
  });

  it("includes uploaded image URLs in the create-appointment request", async () => {
    let capturedBody: { images?: { url: string; category: string }[] } | null = null;
    server.use(
      http.post("http://localhost/api/v1/appointments", async ({ request }) => {
        capturedBody = await request.json() as { images?: { url: string; category: string }[] };
        return HttpResponse.json(CREATED_APPT, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderForm();
    await fillMinimalValidForm(user);
    await user.upload(getImageFileInput(), makePng());

    // Wait for the upload to finish — the button relabels once no image is "uploading".
    await waitFor(() => {
      expect(screen.getByRole("button", { name: /send request/i })).not.toBeDisabled();
    });

    await user.click(screen.getByRole("button", { name: /send request/i }));

    await screen.findByText("Appointment requested!");
    expect(capturedBody).toEqual(
      expect.objectContaining({ images: [{ url: PRESIGN_PUBLIC_URL, category: "Reference" }] }),
    );
  });

  it("does not include images when no images were attached", async () => {
    let capturedBody: { images?: { url: string; category: string }[] } | null = null;
    server.use(
      http.post("http://localhost/api/v1/appointments", async ({ request }) => {
        capturedBody = await request.json() as { images?: { url: string; category: string }[] };
        return HttpResponse.json(CREATED_APPT, { status: 201 });
      }),
    );
    const user = userEvent.setup();
    renderForm();
    await fillMinimalValidForm(user);

    await user.click(screen.getByRole("button", { name: /send request/i }));

    await screen.findByText("Appointment requested!");
    expect(capturedBody).not.toBeNull();
    expect(capturedBody!.images).toBeUndefined();
  });
});

// ── MyBookingsSection ──────────────────────────────────────────────────────────

describe("MyBookingsSection", () => {
  it("shows empty-state text when there are no appointments", async () => {
    renderMyBookings();
    expect(await screen.findByText(/no upcoming bookings yet/i)).toBeInTheDocument();
  });

  it("shows loading spinner while fetching", () => {
    renderMyBookings();
    expect(screen.getByText(/loading your bookings/i)).toBeInTheDocument();
  });

  it("shows error message when the fetch fails", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json({ message: "error" }, { status: 500 }),
      ),
    );
    renderMyBookings();
    expect(await screen.findByText(/couldn't load your bookings/i)).toBeInTheDocument();
  });

  it("renders an upcoming appointment", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([APPT_UPCOMING]),
      ),
    );
    renderMyBookings();
    await waitFor(() =>
      expect(screen.queryByText(/loading your bookings/i)).not.toBeInTheDocument(),
    );
    expect(screen.getByText("Luna Artista · 60 min")).toBeInTheDocument();
  });

  it("renders a past appointment under the 'Past' heading", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([APPT_PAST]),
      ),
    );
    renderMyBookings();
    expect(await screen.findByText("Past")).toBeInTheDocument();
    expect(screen.getByText("Luna Artista · 60 min")).toBeInTheDocument();
  });

  it("shows both upcoming and past sections when both exist", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([APPT_UPCOMING, APPT_PAST]),
      ),
    );
    renderMyBookings();
    expect(await screen.findByText("Past")).toBeInTheDocument();
    expect(screen.getAllByText("Luna Artista · 60 min")).toHaveLength(2);
  });

  it("shows 'Requested' status badge for a Pending appointment", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([APPT_UPCOMING]),
      ),
    );
    renderMyBookings();
    expect(await screen.findByText("Requested")).toBeInTheDocument();
  });

  it("shows 'Completed' status badge for a past completed appointment", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([APPT_PAST]),
      ),
    );
    renderMyBookings();
    expect(await screen.findByText("Completed")).toBeInTheDocument();
  });

  // ── Client self-cancel ─────────────────────────────────────────────────────

  // 28 Oct 2026: a request the studio declined reads as declined, not just "cancelled".
  it.each([
    ["StudioDeclined", "The studio couldn't take this request."],
    ["StudioCancelled", "This appointment was cancelled."],
  ])("explains a %s booking in plain words", async (reason, text) => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, status: "Cancelled", cancellationReason: reason }]),
      ),
    );
    renderMyBookings();
    expect(await screen.findByText(text, { exact: false })).toBeInTheDocument();
  });

  it("shows a 'Cancel appointment' link for a Pending upcoming booking", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_UPCOMING])),
    );
    renderMyBookings();
    expect(await screen.findByText("Cancel appointment")).toBeInTheDocument();
  });

  it("does not show 'Cancel appointment' for a past/completed booking", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_PAST])),
    );
    renderMyBookings();
    await screen.findByText("Completed");
    expect(screen.queryByText("Cancel appointment")).not.toBeInTheDocument();
  });

  it("clicking 'Cancel appointment' shows a confirmation with a full-refund message when outside the notice window", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, depositAmount: 50, depositStatus: "Paid" }]),
      ),
      previewReturns(preview({ outcome: "FullyRefunded", refundAmount: 50 })),
      http.get("http://localhost/api/v1/payments/appointment/:id", () =>
        HttpResponse.json({
          id: "pay-1", appointmentId: "appt-001", amount: 50, status: "Paid", method: "Card",
          providerReferenceId: "pi_1", clientToken: null, cashNote: null,
          paidAt: "2026-01-01T00:00:00Z", clientName: "Marco Cliente", appointmentDate: null, currency: "EUR",
        }),
      ),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    expect(await screen.findByText(/you'll receive a full refund/i)).toBeInTheDocument();
  });

  it("shows a forfeiture message when the appointment is within the notice window", async () => {
    const soon = new Date(Date.now() + 2 * 3_600_000).toISOString();
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, date: soon, depositAmount: 50, depositStatus: "Paid", selfService: LATE }]),
      ),
      previewReturns(preview({ outcome: "DepositKept", isWithinNoticeWindow: false, refundPercent: 0, keptAmount: 50 })),
      http.get("http://localhost/api/v1/payments/appointment/:id", () =>
        HttpResponse.json({
          id: "pay-1", appointmentId: "appt-001", amount: 50, status: "Paid", method: "Card",
          providerReferenceId: "pi_1", clientToken: null, cashNote: null,
          paidAt: "2026-01-01T00:00:00Z", clientName: "Marco Cliente", appointmentDate: null, currency: "EUR",
        }),
      ),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    expect(await screen.findByText(/cancelling now forfeits 100% of your deposit/i)).toBeInTheDocument();
  });

  it("does not show a forfeiture warning for a CashPending (not-yet-collected) deposit", async () => {
    const soon = new Date(Date.now() + 2 * 3_600_000).toISOString();
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, date: soon, depositAmount: 50, depositStatus: "Pending", selfService: LATE }]),
      ),
      previewReturns(preview({ outcome: "NothingCollected", isWithinNoticeWindow: false, refundPercent: 0 })),
      http.get("http://localhost/api/v1/payments/appointment/:id", () =>
        HttpResponse.json({
          id: "pay-1", appointmentId: "appt-001", amount: 50, status: "CashPending", method: "Cash",
          providerReferenceId: null, clientToken: null, cashNote: null,
          paidAt: null, clientName: "Marco Cliente", appointmentDate: null, currency: "EUR",
        }),
      ),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    expect(screen.getByText("Cancel this appointment?")).toBeInTheDocument();
    expect(screen.queryByText(/forfeit/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/full refund/i)).not.toBeInTheDocument();
  });

  it("shows when a held (Captured) card deposit is charged", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, depositAmount: 50, depositStatus: "Pending" }]),
      ),
      http.get("http://localhost/api/v1/payments/appointment/:id", () =>
        HttpResponse.json({
          id: "pay-1", appointmentId: "appt-001", amount: 50, status: "Captured", method: "Card",
          providerReferenceId: null, clientToken: null, cashNote: null,
          paidAt: null, clientName: "Marco Cliente", appointmentDate: null, currency: "EUR",
        }),
      ),
    );
    renderMyBookings();
    expect(await screen.findByText("Deposit on hold")).toBeInTheDocument();
    expect(screen.getByText("Charged by the studio, usually at your appointment")).toBeInTheDocument();
  });

  // G-13/G-14: the client is told what actually happened to the money, not just a raw status.
  it.each([
    ["a full refund", { status: "Refunded", paidAt: "2026-06-01T10:00:00Z", refundedAmount: 50 }, "Deposit refunded", "€50 refunded to your card"],
    ["a partial refund", { status: "Refunded", paidAt: "2026-06-01T10:00:00Z", refundedAmount: 20 }, "Partly refunded", "€20 refunded to your card"],
    ["a released hold", { status: "Refunded", paidAt: null, refundedAmount: 50 }, "Hold released", "Nothing was charged"],
  ])("describes %s in plain words", async (_name, fields, label, detail) => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, depositAmount: 50, depositStatus: "Paid" }]),
      ),
      http.get("http://localhost/api/v1/payments/appointment/:id", () =>
        HttpResponse.json({
          id: "pay-1", appointmentId: "appt-001", amount: 50, method: "Card",
          providerReferenceId: null, clientToken: null, cashNote: null,
          clientName: "Marco Cliente", appointmentDate: null, currency: "EUR",
          appointmentStatus: "Confirmed", ...fields,
        }),
      ),
    );
    renderMyBookings();
    expect(await screen.findByText(label)).toBeInTheDocument();
    expect(screen.getByText(detail)).toBeInTheDocument();
    expect(screen.queryByText("Deposit paid")).not.toBeInTheDocument();
  });

  // C-11 production test (28 Oct 2026): after a refunded self-cancel the card kept saying
  // "Deposit paid" until a reload, because the payment lives in another RTK Query slice.
  it("shows the refund right after a self-cancel, without a reload", async () => {
    let cancelled = false;
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{
          ...APPT_UPCOMING, depositAmount: 50, depositStatus: cancelled ? "Refunded" : "Paid",
          status: cancelled ? "Cancelled" : APPT_UPCOMING.status,
        }]),
      ),
      http.get("http://localhost/api/v1/payments/appointment/:id", () =>
        HttpResponse.json({
          id: "pay-1", appointmentId: "appt-001", amount: 50, method: "Card",
          providerReferenceId: "pi_1", clientToken: null, cashNote: null,
          paidAt: "2026-06-01T10:00:00Z", clientName: "Marco Cliente", appointmentDate: null, currency: "EUR",
          status: cancelled ? "Refunded" : "Paid", refundedAmount: cancelled ? 50 : null,
        }),
      ),
      http.delete("http://localhost/api/v1/appointments/:id", () => {
        cancelled = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const user = userEvent.setup();
    renderMyBookings();
    expect(await screen.findByText("Deposit paid")).toBeInTheDocument();

    await user.click(await screen.findByText("Cancel appointment"));
    await confirmCancel(user);

    expect(await screen.findByText("Deposit refunded")).toBeInTheDocument();
    expect(screen.queryByText("Deposit paid")).not.toBeInTheDocument();
  });

  it("'Keep appointment' dismisses the confirmation without cancelling", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_UPCOMING])),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    await user.click(screen.getByRole("button", { name: /keep appointment/i }));
    expect(screen.getByText("Cancel appointment")).toBeInTheDocument();
  });

  it("confirming cancellation shows a success toast", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_UPCOMING])),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    await confirmCancel(user);
    expect(await screen.findByText("Appointment cancelled.")).toBeInTheDocument();
  });

  it("shows an error toast when cancellation fails", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_UPCOMING])),
      http.delete("http://localhost/api/v1/appointments/:id", () => new HttpResponse(null, { status: 500 })),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    await confirmCancel(user);
    expect(await screen.findByText("Failed to cancel appointment.")).toBeInTheDocument();
  });

  // 2 Dec 2026: the card deposit passed POK's 55-day refund window between the preview and the click. The server
  // refuses and says why; the toast says the same instead of a bare failure.
  it("a cancellation the server refuses shows the server's reason", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_UPCOMING])),
      http.delete("http://localhost/api/v1/appointments/:id", () =>
        HttpResponse.json({ status: 422, code: "CARD_REFUND_WINDOW_CLOSED",
          message: "This deposit can't go back to your card any more. Please contact the studio." }, { status: 422 }),
      ),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    await confirmCancel(user);
    expect(await screen.findByText(/this deposit can't go back to your card any more\. please contact the studio\./i)).toBeInTheDocument();
  });

  // 2 Dec 2026: more than 50 days ahead, card payment isn't open yet (POK refuses refunds after 55 days).
  it.each([
    ["a studio that takes card", true, true],
    ["a cash-only studio", false, false],
  ])("a deposit due more than 50 days ahead at %s: says when card opens only where card exists", async (_name, card, says) => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, depositAmount: 50,
          selfService: { noticeWindowHours: 48, isWithinNoticeWindow: true, cardPaymentOpensAt: "2027-07-27T10:00:00.000Z" } }]),
      ),
      http.get("http://localhost/api/v1/payments/appointment/:id", () => HttpResponse.json(null)),
      http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json({
        cardPaymentsAvailable: card, pokEnvironment: card ? "staging" : null, currency: "EUR",
        cardUnavailableReason: card ? null : "provider_not_connected", savedCardsAvailable: false,
      })),
    );
    renderMyBookings();
    expect(await screen.findByRole("button", { name: /pay deposit/i })).toBeInTheDocument();
    if (says) {
      expect(await screen.findByText(/card payment for this booking opens on .*27 july 2027.*cash at the studio/i)).toBeInTheDocument();
    } else {
      await new Promise((r) => setTimeout(r, 50));
      expect(screen.queryByText(/card payment for this booking opens/i)).not.toBeInTheDocument();
    }
  });

  // CASH-ONLY-STUDIO: a deposit promised in cash can't change to card where the studio takes none.
  it.each([["a studio that takes card", true], ["a cash-only studio", false]])(
    "a deposit promised in cash at %s: 'Pay by card instead' only where card exists", async (_name, card) => {
      server.use(
        http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([{ ...APPT_UPCOMING, depositAmount: 50 }])),
        http.get("http://localhost/api/v1/payments/appointment/:id", () => HttpResponse.json({
          id: "pay-cash", appointmentId: APPT_UPCOMING.id, amount: 50, status: "CashPending", method: "Cash", currency: "EUR",
        })),
        http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json({
          cardPaymentsAvailable: card, pokEnvironment: card ? "staging" : null, currency: "EUR",
          cardUnavailableReason: card ? null : "provider_not_connected", savedCardsAvailable: false,
        })),
      );
      renderMyBookings();
      expect(await screen.findByText(/in cash at the studio/i)).toBeInTheDocument();
      if (card) expect(await screen.findByRole("button", { name: "Pay by card instead" })).toBeInTheDocument();
      else await waitFor(() => expect(screen.queryByRole("button", { name: "Pay by card instead" })).not.toBeInTheDocument());
    });

  it("a card deposit past POK's refund window: the client is told to contact the studio and can't confirm", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, depositAmount: 50 }]),
      ),
      http.get("http://localhost/api/v1/payments/appointment/:id", () => HttpResponse.json(null)),
      previewReturns(preview({ outcome: "CardRefundWindowClosed", refundAmount: 0 })),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    const dialog = await screen.findByRole("alertdialog", { name: /cancel this appointment/i });
    await waitFor(() => expect(within(dialog).getByText(/this deposit can't go back to your card any more/i)).toBeInTheDocument());
    expect(within(dialog).getByText(/please contact the studio to cancel/i)).toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: /yes, cancel/i })).toBeDisabled();
  });

  // ── DEC04: the consequence comes from the server, never from the browser ───

  it("shows a loading line and keeps 'Yes, cancel' disabled while the projection loads", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_UPCOMING])),
      http.get("http://localhost/api/v1/appointments/:id/cancellation-preview", async () => {
        await new Promise((resolve) => setTimeout(resolve, 200));
        return HttpResponse.json(preview());
      }),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    expect(screen.getByText(/checking what this means for your deposit/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /yes, cancel/i })).toBeDisabled();
    await waitFor(() => expect(screen.getByRole("button", { name: /yes, cancel/i })).toBeEnabled());
  });

  it("when the projection fails, confirmation stays disabled and the studio's contact is shown", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_UPCOMING])),
      http.get("http://localhost/api/v1/appointments/:id/cancellation-preview", () =>
        HttpResponse.json({ message: "error" }, { status: 500 })),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    expect(await screen.findByText(/couldn't check what cancelling would mean/i)).toBeInTheDocument();
    expect(screen.getByText(/please contact the studio to cancel/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /yes, cancel/i })).toBeDisabled();
    expect(screen.queryByText(/refund/i)).not.toBeInTheDocument();
  });

  it("when the server can't tell the outcome, confirmation stays disabled and the studio's phone is shown", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_UPCOMING])),
      http.get("http://localhost/api/v1/studios/me", () => HttpResponse.json({ ...STUDIO, phoneNumber: "+355691234567" })),
      previewReturns(preview({ outcome: "Unknown" })),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    expect(await screen.findByText(/can't tell what would happen to your deposit/i)).toBeInTheDocument();
    expect(await screen.findByRole("link", { name: "+355691234567" })).toHaveAttribute("href", "tel:+355691234567");
    expect(screen.getByRole("button", { name: /yes, cancel/i })).toBeDisabled();
  });

  it.each([
    ["a full refund",    preview({ outcome: "FullyRefunded", refundAmount: 50 }), /you'll receive a full refund/i],
    ["a partial refund", preview({ outcome: "PartiallyRefunded", isWithinNoticeWindow: false, refundPercent: 40, refundAmount: 20, keptAmount: 30 }),
      /you'll get .* back and the studio keeps .* of your deposit/i],
    ["a kept deposit",   preview({ outcome: "DepositKept", isWithinNoticeWindow: false, refundPercent: 0, keptAmount: 50 }),
      /cancelling now forfeits 100% of your deposit/i],
    ["nothing taken",    preview({ outcome: "NothingCollected" }), /no deposit has been taken/i],
    ["a cash deposit",   preview({ outcome: "SettledWithStudio" }), /isn't refunded automatically/i],
  ])("states %s as the server projected it", async (_name, body, sentence) => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, depositAmount: 50 }]),
      ),
      http.get("http://localhost/api/v1/payments/appointment/:id", () => HttpResponse.json(null)),
      previewReturns(body),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    const dialog = await screen.findByRole("alertdialog", { name: /cancel this appointment/i });
    await waitFor(() => expect(within(dialog).getByText(sentence)).toBeInTheDocument());
    expect(within(dialog).getByText(/it's confirmed when you cancel/i)).toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: /yes, cancel/i })).toBeEnabled();
  });

  it("names the amounts the server projected for a partial refund", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, depositAmount: 50, selfService: LATE }]),
      ),
      http.get("http://localhost/api/v1/payments/appointment/:id", () => HttpResponse.json(null)),
      previewReturns(preview({ outcome: "PartiallyRefunded", isWithinNoticeWindow: false, refundPercent: 40, refundAmount: 20, keptAmount: 30 })),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    const dialog = await screen.findByRole("alertdialog");
    await waitFor(() => expect(within(dialog).getByText(/€20/)).toBeInTheDocument());
    expect(within(dialog).getByText(/€30/)).toBeInTheDocument();
    expect(within(dialog).getByText(/less than 48 hours before your appointment/i)).toBeInTheDocument();
  });

  it("puts initial focus on 'Keep appointment'", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_UPCOMING])),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    expect(screen.getByRole("button", { name: /keep appointment/i })).toHaveFocus();
  });

  it("after cancelling, shows what the server actually did, not the projection", async () => {
    // Projected a full refund; the studio's policy changed before the click and the server kept it.
    let cancelled = false;
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{
          ...APPT_UPCOMING, depositAmount: 50,
          depositStatus: cancelled ? "Forfeited" : "Paid",
          status: cancelled ? "Cancelled" : APPT_UPCOMING.status,
        }]),
      ),
      http.get("http://localhost/api/v1/payments/appointment/:id", () => HttpResponse.json(null)),
      previewReturns(preview({ outcome: "FullyRefunded", refundAmount: 50 })),
      http.delete("http://localhost/api/v1/appointments/:id", () => {
        cancelled = true;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    expect(await screen.findByText(/you'll receive a full refund/i)).toBeInTheDocument();
    await confirmCancel(user);

    expect(await screen.findByText("Deposit kept")).toBeInTheDocument();
    expect(screen.queryByText(/you'll receive a full refund/i)).not.toBeInTheDocument();
    expect(await screen.findByText("Appointment cancelled.")).toBeInTheDocument();
  });

  it("does no refund or notice-window arithmetic of its own: deposit rules are not even fetched", async () => {
    let depositRulesRequested = false;
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_UPCOMING])),
      http.get("http://localhost/api/v1/deposit-rules", () => {
        depositRulesRequested = true;
        return HttpResponse.json([ACTIVE_RULE]);
      }),
      http.get("http://localhost/api/v1/deposit-rules/defaults", () => {
        depositRulesRequested = true;
        return HttpResponse.json({ cancellationWindowHours: 48, refundPercentOnLateCancel: 0 });
      }),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    await waitFor(() => expect(screen.getByRole("button", { name: /yes, cancel/i })).toBeEnabled());
    expect(depositRulesRequested).toBe(false);
  });

  // ── Client self-reschedule ─────────────────────────────────────────────────

  it("shows an enabled 'Reschedule' button for a Pending upcoming booking outside the notice window", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_UPCOMING])),
    );
    renderMyBookings();
    await waitFor(() => expect(screen.getByRole("button", { name: /reschedule/i })).toBeEnabled());
  });

  it("disables 'Reschedule' and shows a cutoff message inside the notice window", async () => {
    const soon = new Date(Date.now() + 2 * 3_600_000).toISOString();
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, date: soon, selfService: LATE }]),
      ),
    );
    renderMyBookings();
    expect(await screen.findByText(/less than 48 hours away/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /reschedule/i })).toBeDisabled();
  });

  // G-3: with no deposit rule the server's default window is 48 h — 24–48 h before the
  // appointment the client must not be offered Reschedule or promised a full refund.
  it("30 hours before, with no deposit rule: Reschedule is disabled (server default 48 h)", async () => {
    const in30h = new Date(Date.now() + 30 * 3_600_000).toISOString();
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, date: in30h, selfService: LATE }]),
      ),
    );
    renderMyBookings();
    expect(await screen.findByText(/less than 48 hours away/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /reschedule/i })).toBeDisabled();
  });

  it("30 hours before, with no deposit rule: cancelling warns the deposit is forfeited, not refunded", async () => {
    const in30h = new Date(Date.now() + 30 * 3_600_000).toISOString();
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, date: in30h, depositAmount: 50, depositStatus: "Paid", selfService: LATE }]),
      ),
      previewReturns(preview({ outcome: "DepositKept", isWithinNoticeWindow: false, refundPercent: 0, keptAmount: 50 })),
      http.get("http://localhost/api/v1/payments/appointment/:id", () =>
        HttpResponse.json({
          id: "pay-1", appointmentId: "appt-001", amount: 50, status: "Paid", method: "Card",
          providerReferenceId: "pi_1", clientToken: null, cashNote: null,
          paidAt: "2026-01-01T00:00:00Z", clientName: "Marco Cliente", appointmentDate: null, currency: "EUR",
        }),
      ),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByText("Cancel appointment"));
    expect(await screen.findByText(/cancelling now forfeits 100% of your deposit/i)).toBeInTheDocument();
    expect(screen.queryByText(/full refund/i)).not.toBeInTheDocument();
  });

  it("follows the default window the server reports, not a frontend copy", async () => {
    const in30h = new Date(Date.now() + 30 * 3_600_000).toISOString();
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, date: in30h, selfService: { noticeWindowHours: 24, isWithinNoticeWindow: true } }]),
      ),
      http.get("http://localhost/api/v1/deposit-rules/defaults", () =>
        HttpResponse.json({ cancellationWindowHours: 24, refundPercentOnLateCancel: 0 }),
      ),
    );
    renderMyBookings();
    await waitFor(() => expect(screen.getByRole("button", { name: /reschedule/i })).toBeEnabled());
    expect(screen.queryByText(/less than/i)).not.toBeInTheDocument();
  });

  it("a booking that has started offers neither 'Reschedule' nor 'Cancel appointment', and no cutoff message", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, status: "Confirmed", date: PAST, endDate: PAST_END, selfService: { ...LATE, hasStarted: true } }]),
      ),
    );
    renderMyBookings();
    expect(await screen.findByRole("link", { name: /view appointment details/i })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /reschedule/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /cancel appointment/i })).not.toBeInTheDocument();
    expect(screen.queryByText(/hours away/i)).not.toBeInTheDocument();
  });

  it("keeps 'Reschedule' disabled, with no cutoff message, while the server's window isn't known", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, selfService: null }]),
      ),
    );
    renderMyBookings();
    expect(await screen.findByRole("button", { name: /reschedule/i })).toBeDisabled();
    expect(screen.queryByText(/less than/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/contact the studio directly to reschedule/i)).not.toBeInTheDocument();
  });

  it("enables 'Reschedule' inside the window and disables it with the cutoff message outside", async () => {
    const soon = new Date(Date.now() + 2 * 3_600_000).toISOString();
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([
          APPT_UPCOMING,
          { ...APPT_UPCOMING, id: "appt-003", date: soon, selfService: { noticeWindowHours: 72, isWithinNoticeWindow: false } },
        ]),
      ),
    );
    renderMyBookings();
    await waitFor(() => expect(screen.getAllByRole("button", { name: /reschedule/i })).toHaveLength(2));
    // Sorted by the list as the server returned it: the a-week-away booking first.
    const [enabled, disabled] = screen.getAllByRole("button", { name: /reschedule/i });
    expect(enabled).toBeEnabled();
    expect(disabled).toBeDisabled();
    expect(screen.getByText(/less than 3 days away — contact the studio directly to reschedule/i)).toBeInTheDocument();
  });

  it("clicking 'Reschedule' opens the reschedule dialog with a client-facing description", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_UPCOMING])),
    );
    const user = userEvent.setup();
    renderMyBookings();
    await user.click(await screen.findByRole("button", { name: /reschedule/i }));
    expect(screen.getByText("Reschedule appointment")).toBeInTheDocument();
    expect(screen.getByText(/pick a new date, time, and duration for your appointment/i)).toBeInTheDocument();
    expect(screen.queryByText(/not automatically notified/i)).not.toBeInTheDocument();
  });

  it("does not show 'Reschedule' for a past/completed booking", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () => HttpResponse.json([APPT_PAST])),
    );
    renderMyBookings();
    await screen.findByText("Completed");
    expect(screen.queryByRole("button", { name: /reschedule/i })).not.toBeInTheDocument();
  });
});

// ── Flash catalog booking (arriving via "Book this design") ────────────────────

function renderFormWithFlashDesign(
  state: { flashDesignId?: string; flashDesignTitle?: string; flashDesignImageUrl?: string | null },
  role: Role = Role.Client,
) {
  render(
    <Provider store={makeStore(role)}>
      <MemoryRouter initialEntries={[{ pathname: "/book", state }]}>
        <BookAppointmentForm />
      </MemoryRouter>
    </Provider>,
  );
}

describe("BookAppointmentForm — flash catalog booking", () => {
  it("shows a banner naming the flash design when arriving via router state", async () => {
    renderFormWithFlashDesign({ flashDesignId: "d-001", flashDesignTitle: "Rose", flashDesignImageUrl: null });
    expect(await screen.findByText(/booking flash design/i)).toBeInTheDocument();
    expect(screen.getByText("Rose")).toBeInTheDocument();
  });

  it("does not show the banner for a normal booking (no router state)", async () => {
    renderForm();
    await screen.findByText("Luna Artista");
    expect(screen.queryByText(/booking flash design/i)).not.toBeInTheDocument();
  });

  it("submits through the catalog-booking endpoint instead of the normal create-appointment one", async () => {
    let catalogRequestBody: Record<string, unknown> | undefined;
    let normalCreateWasCalled = false;
    server.use(
      http.post("http://localhost/api/v1/designs/catalog/d-001/request", async ({ request }) => {
        catalogRequestBody = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(CREATED_APPT, { status: 201 });
      }),
      http.post("http://localhost/api/v1/appointments", () => {
        normalCreateWasCalled = true;
        return HttpResponse.json(CREATED_APPT, { status: 201 });
      }),
    );

    const user = userEvent.setup();
    renderFormWithFlashDesign({ flashDesignId: "d-001", flashDesignTitle: "Rose", flashDesignImageUrl: null });
    await user.click(await screen.findByRole("combobox", { name: /select artist/i }));
    await user.click(await screen.findByRole("option", { name: /luna artista/i }));
    fireEvent.change(screen.getByLabelText(/date and time/i), { target: { value: "2099-01-01T10:00" } });
    await user.click(screen.getByRole("combobox", { name: /session length/i }));
    await user.click(await screen.findByRole("option", { name: "1 hour" }));
    fireEvent.change(screen.getByLabelText(/what would you like done/i), { target: { value: "A small rose" } });
    await user.click(screen.getByRole("button", { name: /send request/i }));

    await waitFor(() => expect(catalogRequestBody).toBeDefined());
    expect(normalCreateWasCalled).toBe(false);
  });
});

// ── Slice 2 regression: the bookings card keeps everything it had ─────────────
// The client appointment page is additive. These assertions pin every field, button and condition
// the card showed before it, so dropping one fails the build.
describe("MyBookingsSection — the card loses nothing (After Hours slice 2)", () => {
  it("an upcoming booking with a deposit: date, artist · duration, status, notes, pay, reschedule, cancel, and the new link", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, depositAmount: 50, notes: "Bring the sketch" }]),
      ),
      http.get("http://localhost/api/v1/payments/appointment/:id", () => HttpResponse.json(null)),
    );
    renderMyBookings();
    expect(await screen.findByText("Luna Artista · 60 min")).toBeInTheDocument();
    // The studio's wall clock (the stub's Europe/Tirane), not the runner's zone (S01).
    const expectedDate = new Date(FUTURE).toLocaleDateString("en-GB", {
      weekday: "short", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit", timeZone: "Europe/Tirane",
    });
    expect(await screen.findByText(expectedDate)).toBeInTheDocument();
    expect(screen.getByText("Requested")).toBeInTheDocument();
    expect(screen.getByText("Bring the sketch")).toBeInTheDocument();
    expect(await screen.findByRole("button", { name: /pay deposit/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Reschedule" })).toBeEnabled();
    expect(screen.getByRole("button", { name: "Cancel appointment" })).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /view appointment details/i }))
      .toHaveAttribute("href", "/my-appointments/appt-001");
  });

  it("a late booking still shows the disabled Reschedule with its contact-the-studio line", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, selfService: LATE }]),
      ),
    );
    renderMyBookings();
    expect(await screen.findByRole("button", { name: "Reschedule" })).toBeDisabled();
    expect(screen.getByText(/contact the studio directly to reschedule/i)).toBeInTheDocument();
  });

  it("a cancelled booking keeps its reason line and the 'Book a new appointment' button, and gains only the link", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([{ ...APPT_UPCOMING, status: "Cancelled", cancellationReason: "StudioDeclined" }]),
      ),
    );
    renderMyBookings();
    expect(await screen.findByText(/the studio couldn't take this request/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Book a new appointment" })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Reschedule" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Cancel appointment" })).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: /view appointment details/i })).toBeInTheDocument();
  });

  it("shows the readiness summary as 'things to do' only when the service has unmet requirements", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments/mine", () =>
        HttpResponse.json([
          { ...APPT_UPCOMING, id: "appt-a", readiness: { required: 3, satisfied: 1 } },
          { ...APPT_UPCOMING, id: "appt-b", readiness: { required: 0, satisfied: 0 } },
          { ...APPT_UPCOMING, id: "appt-c", readiness: { required: 2, satisfied: 2 } },
        ]),
      ),
    );
    renderMyBookings();
    expect(await screen.findByText("2 things to do before your appointment")).toBeInTheDocument();
    expect(screen.getAllByText(/things? to do before your appointment/)).toHaveLength(1);
    expect(screen.queryByText(/0 of 0/)).not.toBeInTheDocument();
  });
});

// ── C04: the client chooses a service and the length follows (slice 6d) ───────
describe("BookAppointmentForm — C04: a service, not a duration", () => {
  const SERVICE = {
    id: "svc-1", studioId: "s-001", name: "Large colour session", description: null, durationMinutes: 120,
    price: null, depositAmount: null, isActive: true, createdAt: "2024-01-01T00:00:00Z", updatedAt: "2024-01-01T00:00:00Z",
  };
  function withService() {
    server.use(http.get("http://localhost/api/v1/services", () => HttpResponse.json([SERVICE])));
  }

  it("a client starts with no service chosen, no length asked, and no open times for a length nobody chose", async () => {
    withService();
    renderForm(Role.Client);
    const picker = await screen.findByRole("combobox", { name: /service/i });
    expect(picker).toHaveTextContent("Choose a service");
    expect(screen.getByText("Set by the service you choose.")).toBeInTheDocument();
    expect(screen.queryByRole("combobox", { name: /session length/i })).toBeNull();
    expect(screen.getByText("Choose a service to see open times.")).toBeInTheDocument();
  });

  it("submitting without choosing lists Service in the error summary", async () => {
    withService();
    const user = userEvent.setup();
    renderForm(Role.Client);
    await screen.findByRole("combobox", { name: /service/i });
    await user.click(screen.getByRole("button", { name: /send request/i }));
    const summary = await screen.findByRole("alert", { name: /things? to fix/i });
    expect(within(summary).getByRole("link", { name: /service/i })).toHaveAttribute("href", "#serviceId");
  });

  it("choosing the service shows the length as a consequence, in the shared words", async () => {
    withService();
    const user = userEvent.setup();
    renderForm(Role.Client);
    await user.click(await screen.findByRole("combobox", { name: /service/i }));
    await user.click(await screen.findByRole("option", { name: "Large colour session — 2 hours" }));
    // Twice, on purpose: the field and the review state the same length in the same words (C02).
    expect(await screen.findAllByText("2 hours, set by “Large colour session”")).toHaveLength(2);
    expect(screen.queryByText("Choose a service to see open times.")).toBeNull();
  });

  it("\"Something else\" is the last option, and only it asks for a length", async () => {
    withService();
    const user = userEvent.setup();
    renderForm(Role.Client);
    await user.click(await screen.findByRole("combobox", { name: /service/i }));
    const options = await screen.findAllByRole("option");
    expect(options[options.length - 1]).toHaveTextContent("Something else (choose a session length)");
    await user.click(options[options.length - 1]);
    expect(await screen.findByRole("combobox", { name: /session length/i })).toBeInTheDocument();
  });

  it("staff booking for a client keep the old default: they know the length of unlisted work", async () => {
    withService();
    renderForm(Role.Owner);
    const picker = await screen.findByRole("combobox", { name: /service/i });
    expect(picker).toHaveTextContent("Something else (choose a session length)");
    expect(screen.getByRole("combobox", { name: /session length/i })).toBeInTheDocument();
  });
});

// ── S11: the studio page's links choose the artist and the service ────────────
describe("BookAppointmentForm — S11: a booking link's artist and service", () => {
  const SERVICE = {
    id: "svc-1", studioId: "s-001", name: "Large colour session", description: null, durationMinutes: 120,
    price: null, depositAmount: null, isActive: true, createdAt: "2024-01-01T00:00:00Z", updatedAt: "2024-01-01T00:00:00Z",
  };
  const LINK = "/book?studio=test-studio&artist=luna-artista&service=svc-1";

  /** The linked studio as the public API names it: the one answer with both the artist's slug and id. */
  function withLinkedStudio(studioId = "s-001") {
    server.use(
      http.get("http://localhost/api/v1/services", () => HttpResponse.json([SERVICE])),
      http.get("http://localhost/api/v1/public/exchange-rates/eur-all", () =>
        HttpResponse.json({ rate: 93.4, rateDate: "2026-12-21", source: "BoA", isStale: false })),
      http.get("http://localhost/api/v1/public/studios/test-studio", () => HttpResponse.json({
        studioId, name: "Test Studio", slug: "test-studio", timezone: "Europe/Tirane", currency: "EUR", countryCode: "AL",
        artists: [{ artistId: "a-001", name: "Luna Artista", slug: "luna-artista" }],
      })),
    );
  }
  function renderAt(url: string, state?: unknown, role: Role = Role.Client) {
    render(
      <Provider store={makeStore(role)}>
        <MemoryRouter initialEntries={[{ pathname: "/book", search: url.slice(url.indexOf("?")), state }]}>
          <BookAppointmentForm />
        </MemoryRouter>
      </Provider>,
    );
  }
  const artist  = () => screen.getByRole("combobox", { name: "Select artist" });
  const service = () => screen.getByRole("combobox", { name: /service/i });
  /** The form is on screen only after the studio is resolved and the draft is checked. */
  const formReady = () => screen.findByRole("combobox", { name: /service/i }, { timeout: 5000 });

  it("opens with both chosen; it saves no draft and doesn't ask before leaving, because nobody typed anything", async () => {
    withLinkedStudio();
    let saves = 0;
    server.use(http.put("http://localhost/api/v1/booking-drafts/mine", () => { saves += 1; return new HttpResponse(null, { status: 500 }); }));
    renderAt(LINK);
    await formReady();
    await waitFor(() => expect(artist()).toHaveTextContent("Luna Artista"));
    await waitFor(() => expect(service()).toHaveTextContent("Large colour session"));
    const leaving = new Event("beforeunload", { cancelable: true });
    window.dispatchEvent(leaving);
    expect(leaving.defaultPrevented).toBe(false);
    await new Promise((resolve) => setTimeout(resolve, 1800)); // the autosave waits 1.5 s
    expect(saves).toBe(0);
  });

  it("waits until the session is on the linked studio, then chooses from that studio's own lists", async () => {
    withLinkedStudio("s-002");
    let release: () => void = () => {};
    const switched = new Promise<void>((resolve) => { release = resolve; });
    let onLinkedStudio = false;
    let listsAskedTooEarly = false;
    server.use(
      http.post("http://localhost/api/v1/auth/switch-studio", async () => {
        await switched;
        onLinkedStudio = true;
        return HttpResponse.json({ accessToken: tokenFor("s-002"), refreshToken: "r", isNewMembership: false });
      }),
      http.get("http://localhost/api/v1/artists", () => {
        if (!onLinkedStudio) listsAskedTooEarly = true;
        return HttpResponse.json([ARTIST, SECOND_ARTIST]);
      }),
    );
    renderAt(LINK);
    expect(await screen.findByText(/switching to this studio/i)).toBeInTheDocument();
    release();
    await formReady();
    await waitFor(() => expect(artist()).toHaveTextContent("Luna Artista"));
    expect(service()).toHaveTextContent("Large colour session");
    expect(listsAskedTooEarly).toBe(false);
  });

  it("ignores an artist and a service it doesn't know", async () => {
    withLinkedStudio();
    renderAt("/book?studio=test-studio&artist=nobody&service=svc-9");
    await formReady();
    await waitFor(() => expect(service()).toHaveTextContent("Choose a service"));
    expect(artist()).not.toHaveTextContent("Luna Artista");
    expect(screen.queryByText(/couldn.t be found/i)).not.toBeInTheDocument();
  });

  it("a resumed draft wins: what the person had entered before replaces what the link chose", async () => {
    withLinkedStudio();
    server.use(http.get("http://localhost/api/v1/booking-drafts/mine", () => HttpResponse.json({
      payload: JSON.stringify({
        form: { artistId: null, bookAnyArtist: true, scheduledAt: "", durationMinutes: 60, serviceId: null, promoCode: "", notes: "Draft note" },
        intake: { tattooDescription: "A rose", style: "", referralSource: "", referralSourceOther: "" }, desiredPlacement: [], referralCode: "",
      }),
      images: [], savedAt: "2026-11-20T10:00:00Z", expiresAt: "2026-11-27T10:00:00Z",
    })));
    renderAt(LINK);
    await formReady();
    await waitFor(() => expect(service()).toHaveTextContent("Large colour session"));
    await userEvent.setup().click(await screen.findByRole("button", { name: /resume it/i }));
    expect(await screen.findByDisplayValue("Draft note")).toBeInTheDocument();
    expect(service()).not.toHaveTextContent("Large colour session");
    expect(screen.getByRole("switch", { name: /let the studio choose my artist/i })).toBeChecked();
  });

  it("a waitlist claim keeps its own form", async () => {
    withLinkedStudio();
    renderAt(LINK, { waitlistClaim: { token: "tok", artistId: null, slotStart: null, durationMinutes: 60 } });
    await formReady();
    expect(service()).toHaveTextContent("Something else");
    await screen.findByText(/Test Studio · Europe\/Tirane/); // the public studio, and so the link's artist, has loaded
    expect(service()).toHaveTextContent("Something else");
    expect(screen.queryByRole("combobox", { name: "Select artist" })?.textContent ?? "").not.toContain("Luna");
  });

  it("a flash design takes the link's artist, whose design it is, and leaves the service to the person", async () => {
    withLinkedStudio();
    renderAt(LINK.replace("&service=svc-1", ""), { flashDesignId: "f-1", flashDesignTitle: "Swallow" });
    await formReady();
    await waitFor(() => expect(artist()).toHaveTextContent("Luna Artista"));
    expect(service()).toHaveTextContent("Something else");
  });
});

// ── STUDIO-ARTIST-BOOK: a studio with one artist ──────────────────────────────
describe("BookAppointmentForm — a studio with one artist", () => {
  const slotsAskedFor: (string | null)[] = [];
  beforeEach(() => {
    slotsAskedFor.length = 0;
    server.use(
      http.get("http://localhost/api/v1/artists", () => HttpResponse.json([ARTIST])),
      http.get("http://localhost/api/v1/appointments/available-slots", ({ request }) => {
        slotsAskedFor.push(new URL(request.url).searchParams.get("artistId"));
        return HttpResponse.json({ from: "2026-01-01", to: "2026-01-07", durationMinutes: 60, stepMinutes: 60, days: [], nextAvailable: null });
      }),
    );
  });
  const reviewed = (label: string) => screen.getByText(label, { selector: "dt" }).nextElementSibling;

  it("chooses them, asks for open times at once, and shows neither the artist field nor the studio's choice", async () => {
    let saves = 0;
    server.use(http.put("http://localhost/api/v1/booking-drafts/mine", () => { saves += 1; return new HttpResponse(null, { status: 500 }); }));
    renderForm();
    await waitFor(() => expect(reviewed("Artist")).toHaveTextContent("Luna Artista"));
    await waitFor(() => expect(slotsAskedFor).toContain("a-001"));
    expect(screen.queryByRole("combobox", { name: "Select artist" })).not.toBeInTheDocument();
    expect(screen.queryByRole("switch", { name: /let the studio choose/i })).not.toBeInTheDocument();
    expect(screen.getByText("When, and for how long.")).toBeInTheDocument();
    // Nobody typed anything: no question before leaving, and no draft (the autosave waits 1.5 s).
    const leaving = new Event("beforeunload", { cancelable: true });
    window.dispatchEvent(leaving);
    expect(leaving.defaultPrevented).toBe(false);
    await new Promise((resolve) => setTimeout(resolve, 1800));
    expect(saves).toBe(0);
  });

  it("an artist kept in a draft who has left since: the question comes back", async () => {
    server.use(http.get("http://localhost/api/v1/booking-drafts/mine", () => HttpResponse.json({
      payload: JSON.stringify({
        form: { artistId: "a-left", bookAnyArtist: false, scheduledAt: "", durationMinutes: 60, serviceId: null, promoCode: "", notes: "Draft note" },
        intake: { tattooDescription: "A rose", style: "", referralSource: "", referralSourceOther: "" }, desiredPlacement: [], referralCode: "",
      }),
      images: [], savedAt: "2026-11-20T10:00:00Z", expiresAt: "2026-11-27T10:00:00Z",
    })));
    renderForm();
    await userEvent.setup().click(await screen.findByRole("button", { name: /resume it/i }));
    expect(await screen.findByDisplayValue("Draft note")).toBeInTheDocument();
    expect(screen.getByRole("combobox", { name: "Select artist" })).toBeInTheDocument();
    expect(reviewed("Artist")).toHaveTextContent("Not chosen yet");
  });

  it("staff still read \"Who, what and when.\": they choose the client", async () => {
    renderForm(Role.Owner);
    await waitFor(() => expect(reviewed("Artist")).toHaveTextContent("Luna Artista"));
    expect(screen.getByText("Who, what and when.")).toBeInTheDocument();
  });
});

describe("Saved booking drafts (S04): everything but the safety notes", () => {
  const SAVED = {
    payload: JSON.stringify({
      form: { artistId: null, bookAnyArtist: true, scheduledAt: "", durationMinutes: 120, serviceId: null, promoCode: "SPRING", notes: "Bring the sketch" },
      intake: { tattooDescription: "A rose on the forearm", style: "", referralSource: "", referralSourceOther: "" },
      desiredPlacement: [],
      referralCode: "",
    }),
    images: [],
    savedAt: "2026-11-20T10:00:00Z",
    expiresAt: "2026-11-27T10:00:00Z",
  };

  /** True when `key` appears as an object key anywhere in the JSON. */
  function holdsKey(json: string, key: string): boolean {
    const walk = (v: unknown): boolean =>
      Array.isArray(v) ? v.some(walk)
        : v && typeof v === "object" ? Object.entries(v).some(([k, x]) => k.toLowerCase() === key.toLowerCase() || walk(x))
          : false;
    return walk(JSON.parse(json));
  }

  it("offers a saved draft, says which answer wasn't kept and why, and Resume restores the rest", async () => {
    server.use(http.get("http://localhost/api/v1/booking-drafts/mine", () => HttpResponse.json(SAVED)));
    const user = userEvent.setup();
    renderForm(Role.Client);

    const notice = await screen.findByRole("region", { name: /unfinished booking request/i });
    expect(notice).toHaveTextContent(/except your answer to "anything your artist should know\?", because it can hold health details/i);
    await user.click(within(notice).getByRole("button", { name: /resume it/i }));

    expect(await screen.findByDisplayValue("A rose on the forearm")).toBeInTheDocument();
    expect(screen.getByLabelText("Notes")).toHaveValue("Bring the sketch");
    expect(screen.getByLabelText("Anything your artist should know? (optional)")).toHaveValue("");
    expect(screen.queryByRole("region", { name: /unfinished booking request/i })).not.toBeInTheDocument();
  });

  it("Resume shows a saved image through its link, and saves the stored reference back", async () => {
    const reference = "https://private.invalid/stud-1/appointments/pending/1.jpg";
    const displayUrl = "https://files.test/1.jpg?X-Amz-Expires=900";
    const saves: { images: unknown[] }[] = [];
    server.use(
      http.get("http://localhost/api/v1/booking-drafts/mine", () =>
        HttpResponse.json({ ...SAVED, images: [{ url: reference, category: "Reference", displayUrl }] })),
      http.put("http://localhost/api/v1/booking-drafts/mine", async ({ request }) => {
        saves.push((await request.json()) as { images: unknown[] });
        return HttpResponse.json(SAVED);
      }),
    );
    const user = userEvent.setup();
    renderForm(Role.Client);
    await user.click(await screen.findByRole("button", { name: /resume it/i }));

    await waitFor(() => expect(document.querySelector(`img[src="${displayUrl}"]`)).not.toBeNull());
    await user.type(screen.getByLabelText("Notes"), "!");
    await waitFor(() => expect(saves.length).toBeGreaterThan(0), { timeout: 5000 });
    expect(saves.at(-1)?.images).toEqual([{ url: reference, category: "Reference" }]);
  });

  it("saves what's typed as a draft, but never the safety notes, not even the key", async () => {
    let saved: string | null = null;
    server.use(http.put("http://localhost/api/v1/booking-drafts/mine", async ({ request }) => {
      saved = ((await request.json()) as { payload: string }).payload;
      return HttpResponse.json({ payload: saved, images: [], savedAt: new Date().toISOString(), expiresAt: new Date().toISOString() });
    }));
    const user = userEvent.setup();
    renderForm(Role.Client);
    await waitFor(() => expect(screen.queryByText(/checking for a booking you started earlier/i)).not.toBeInTheDocument());

    await user.type(await screen.findByLabelText(/what would you like done/i), "A peony");
    await user.type(screen.getByLabelText("Anything your artist should know? (optional)"), "Allergic to latex");

    await waitFor(() => expect(saved).toContain("A peony"), { timeout: 5000 });
    expect(holdsKey(saved!, "safetyNotes")).toBe(false);
    expect(saved!).not.toContain("latex");
  });

  // Owed since 23 Nov (slice 7 phase D): a restored code must open the codes disclosure, at form level.
  it("a resumed draft with a promo code opens the codes disclosure", async () => {
    server.use(http.get("http://localhost/api/v1/booking-drafts/mine", () => HttpResponse.json(SAVED)));
    const user = userEvent.setup();
    renderForm(Role.Client);
    const disclosure = screen.getByText("Promo or referral code (optional)").closest("details") as HTMLDetailsElement;
    expect(disclosure.open).toBe(false);
    await user.click(await screen.findByRole("button", { name: /resume it/i }));
    await waitFor(() => expect((screen.getByText("Promo or referral code (optional)").closest("details") as HTMLDetailsElement).open).toBe(true));
    expect(screen.getByDisplayValue("SPRING")).toBeInTheDocument();
  });

  it("Start over discards the draft", async () => {
    let deleted = 0;
    server.use(
      http.get("http://localhost/api/v1/booking-drafts/mine", () => HttpResponse.json(SAVED)),
      http.delete("http://localhost/api/v1/booking-drafts/mine", () => { deleted += 1; return new HttpResponse(null, { status: 204 }); }),
    );
    const user = userEvent.setup();
    renderForm(Role.Client);
    await user.click(await screen.findByRole("button", { name: /start over/i }));
    await waitFor(() => expect(deleted).toBe(1));
    expect(screen.queryByDisplayValue("A rose on the forearm")).not.toBeInTheDocument();
  });

  it("if the draft can't be checked, says so, offers Try again, and the form still works", async () => {
    server.use(http.get("http://localhost/api/v1/booking-drafts/mine", () => HttpResponse.json({ message: "boom" }, { status: 500 })));
    renderForm(Role.Client);
    const alert = (await screen.findByText(/couldn't check for a booking you started earlier/i)).closest("[role='alert']");
    expect(alert).toHaveTextContent(/you can still book from scratch/i);
    expect(screen.getByRole("button", { name: /try again/i })).toBeInTheDocument();
    expect(screen.getByLabelText(/what would you like done/i)).toBeEnabled();
  });

  it("staff booking forms keep no drafts", async () => {
    let asked = 0;
    server.use(http.get("http://localhost/api/v1/booking-drafts/mine", () => { asked += 1; return new HttpResponse(null, { status: 204 }); }));
    renderForm(Role.Owner);
    await screen.findByLabelText(/what would you like done/i);
    expect(asked).toBe(0);
  });
});
