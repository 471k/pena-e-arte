import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { billingApi } from "@/features/billing/billingApi";
import { appointmentsApi } from "@/features/appointments/appointmentsApi";
import { artistsApi } from "@/features/artists/artistsApi";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { depositRulesApi } from "@/features/deposit-rules/depositRulesApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { servicesApi } from "@/features/services/servicesApi";
import { DashboardPage } from "@/features/dashboard/components/DashboardPage";
import type { SubscriptionResponse } from "@/features/billing/billing.types";
import type { AppointmentResponse } from "@/features/appointments/appointment.types";
import type { ArtistResponse } from "@/features/artists/artistsApi";
import type { PaymentResponse } from "@/features/payments/payment.types";
import type { OwnerExceptionGroup, OwnerExceptionsResponse } from "@/features/dashboard/dashboard.types";

// ── SignalR mock ──────────────────────────────────────────────────────────────

vi.mock("@microsoft/signalr", () => {
  function HubConnectionBuilder(this: Record<string, unknown>) {
    this.withUrl               = vi.fn().mockReturnValue(this);
    this.withAutomaticReconnect = vi.fn().mockReturnValue(this);
    this.configureLogging      = vi.fn().mockReturnValue(this);
    this.build                 = vi.fn(() => ({
      on:     vi.fn(),
      start:  vi.fn().mockResolvedValue(undefined),
      invoke: vi.fn().mockResolvedValue(undefined),
      stop:   vi.fn().mockResolvedValue(undefined),
    }));
  }
  return { HubConnectionBuilder, LogLevel: { Warning: 2 } };
});

// ── Seed data ─────────────────────────────────────────────────────────────────

const IN_7_DAYS  = new Date(Date.now() + 7  * 86_400_000).toISOString();
const IN_1_DAY   = new Date(Date.now() + 1  * 86_400_000).toISOString();
const IN_30_DAYS = new Date(Date.now() + 30 * 86_400_000).toISOString();

const BASE_SUB: SubscriptionResponse = {
  id:                     "sub-0001",
  studioId:               "stud-0001",
  planId:                 "plan-1",
  billingInterval:        "Monthly",
  pendingPlanId:          null,
  pendingBillingInterval: null,
  status:                 "Active",
  trialExpiresAt:         IN_7_DAYS,
  currentPeriodEnd:       IN_30_DAYS,
  gracePeriodEnd:         IN_7_DAYS,
  stripeSubscriptionId:   null,
  cancelAtPeriodEnd:      false,
  billingProvider:        "Stripe",
  pokCurrency:            null,
  pokSubscriptionState:   null,
  pastDueSince:           null,
  pokBilled:              false,
};

const SUB_ACTIVE:      SubscriptionResponse = { ...BASE_SUB, status: "Active" };
const SUB_TRIALING:    SubscriptionResponse = { ...BASE_SUB, status: "Trialing",    planId: null, trialExpiresAt: IN_7_DAYS };
const SUB_TRIALING_1D: SubscriptionResponse = { ...BASE_SUB, status: "Trialing",    planId: null, trialExpiresAt: IN_1_DAY  };
const SUB_GRACE:       SubscriptionResponse = { ...BASE_SUB, status: "GracePeriod", planId: null, gracePeriodEnd: IN_7_DAYS };
const SUB_GRACE_1D:    SubscriptionResponse = { ...BASE_SUB, status: "GracePeriod", planId: null, gracePeriodEnd: IN_1_DAY  };
const SUB_PAST_DUE:    SubscriptionResponse = { ...BASE_SUB, status: "PastDue" };
const SUB_CANCELLED:   SubscriptionResponse = { ...BASE_SUB, status: "Cancelled",   planId: null };

const ARTIST: ArtistResponse = {
  id:              "artist-0001",
  studioId:        "stud-0001",
  firstName:       "Ana",
  lastName:        "Costa",
  email:           "ana@ink.test",
  specializations: [],
  hourlyRate:      null,
  isActive:        true,
  avatarUrl:       null,
  portfolioImages: [],
  slug: null,
  userId:          null,
  createdAt:       "2024-01-01T00:00:00Z",
  updatedAt:       "2024-01-01T00:00:00Z",
};

const NOW_ISO = new Date().toISOString();

const APPOINTMENT: AppointmentResponse = {
  id:              "appt-0001",
  studioId:        "stud-0001",
  artistId:        "artist-0001",
  clientId:        "client-0001",
  date:            NOW_ISO,
  endDate:         NOW_ISO,
  durationMinutes: 60,
  status:          "Confirmed",
  depositStatus:   "Paid",
  depositAmount:   50,
  notes:           null,
  createdAt:       NOW_ISO,
};

