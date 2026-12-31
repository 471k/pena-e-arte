import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within, waitFor } from "@testing-library/react";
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
import { reportsApi } from "@/features/reports/reportsApi";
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
  cancelAtPeriodEnd:      false,
  billingProvider:        "Pok",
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
  // OWNER-DASHBOARD 2.2: "Revenue today" reads the revenue summary for the studio's day.
  http.get("http://localhost/api/v1/reports/revenue-summary", () => HttpResponse.json({
    monthlyTrend: [], perArtist: [], currency: "EUR", excludedOtherCurrencyCount: 0, periodTotal: 0, periodPaymentCount: 0,
  })),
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

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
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
      [reportsApi.reducerPath]:          reportsApi.reducer,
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
        reportsApi.middleware,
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
          <Route path="/appointments/new"   element={<div data-testid="staff-booking-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

// ── Tests ─────────────────────────────────────────────────────────────────────

describe("DashboardPage", () => {

  // ── Header ──────────────────────────────────────────────────────────────────

  it("titles the page with the studio's date, and offers Book an appointment", async () => {
    renderPage();
    const h1 = screen.getByRole("heading", { level: 1 });
    expect(h1).toHaveAttribute("data-testid", "dashboard-date");
    expect(await screen.findByRole("button", { name: "Book an appointment" })).toBeInTheDocument();
  });

  // ── Today by artist ──────────────────────────────────────────────────────────

  it("has the Today by artist, Needs you and This week sections, in that order", async () => {
    renderPage();
    await screen.findByText("No appointments today");
    // The setup checklist (above the day) has its own heading.
    expect(screen.getAllByRole("heading", { level: 2 }).map((h) => h.textContent).filter((t) => t !== "Finish setting up")).toEqual([
      "Today by artist", "Needs you", "This week",
    ]);
  });

  it("shows skeleton rows while appointments are fetching", () => {
    renderPage();
    expect(screen.getAllByTestId("appointment-skeleton")).toHaveLength(3);
  });

  it("shows 'No appointments today' when the appointment list is empty", async () => {
    renderPage();
    expect(await screen.findByText("No appointments today")).toBeInTheDocument();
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

  it("the line under the date counts today's appointments: cancelled and no-shows left out, requests named", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () => HttpResponse.json([
        APPOINTMENT,
        { ...APPOINTMENT, id: "appt-2", status: "Pending" },
        { ...APPOINTMENT, id: "appt-3", status: "Pending" },
        { ...APPOINTMENT, id: "appt-4", status: "Cancelled" },
        { ...APPOINTMENT, id: "appt-5", status: "NoShow" },
      ])),
    );
    renderPage();
    expect(await screen.findByTestId("day-summary")).toHaveTextContent(/^3 appointments today, 2 not confirmed yet$/);
  });

  it("the line says 'Nothing booked today.' on an empty day, and the day's empty state says what to do", async () => {
    renderPage();
    expect(await screen.findByTestId("day-summary")).toHaveTextContent(/^Nothing booked today\.$/);
    const empty = screen.getByTestId("day-empty");
    expect(empty).toHaveTextContent("No appointments today");
    expect(empty).toHaveTextContent("Book one yourself, or share your booking page so clients can.");
  });

  it("a day of only cancelled bookings still shows them on the timeline, but counts none", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([{ ...APPOINTMENT, status: "Cancelled", clientName: "Rei K." }])),
    );
    renderPage();
    const timeline = await screen.findByTestId("day-timeline");
    expect(within(timeline).getByRole("link", { name: "Rei K., Cancelled" })).toBeInTheDocument();
    expect(screen.getByTestId("day-summary")).toHaveTextContent(/^Nothing booked today\.$/);
  });

  it("draws a lane named after the artist, with a block that names the booking and opens it", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([{ ...APPOINTMENT, clientName: "Genti B.", serviceName: "Fineline rose" }])),
    );
    renderPage();
    const timeline = await screen.findByTestId("day-timeline");
    expect(within(timeline).getByRole("heading", { level: 3, name: "Ana Costa" })).toBeInTheDocument();
    expect(within(timeline).getByRole("link", { name: "Genti B., Fineline rose, Confirmed" }))
      .toHaveAttribute("href", "/appointments/appt-0001");
    // The phone list has the same artist and the same booking.
    const list = screen.getByTestId("day-list");
    expect(within(list).getByRole("heading", { level: 3, name: "Ana Costa" })).toBeInTheDocument();
    expect(within(list).getByRole("link", { name: /^Genti B\., Fineline rose, Confirmed/ })).toBeInTheDocument();
  });

  it("a booking whose artist isn't in the artists list still gets a lane, named from the booking", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([{ ...APPOINTMENT, artistId: "artist-gone", artistName: "Sara Meta" }])),
    );
    renderPage();
    const timeline = await screen.findByTestId("day-timeline");
    expect(within(timeline).getAllByRole("heading", { level: 3 }).map((h) => h.textContent)).toEqual(["Sara Meta"]);
  });

  it("a request with no artist goes in a 'No artist yet' lane, last", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () => HttpResponse.json([
        { ...APPOINTMENT, id: "appt-free", artistId: null, status: "Pending", clientName: "Lorik D." },
        APPOINTMENT,
      ])),
    );
    renderPage();
    const timeline = await screen.findByTestId("day-timeline");
    expect(within(timeline).getAllByRole("heading", { level: 3 }).map((h) => h.textContent)).toEqual(["Ana Costa", "No artist yet"]);
    expect(within(timeline).getByRole("link", { name: "Lorik D., Requested" })).toBeInTheDocument();
  });

  // ── Cash to confirm (was "Awaiting Cash") ─────────────────────────────────
  // E05a: the card used to filter the first 50 payments (oldest first), so a studio with more
  // payments than that lost its newest cash promises. It is now the exceptions' CashToConfirm group,
  // counted by the server.

  it("does not show the cash group when there are no CashPending payments", async () => {
    renderPage();
    await screen.findByText("No appointments today");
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
    await screen.findByText("No appointments today");
    await screen.findByTestId("exceptions-empty");
    expect(paymentsRequested).toBe(false);
  });

  // ── Subscription banner — Active ───────────────────────────────────────────

  it("Active → no subscription banner is shown", async () => {
    renderPage();
    await screen.findByText("No appointments today");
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

  it("an unpaid cash month (CASH-PLANS) → the plan and the day in the studio's zone; the button opens Billing", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json({
          ...SUB_ACTIVE, planId: "plan-solo", currentPeriodEnd: "2027-01-19T22:30:00Z",
          cashUnpaidSince: "2027-01-19T22:30:00Z", cashMovesToFreeOn: "2027-01-27T07:17:00Z",
        })),
      http.get("http://localhost/api/v1/billing/plans", () => HttpResponse.json([{ id: "plan-solo", name: "Solo", prices: [] }])),
    );
    const user = userEvent.setup();
    renderPage();
    expect(await screen.findByText("Your Solo month has ended. Pay by 27 Jan 2027 to keep it.")).toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: "Open billing" }));
    expect(screen.getByTestId("billing-page")).toBeInTheDocument();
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

  it("the empty day offers booking too, outlined: the one primary button stays in the header (2.3)", async () => {
    const user = userEvent.setup();
    renderPage();
    const empty = await screen.findByTestId("day-empty");
    const button = within(empty).getByRole("button", { name: "Book an appointment" });
    expect(button.className).not.toMatch(/\bbg-primary\b/);
    expect(screen.getAllByRole("button", { name: "Book an appointment" })).toHaveLength(2);

    await user.click(button);
    expect(screen.getByTestId("staff-booking-page")).toBeInTheDocument();
  });

  it("empty state shows 'View this week' button", async () => {
    renderPage();
    expect(await screen.findByRole("button", { name: /view this week/i })).toBeInTheDocument();
  });

  it("'View this week' button navigates to /schedule", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /view this week/i });

    await user.click(screen.getByRole("button", { name: /view this week/i }));

    expect(screen.getByTestId("schedule-page")).toBeInTheDocument();
  });

  // ── Header CTA ──────────────────────────────────────────────────────────────

  it("header shows 'Book appointment' always, with today's bookings on the page too", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () =>
        HttpResponse.json([APPOINTMENT]),
      ),
    );
    renderPage();
    await screen.findByTestId("day-timeline");
    expect(screen.getByRole("button", { name: "Book an appointment" })).toBeInTheDocument();
  });

  it("header 'Book an appointment' opens the form to book a client (STAFF-BOOKING); it used to open the Schedule", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("No appointments today");

    await user.click(screen.getAllByRole("button", { name: "Book an appointment" })[0]);

    expect(screen.getByTestId("staff-booking-page")).toBeInTheDocument();
  });

  // ── KPI stat cards ──────────────────────────────────────────────────────────

  // ── This week and unpaid deposits (replace the three stat cards) ──────────────

  it("This week: one dot per Confirmed or Completed, a ring per request, cancelled and no-shows not counted", async () => {
    server.use(
      http.get("http://localhost/api/v1/appointments", () => HttpResponse.json([
        APPOINTMENT,
        { ...APPOINTMENT, id: "appt-2", status: "Completed" },
        { ...APPOINTMENT, id: "appt-3", status: "Pending" },
        { ...APPOINTMENT, id: "appt-4", status: "Cancelled" },
        { ...APPOINTMENT, id: "appt-5", status: "NoShow" },
      ])),
    );
    renderPage();
    const week = await screen.findByTestId("this-week");
    expect(await within(week).findByTestId("week-total")).toHaveTextContent(/^3 appointments\.$/);
    // The legend replaces "One dot each." and describes the chart (aria-describedby).
    const legend = within(week).getByTestId("week-legend");
    expect(legend).toHaveTextContent("One appointment");
    expect(within(week).getByRole("list", { name: "Appointments per day" })).toHaveAttribute("aria-describedby", legend.id);
    const today = within(week).getAllByTestId("week-day")[0];
    expect(today).toHaveAttribute("data-today", "true");
    expect(within(today).getAllByTestId("week-dot")).toHaveLength(2);
    expect(within(today).getAllByTestId("week-ring")).toHaveLength(1);
    expect(today).toHaveTextContent(/3 appointments, 1 waiting/);
    expect(within(week).getAllByTestId("week-day")).toHaveLength(7);
  });

  it("This week shows a skeleton while appointments are loading, never a row of zeros", () => {
    renderPage();
    expect(screen.getByTestId("week-loading")).toBeInTheDocument();
    expect(screen.queryAllByTestId("week-day")).toHaveLength(0);
  });

  it("This week at 0 says so, with no legend, and still draws seven days", async () => {
    renderPage();
    const week = await screen.findByTestId("this-week");
    expect(await within(week).findByTestId("week-total")).toHaveTextContent(/^No appointments this week yet\.$/);
    expect(within(week).queryByTestId("week-legend")).not.toBeInTheDocument();
    expect(within(week).getAllByTestId("week-day")).toHaveLength(7);
  });

  it("the unpaid-deposits number left This week: it is the Deposits due tile now", async () => {
    renderPage();
    await screen.findByText("No appointments today");
    expect(screen.queryByTestId("stat-deposits")).not.toBeInTheDocument();
    expect(within(screen.getByTestId("this-week")).queryByText(/unpaid deposits/i)).not.toBeInTheDocument();
  });

  it("the old stat cards are gone: the week and the day carry those numbers now", async () => {
    renderPage();
    await screen.findByText("No appointments today");
    expect(screen.queryByTestId("stat-today")).not.toBeInTheDocument();
    expect(screen.queryByTestId("stat-week")).not.toBeInTheDocument();
  });
});