const CASH_PAYMENT: PaymentResponse = {
  id:                    "pay-0001",
  appointmentId:         "appt-0001",
  amount:                75,
  status:                "CashPending",
  method:                "Cash",
  providerReferenceId: null,
  clientToken:          null,
  cashNote:              null,
  paidAt:                null,
  clientName:            "João Silva",
  appointmentDate:       null,
  currency:              "EUR",
};

// E05a (O01): the dashboard's exceptions read. The cash card and the "Unpaid deposits" stat come from here now,
// not from the first page of /payments or a client-side filter of the week's appointments.
function exceptions(groups: OwnerExceptionGroup[]): OwnerExceptionsResponse {
  return { generatedAt: NOW_ISO, windowDays: 7, maxItemsPerGroup: 10, groups };
}

const CASH_GROUP: OwnerExceptionGroup = {
  kind:  "CashToConfirm",
  total: 1,
  items: [{
    appointmentId: "appt-0001", appointmentDate: IN_1_DAY, clientName: "João Silva", artistName: "Ana Costa",
    appointmentStatus: "Confirmed", readiness: null,
    deposit: { amount: 75, currency: "EUR", payment: CASH_PAYMENT },
  }],
};

// ── MSW server ────────────────────────────────────────────────────────────────

const server = setupServer(
  // A studio with one active service by default; the C04 notice tests override this.
  http.get("http://localhost/api/v1/services", () => HttpResponse.json([{ id: "svc-1", isActive: true }])),
  http.get("http://localhost/api/v1/billing/subscription", () =>
    HttpResponse.json(SUB_ACTIVE),
  ),
  // W4: the booking-cap callout reads plan usage; null = no plan to compare against.
  http.get("http://localhost/api/v1/billing/usage", () => HttpResponse.json(null)),
  http.get("http://localhost/api/v1/appointments", () =>
    HttpResponse.json([]),
  ),
  http.get("http://localhost/api/v1/artists", () =>
    HttpResponse.json([ARTIST]),
  ),
  http.get("http://localhost/api/v1/payments", () =>
    HttpResponse.json([]),
  ),
  http.get("http://localhost/api/v1/deposit-rules", () =>
    HttpResponse.json([]),
  ),
  http.get("http://localhost/api/v1/studios/me", () =>
    HttpResponse.json({ id: "stud-0001", timezone: "Europe/Tirane", currency: "EUR" }),
  ),
  http.get("http://localhost/api/v1/studios/stud-0001/hours", () =>
    HttpResponse.json([]),
  ),
  http.get("http://localhost/api/v1/dashboard/exceptions", () =>
    HttpResponse.json(exceptions([])),
  ),
  // E05a (O02): the setup checklist's own read (the same partial setup the row mocks above described).
  http.get("http://localhost/api/v1/studios/me/setup-readiness", () =>
    HttpResponse.json({
      areas: [
        { area: "Artists",      state: "Reviewed",      reviewedAt: null },
        { area: "DepositRules", state: "NotConfigured", reviewedAt: null },
        { area: "Hours",        state: "NotConfigured", reviewedAt: null },
      ],
    }),
  ),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// ── Store / render helpers ────────────────────────────────────────────────────

function makeStore() {
  return configureStore({
    reducer: {
      auth:                              authReducer,
      ui:                                uiReducer,
      [billingApi.reducerPath]:          billingApi.reducer,
      [appointmentsApi.reducerPath]:     appointmentsApi.reducer,
      [artistsApi.reducerPath]:          artistsApi.reducer,
      [paymentsApi.reducerPath]:         paymentsApi.reducer,
      [depositRulesApi.reducerPath]:     depositRulesApi.reducer,
      [studiosApi.reducerPath]:          studiosApi.reducer,
      [servicesApi.reducerPath]:         servicesApi.reducer,
    },
    middleware: (gd) =>
      gd().concat(
        billingApi.middleware,
        appointmentsApi.middleware,
        artistsApi.middleware,
        paymentsApi.middleware,
        depositRulesApi.middleware,
        studiosApi.middleware,
        servicesApi.middleware,
      ),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "owner@ink.test" }, token: "fake-token", tenantId: "stud-0001", role: "owner", pendingReferralCode: null, impersonation: null } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

function renderPage() {
  const store = makeStore();
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/dashboard"]}>
        <Routes>
          <Route path="/dashboard"          element={<DashboardPage />} />
          <Route path="/billing"            element={<div data-testid="billing-page" />} />
          <Route path="/billing/subscribe"  element={<div data-testid="subscribe-page" />} />
          <Route path="/schedule"           element={<div data-testid="schedule-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

// ── Tests ─────────────────────────────────────────────────────────────────────

describe("DashboardPage", () => {

  // ── Header ──────────────────────────────────────────────────────────────────

  it("renders the Dashboard header text", () => {
    renderPage();
    expect(screen.getByText("Dashboard")).toBeInTheDocument();
  });

  // ── Today section ────────────────────────────────────────────────────────────

  it("shows the Today section heading", async () => {
    renderPage();
    // The TodaySection heading is a <span>; the stat card label is a <div> — use selector to disambiguate
    expect(await screen.findByText("Today", { selector: "span" })).toBeInTheDocument();
  });

  it("shows skeleton rows while appointments are fetching", () => {
    renderPage();
    expect(screen.getAllByTestId("appointment-skeleton")).toHaveLength(3);
  });

  it("shows 'No appointments today.' when the appointment list is empty", async () => {
    renderPage();
    expect(await screen.findByText("No appointments today.")).toBeInTheDocument();
  });

  it("shows an error message when the appointments fetch fails", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json({ message: "Server error" }, { status: 500 }),
      ),
    );
    renderPage();
    expect(await screen.findByText("Failed to load appointments.")).toBeInTheDocument();
  });

  it("shows appointment count in Today header when appointments exist", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPOINTMENT]),
      ),
    );
    renderPage();
    expect(await screen.findByText("1 appointment")).toBeInTheDocument();
  });

  it("shows the appointment status badge when appointments exist", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPOINTMENT]),
      ),
    );
    renderPage();
    expect(await screen.findByText("Confirmed")).toBeInTheDocument();
  });

  it("shows the artist name resolved from the appointment's artistId", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPOINTMENT]),
      ),
    );
    renderPage();
    expect(await screen.findByText("Ana Costa")).toBeInTheDocument();
  });

  it("shows '—' for an appointment with an unknown artistId", async () => {
    const unknownArtistAppt: AppointmentResponse = { ...APPOINTMENT, artistId: "artist-unknown" };
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([unknownArtistAppt]),
      ),
    );
    renderPage();
    expect(await screen.findByText("—")).toBeInTheDocument();
  });

  it("View schedule button navigates to /schedule", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("No appointments today.");

    await user.click(screen.getByRole("button", { name: /view schedule/i }));

    expect(screen.getByTestId("schedule-page")).toBeInTheDocument();
  });

  // ── Cash to confirm (was "Awaiting Cash") ─────────────────────────────────
  // E05a: the card used to filter the first 50 payments (oldest first), so a studio with more
  // payments than that lost its newest cash promises. It is now the exceptions' CashToConfirm group,
  // counted by the server.

  it("does not show the cash group when there are no CashPending payments", async () => {
    renderPage();
    await screen.findByText("No appointments today.");
    expect(screen.queryByText("Awaiting Cash")).not.toBeInTheDocument();
    expect(screen.queryByText("Cash to confirm")).not.toBeInTheDocument();
  });

  it("shows the cash group when CashPending payments exist", async () => {
    server.use(
      http.get("http://localhost/api/v1/dashboard/exceptions", () =>
        HttpResponse.json(exceptions([CASH_GROUP])),
      ),
    );
    renderPage();
    expect(await screen.findByText("Cash to confirm")).toBeInTheDocument();
  });

  it("shows the client name and amount for each CashPending payment", async () => {
    server.use(
      http.get("http://localhost/api/v1/dashboard/exceptions", () =>
        HttpResponse.json(exceptions([CASH_GROUP])),
      ),
    );
    renderPage();
    await screen.findByText("Cash to confirm");
    const group = screen.getByTestId("exception-group-CashToConfirm");
    expect(within(group).getByText("João Silva")).toBeInTheDocument();
    expect(within(group).getAllByText(/€75/).length).toBeGreaterThan(0);
  });

  it("shows the server's count of CashPending payments in the group header", async () => {
    server.use(
      http.get("http://localhost/api/v1/dashboard/exceptions", () =>
        HttpResponse.json(exceptions([{ ...CASH_GROUP, total: 64 }])),
      ),
    );
    renderPage();
    await screen.findByText("Cash to confirm");
    // The count is the server's total, not the number of rows the response carried.
    expect(within(screen.getByTestId("exception-group-CashToConfirm")).getByText("(64)")).toBeInTheDocument();
  });

  it("no longer reads a page of /payments to build any figure", async () => {
    let paymentsRequested = false;
    server.use(
      http.get("http://localhost/api/v1/payments", () => {
        paymentsRequested = true;
        return HttpResponse.json([CASH_PAYMENT]);
      }),
    );
    renderPage();
    await screen.findByText("No appointments today.");
    await screen.findByTestId("exceptions-empty");
    expect(paymentsRequested).toBe(false);
  });

  // ── Subscription banner — Active ───────────────────────────────────────────

  it("Active → no subscription banner is shown", async () => {
    renderPage();
    await screen.findByText("No appointments today.");
    // None of the banner CTAs should appear
    expect(screen.queryByRole("button", { name: /^subscribe$/i     })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /subscribe now/i   })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /update billing/i  })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /reactivate/i      })).not.toBeInTheDocument();
  });

  // ── Subscription banner — Trialing ────────────────────────────────────────

  it("Trialing → renders the trial-ends banner", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_TRIALING),
      ),
    );
    renderPage();
    expect(await screen.findByText(/Trial ends in/i)).toBeInTheDocument();
  });

  it("Trialing → countdown shows 7 days when 7 days remain", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_TRIALING),
      ),
    );
    renderPage();
    expect(await screen.findByText(/Trial ends in 7 days\./i)).toBeInTheDocument();
  });

  it("Trialing (1 day left) → countdown uses the singular 'day'", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_TRIALING_1D),
      ),
    );
    renderPage();
    const el = await screen.findByText(/Trial ends in 1 day\./i);
    expect(el.textContent).not.toMatch(/days/);
  });

  it("Trialing → CTA button is labelled 'Subscribe'", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_TRIALING),
      ),
    );
    renderPage();
    expect(await screen.findByRole("button", { name: /^Subscribe$/i })).toBeInTheDocument();
  });

  it("Trialing → 'Subscribe' CTA navigates to /billing/subscribe", async () => {
    const user = userEvent.setup();
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_TRIALING),
      ),
    );
    renderPage();
    await screen.findByRole("button", { name: /^Subscribe$/i });

    await user.click(screen.getByRole("button", { name: /^Subscribe$/i }));

    expect(screen.getByTestId("subscribe-page")).toBeInTheDocument();
  });

  // ── Subscription banner — GracePeriod ────────────────────────────────────

  it("GracePeriod → banner mentions read-only mode", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_GRACE),
      ),
    );
    renderPage();
    expect(await screen.findByText(/read-only mode/i)).toBeInTheDocument();
  });

  it("GracePeriod → banner text includes days remaining", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_GRACE),
      ),
    );
    renderPage();
    expect(await screen.findByText(/7 days left/i)).toBeInTheDocument();
  });

  it("GracePeriod (1 day left) → countdown uses the singular 'day'", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_GRACE_1D),
      ),
    );
    renderPage();
    const el = await screen.findByText(/1 day left\./i);
    expect(el.textContent).not.toMatch(/days/);
  });

  it("GracePeriod → CTA button is labelled 'Subscribe now'", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_GRACE),
      ),
    );
    renderPage();
    expect(await screen.findByRole("button", { name: /subscribe now/i })).toBeInTheDocument();
  });

  it("GracePeriod → 'Subscribe now' CTA navigates to /billing/subscribe", async () => {
    const user = userEvent.setup();
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_GRACE),
      ),
    );
    renderPage();
    await screen.findByRole("button", { name: /subscribe now/i });

    await user.click(screen.getByRole("button", { name: /subscribe now/i }));

    expect(screen.getByTestId("subscribe-page")).toBeInTheDocument();
  });

  // ── Subscription banner — PastDue ────────────────────────────────────────

  it("PastDue → banner mentions the failed payment", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_PAST_DUE),
      ),
    );
    renderPage();
    expect(await screen.findByText(/Last payment failed/i)).toBeInTheDocument();
  });

  it("PastDue → CTA button is labelled 'Update billing'", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_PAST_DUE),
      ),
    );
    renderPage();
    expect(await screen.findByRole("button", { name: /update billing/i })).toBeInTheDocument();
  });

  it("PastDue → 'Update billing' CTA navigates to /billing", async () => {
    const user = userEvent.setup();
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_PAST_DUE),
      ),
    );
    renderPage();
    await screen.findByRole("button", { name: /update billing/i });

    await user.click(screen.getByRole("button", { name: /update billing/i }));

    expect(screen.getByTestId("billing-page")).toBeInTheDocument();
  });

  // ── Subscription banner — Cancelled ──────────────────────────────────────

  it("Cancelled → banner mentions the cancelled subscription", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_CANCELLED),
      ),
    );
    renderPage();
    expect(await screen.findByText(/Subscription cancelled/i)).toBeInTheDocument();
  });

  it("Cancelled → CTA button is labelled 'Reactivate'", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_CANCELLED),
      ),
    );
    renderPage();
    expect(await screen.findByRole("button", { name: /reactivate/i })).toBeInTheDocument();
  });

  it("Cancelled → 'Reactivate' CTA navigates to /billing/subscribe", async () => {
    const user = userEvent.setup();
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_CANCELLED),
      ),
    );
    renderPage();
    await screen.findByRole("button", { name: /reactivate/i });

    await user.click(screen.getByRole("button", { name: /reactivate/i }));

    expect(screen.getByTestId("subscribe-page")).toBeInTheDocument();
  });

  // ── Empty state CTAs ────────────────────────────────────────────────────────

  it("empty state shows 'Book Appointment' button", async () => {
    renderPage();
    expect(await screen.findByRole("button", { name: /^Book Appointment$/i })).toBeInTheDocument();
  });

  it("'Book Appointment' button navigates to /schedule", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("No appointments today.");

    await user.click(screen.getByRole("button", { name: /^Book Appointment$/i }));

    expect(screen.getByTestId("schedule-page")).toBeInTheDocument();
  });

  it("empty state shows 'View this week' button", async () => {
    renderPage();
    expect(await screen.findByRole("button", { name: /view this week/i })).toBeInTheDocument();
  });

  it("'View this week →' button navigates to /schedule", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /view this week/i });

    await user.click(screen.getByRole("button", { name: /view this week/i }));

    expect(screen.getByTestId("schedule-page")).toBeInTheDocument();
  });

  // ── Header CTA ──────────────────────────────────────────────────────────────

  it("header shows '+ Book Appointment' button always", async () => {
    // With appointments present, the empty state is gone but header CTA stays
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPOINTMENT]),
      ),
    );
    renderPage();
    await screen.findByText("Ana Costa");
    expect(screen.getByRole("button", { name: /\+ book appointment/i })).toBeInTheDocument();
  });

  it("header '+ Book Appointment' button navigates to /schedule", async () => {
    const user = userEvent.setup();
    renderPage();
    // Wait for page to settle (no appointments)
    await screen.findByText("No appointments today.");

    await user.click(screen.getByRole("button", { name: /\+ book appointment/i }));

    expect(screen.getByTestId("schedule-page")).toBeInTheDocument();
  });

  // ── KPI stat cards ──────────────────────────────────────────────────────────

  it("stat cards section renders Today, This Week, and Unpaid deposits labels", async () => {
    renderPage();
    await screen.findByText("No appointments today.");
    expect(screen.getByTestId("stat-today")).toBeInTheDocument();
    expect(screen.getByTestId("stat-week")).toBeInTheDocument();
    expect(screen.getByTestId("stat-deposits")).toBeInTheDocument();
  });

  it("Today stat shows 0 when no appointments", async () => {
    renderPage();
    await screen.findByText("No appointments today.");
    expect(within(screen.getByTestId("stat-today")).getByText("0")).toBeInTheDocument();
  });

  it("Today stat shows correct count when appointments exist", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPOINTMENT]),
      ),
    );
    renderPage();
    await screen.findByText("Ana Costa");
    expect(within(screen.getByTestId("stat-today")).getByText("1")).toBeInTheDocument();
  });

  it("stat cards show skeleton while appointments are loading", () => {
    renderPage();
    // Before data arrives, stat-today should show a skeleton (not the number)
    const todayCard = screen.getByTestId("stat-today");
    // The Skeleton component renders — the number span is absent
    expect(within(todayCard).queryByRole("heading")).not.toBeInTheDocument();
    // And no numeric text yet
    expect(within(todayCard).queryByText("0")).not.toBeInTheDocument();
  });

  it("Unpaid deposits stat shows the server's count of unpaid deposits in the next 7 days", async () => {
    server.use(
      http.get("http://localhost/api/v1/dashboard/exceptions", () =>
        HttpResponse.json(exceptions([{
          kind: "UnpaidDeposit",
          total: 1,
          items: [{
            appointmentId: "appt-deposit-pending", appointmentDate: IN_1_DAY, clientName: "João Silva",
            artistName: "Ana Costa", appointmentStatus: "Confirmed", readiness: null,
            deposit: { amount: 50, currency: "EUR", payment: null },
          }],
        }])),
      ),
    );
    renderPage();
    await screen.findByText("Deposits not paid (next 7 days)");
    expect(within(screen.getByTestId("stat-deposits")).getByText("1")).toBeInTheDocument();
  });

  // The count leaves out cash promises and anything past 7 days, so a bare "Deposits Due" read as
  // everything owed. The label must keep naming the unpaid-only sense and the window.
  it("Unpaid deposits stat's label names the unpaid-only sense and the window, never a bare total", async () => {
    renderPage();
    await screen.findByText("No appointments today.");
    const card = screen.getByTestId("stat-deposits");
    expect(card).toHaveTextContent(/Unpaid deposits \(7 days\)/);
    expect(card).not.toHaveTextContent(/Deposits Due/i);
  });

  // At phone width the deposits label wraps in a third-width card. In a flex row centred on its middle, the icon sat
  // between the lines and was squeezed to 0-7px wide (measured in Chrome, 28 Nov 2026). jsdom has no layout, so this
  // pins the structure that keeps it on the first line: floated, one text-xs line tall, not shrinkable by flex.
  it("each stat card's icon sits on the label's first line: floated, one line tall, and the label is plain text", async () => {
    renderPage();
    await screen.findByText("No appointments today.");
    for (const id of ["stat-today", "stat-week", "stat-deposits"]) {
      const row = screen.getByTestId(id).firstElementChild as HTMLElement;
      expect(row.className).not.toMatch(/(^| )(flex|items-center)( |$)/);
      const iconBox = row.firstElementChild as HTMLElement;
      expect(iconBox.className).toContain("float-left");
      expect(iconBox.className).toContain("h-4");
      expect(iconBox).toHaveAttribute("aria-hidden", "true");
      expect(iconBox.querySelector("svg")).not.toBeNull();
    }
    expect(screen.getByTestId("stat-deposits").firstElementChild).toHaveTextContent(/^Unpaid deposits \(7 days\)$/);
  });
});

// S01: "today" and "this week" are the studio's days. The studio here is in Los Angeles, a zone that
// differs from both a developer's machine and CI's UTC, so the old browser-day range can't pass by luck.
describe("DashboardPage — the studio's today (S01)", () => {
  afterEach(() => { vi.useRealTimers(); });

  it("asks for the studio's midnight-to-midnight, not the viewer's", async () => {
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date("2026-11-16T05:00:00Z")); // Sun 15 Nov 21:00 in Los Angeles; Mon 16 Nov in Europe and UTC
    const ranges: { from: string | null; to: string | null }[] = [];
    server.use(
      http.get("http://localhost/api/v1/studios/me", () =>
        HttpResponse.json({ id: "stud-0001", timezone: "America/Los_Angeles", currency: "EUR" })),
      http.get("http://localhost/api/v1/appointments", ({ request }) => {
        const url = new URL(request.url);
        ranges.push({ from: url.searchParams.get("from"), to: url.searchParams.get("to") });
        return HttpResponse.json([]);
      }),
    );
    renderPage();
    expect(await screen.findByText("No appointments today.")).toBeInTheDocument();
    // PST is UTC-8: the studio's Sun 15 Nov runs 08:00Z to 08:00Z; its week ends Sun 22 Nov 08:00Z.
    expect(ranges).toContainEqual({ from: "2026-11-15T08:00:00.000Z", to: "2026-11-16T08:00:00.000Z" });
    expect(ranges).toContainEqual({ from: "2026-11-15T08:00:00.000Z", to: "2026-11-22T08:00:00.000Z" });
    expect(screen.getByTestId("dashboard-date")).toHaveTextContent("Sunday 15 November");
  });

  it("shows today's count as unavailable, never 0, when the appointments can't be loaded", async () => {
    server.use(http.get("http://localhost/api/v1/appointments", () => HttpResponse.json({ message: "x" }, { status: 500 })));
    renderPage();
    const stat = await screen.findByTestId("stat-today");
    expect(await within(stat).findByLabelText("Unavailable")).toBeInTheDocument();
    expect(stat).not.toHaveTextContent(/\b0\b/);
  });
});

// C04's "no active services" moved from a dashboard notice to the server's setup checklist (22 Nov 2026):
// SetupChecklist.test.tsx and SetupReadinessTests / OwnerDashboardIntegrationTests cover it.