// OWNER-DASHBOARD 2.2: four numbers under the header. Each tile loads and fails on its own, and never shows a 0
// it doesn't know.
describe("DashboardPage — the numbers row", () => {
  // A tile's element changes with its state (a link once ready), so wait for the state, then read the current one.
  async function tileIn(id: string, state: "ready" | "error"): Promise<HTMLElement> {
    await waitFor(() => expect(screen.getByTestId(id)).toHaveAttribute("data-state", state));
    return screen.getByTestId(id);
  }

  it("shows the four tiles in order, each a link to where its number comes from", async () => {
    renderPage();
    const row = await screen.findByTestId("numbers-row");
    // A tile is a link once its number is known (loading and error tiles aren't).
    await within(row).findByText("No payments yet");
    await within(row).findByText("New requests show here");
    await within(row).findByTestId("tile-week-value");
    const tiles = within(row).getAllByRole("link");
    expect(tiles.map((a) => a.getAttribute("data-testid"))).toEqual(["tile-revenue", "tile-deposits", "tile-requests", "tile-week"]);
    expect(screen.getByTestId("tile-revenue")).toHaveAttribute("href", "/reports");
    expect(screen.getByTestId("tile-requests")).toHaveAttribute("href", "#needs-you");
    expect(screen.getByTestId("tile-week")).toHaveAttribute("href", "/schedule");
  });

  it("Revenue today: the period total in the studio's currency and the payment count", async () => {
    server.use(http.get("http://localhost/api/v1/reports/revenue-summary", ({ request }) => {
      const url = new URL(request.url);
      // The studio's day, as a from/to pair: never the all-time summary.
      if (!url.searchParams.get("from") || !url.searchParams.get("to")) return HttpResponse.json({}, { status: 400 });
      return HttpResponse.json({
        monthlyTrend: [], perArtist: [], currency: "EUR", excludedOtherCurrencyCount: 0, periodTotal: 205, periodPaymentCount: 3,
      });
    }));
    renderPage();
    const tile = await tileIn("tile-revenue", "ready");
    expect(within(tile).getByText("3 payments")).toBeInTheDocument();
    expect(within(tile).getByTestId("tile-revenue-value")).toHaveTextContent(/205/);
  });

  it("Revenue today at 0 says no payments yet", async () => {
    renderPage();
    const tile = await tileIn("tile-revenue", "ready");
    expect(within(tile).getByText("No payments yet")).toBeInTheDocument();
  });

  it("Revenue today from a server without the period total is an error with Try again, never a 0", async () => {
    server.use(http.get("http://localhost/api/v1/reports/revenue-summary", () =>
      HttpResponse.json({ monthlyTrend: [], perArtist: [], currency: "EUR", excludedOtherCurrencyCount: 0 })));
    renderPage();
    const tile = await tileIn("tile-revenue", "error");
    expect(within(tile).getByText("Couldn't load")).toBeInTheDocument();
    expect(within(tile).getByRole("button", { name: "Try again: revenue today" })).toBeInTheDocument();
    expect(within(tile).queryByTestId("tile-revenue-value")).not.toBeInTheDocument();
  });

  it("Deposits due and Requests waiting are Needs you's own numbers", async () => {
    server.use(http.get("http://localhost/api/v1/dashboard/exceptions", () => HttpResponse.json(exceptions([
      { kind: "UnpaidDeposit", total: 4, items: [] },
      { kind: "Unassigned", total: 2, items: [] },
      { kind: "AwaitingConfirmation", total: 3, items: [] },
    ]))));
    renderPage();
    await tileIn("tile-deposits", "ready");
    expect(screen.getByTestId("tile-deposits-value")).toHaveTextContent("4");
    expect(screen.getByTestId("tile-deposits")).toHaveTextContent("Next 7 days");
    expect(screen.getByTestId("tile-requests-value")).toHaveTextContent("5");
  });

  it("Requests waiting at 0 says where new requests show", async () => {
    renderPage();
    const tile = await tileIn("tile-requests", "ready");
    expect(within(tile).getByText("New requests show here")).toBeInTheDocument();
  });

  it("a failed exceptions read makes both of its tiles errors, and the others still load", async () => {
    server.use(http.get("http://localhost/api/v1/dashboard/exceptions", () => HttpResponse.json({}, { status: 500 })));
    renderPage();
    expect(within(await tileIn("tile-deposits", "error")).getByText("Couldn't load")).toBeInTheDocument();
    expect(within(await tileIn("tile-requests", "error")).getByText("Couldn't load")).toBeInTheDocument();
    expect(within(await tileIn("tile-revenue", "ready")).getByText("No payments yet")).toBeInTheDocument();
  });

  it("Booked this week counts the week's booked appointments and names the week", async () => {
    // "This week" is the studio's next seven days from today (weekDays, as the This week strip), not Monday to Sunday.
    // A fixed Wednesday: the old pattern /Mon \d+ – Sun \d+/ passed only when the suite ran on a Monday (21 Dec).
    vi.useFakeTimers({ toFake: ["Date"] });
    vi.setSystemTime(new Date("2026-12-16T10:00:00Z")); // Wed 16 Dec 11:00 in Tirana
    try {
      const at = new Date().toISOString();
      const booked = { ...APPOINTMENT, date: at, endDate: at, createdAt: at };
      server.use(http.get("http://localhost/api/v1/appointments", () => HttpResponse.json([
        booked,
        { ...booked, id: "appt-2", status: "Completed" },
        { ...booked, id: "appt-3", status: "Cancelled" },
      ])));
      renderPage();
      const tile = await tileIn("tile-week", "ready");
      expect(within(tile).getByTestId("tile-week-value")).toHaveTextContent("2");
      expect(tile).toHaveTextContent("Wed 16 – Tue 22");
    } finally {
      vi.useRealTimers();
    }
  });

  it("while loading, the tiles show skeletons, never a 0", () => {
    renderPage();
    expect(screen.queryByTestId("tile-week-value")).not.toBeInTheDocument();
    expect(screen.queryByTestId("tile-deposits-value")).not.toBeInTheDocument();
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
    expect(await screen.findByText("No appointments today")).toBeInTheDocument();
    // PST is UTC-8: the studio's Sun 15 Nov runs 08:00Z to 08:00Z; its week ends Sun 22 Nov 08:00Z.
    expect(ranges).toContainEqual({ from: "2026-11-15T08:00:00.000Z", to: "2026-11-16T08:00:00.000Z" });
    expect(ranges).toContainEqual({ from: "2026-11-15T08:00:00.000Z", to: "2026-11-22T08:00:00.000Z" });
    expect(screen.getByTestId("dashboard-date")).toHaveTextContent("Sunday 15 November");
  });

  it("says this week couldn't be loaded, never a row of zeros, when the appointments can't be loaded", async () => {
    server.use(http.get("http://localhost/api/v1/appointments", () => HttpResponse.json({ message: "x" }, { status: 500 })));
    renderPage();
    const week = await screen.findByTestId("this-week");
    expect(await within(week).findByRole("alert")).toHaveTextContent("This week couldn't be loaded.");
    expect(within(week).queryAllByTestId("week-day")).toHaveLength(0);
    expect(screen.queryByTestId("day-summary")).not.toBeInTheDocument();
  });
});

// C04's "no active services" moved from a dashboard notice to the server's setup checklist (22 Nov 2026):
// SetupChecklist.test.tsx and SetupReadinessTests / OwnerDashboardIntegrationTests cover it.
