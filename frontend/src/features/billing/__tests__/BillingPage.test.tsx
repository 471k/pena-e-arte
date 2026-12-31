import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { billingApi } from "@/features/billing/billingApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { BillingPage } from "@/features/billing/components/BillingPage";
import type { SubscriptionResponse, OwnerPlanResponse, PlanUsageResponse, CancellationQuoteResponse } from "@/features/billing/billing.types";
import type { StudioResponse } from "@/features/studios/studiosApi";
import { toast } from "sonner";

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

// The Billing page for a studio that isn't on a POK card plan (cash or transfer, Free, a trial, ended), plus the cancel
// dialog's quote rules. The POK card plan is in BillingPage.pok.test.tsx. W9 (9 Dec 2026) removed the Stripe cases:
// "Change plan" and "Manage billing" for a Stripe-billed plan, the Stripe checkout return, "Next charge".

// ── Seed data ──────────────────────────────────────────────────────────────────

const PLANS: OwnerPlanResponse[] = [
  {
    id:                    "plan-1",
    name:                  "Starter",
    yearlyDiscountPercent: 17,
    currency:              "EUR",
    yearlySavingAmount:    null,
    yearlyMonthsFree:      null,
    allowBrandingRemoval:  false,
    maxArtists:               null,
    maxAppointmentsPerMonth:  null,
    maxNotificationsPerMonth: null,
    maxStorageGb:             null,
    maxLocations:             null,
    allowApiAccess:           false,
    prioritySupport:          false,
    allowMarketingCampaigns: false,
    prices: [
      { id: "price-1-m", interval: "Monthly", price: 29, isActive: true, isPurchasable: false },
    ],
  },
  {
    id:                    "plan-2",
    name:                  "Pro",
    yearlyDiscountPercent: 17,
    currency:              "EUR",
    yearlySavingAmount:    null,
    yearlyMonthsFree:      null,
    allowBrandingRemoval:  true,
    maxArtists:               null,
    maxAppointmentsPerMonth:  null,
    maxNotificationsPerMonth: null,
    maxStorageGb:             null,
    maxLocations:             null,
    allowApiAccess:           false,
    prioritySupport:          false,
    allowMarketingCampaigns: false,
    prices: [
      { id: "price-2-m", interval: "Monthly", price: 49, isActive: true, isPurchasable: false },
      { id: "price-2-y", interval: "Yearly", price: 490, isActive: true, isPurchasable: false },
    ],
  },
];

const ACTIVE_STUDIO: StudioResponse = {
  id:                   "stud-0001",
  name:                 "Ink Soul",
  slug:                 "ink-soul",
  city:                 "Porto",
  latitude:             41.1,
  longitude:            -8.6,
  showPlatformBranding: true,
  allowBrandingRemoval: false, allowApiAccess: false,
  trialExpiresAt:       "2099-01-01T00:00:00Z",
  createdAt:            "2024-01-01T00:00:00Z",
  isActive:             true,
  slugLockedAt:         null,
  phoneNumber:          null,
  instagramHandle:      null,
  nipt:                 null,
  isSolo:               false,
  isPublished:          true,
  timezone:             "Europe/Tirane",
  addressLine1:         null,
  addressLine2:         null,
  postalCode:           null,
  countryCode: "AL",
  currency: "EUR",
  currencyLocked: false,
};

const SUSPENDED_STUDIO: StudioResponse = { ...ACTIVE_STUDIO, isActive: false };

const BASE_SUB: SubscriptionResponse = {
  id:                     "sub-0001",
  studioId:               "stud-0001",
  planId:                 "plan-1",
  billingInterval:        "Monthly",
  pendingPlanId:          null,
  pendingBillingInterval: null,
  status:                 "Active",
  trialExpiresAt:         new Date(Date.now() + 7 * 86_400_000).toISOString(),
  currentPeriodEnd:       new Date(Date.now() + 30 * 86_400_000).toISOString(),
  gracePeriodEnd:         new Date(Date.now() + 7 * 86_400_000).toISOString(),
  cancelAtPeriodEnd:      false,
  billingProvider:        "Pok",
  pokCurrency:            "ALL",
  pokSubscriptionState:   null,
  pastDueSince:           null,
  pokBilled:              false,
};

const SUB_ACTIVE_CASH: SubscriptionResponse = { ...BASE_SUB, status: "Active" };
const SUB_ACTIVE_PENDING: SubscriptionResponse = {
  ...SUB_ACTIVE_CASH, pendingPlanId: "plan-2", pendingBillingInterval: "Monthly",
};
const SUB_ACTIVE_YEARLY_CASH: SubscriptionResponse = {
  ...SUB_ACTIVE_CASH, planId: "plan-2", billingInterval: "Yearly",
};
// A yearly card plan billed through POK: the plan with a refund to quote (the cancel dialog's quote rules below).
const SUB_POK_YEARLY: SubscriptionResponse = {
  ...BASE_SUB, planId: "plan-2", billingInterval: "Yearly", pokCurrency: "EUR", pokSubscriptionState: "active",
  pokBilled: true, pokBilledAmount: 790, pokBilledCurrency: "EUR",
};
const SUB_ACTIVE_FREE: SubscriptionResponse = { ...BASE_SUB, status: "Active", planId: "plan-free" };

const FREE_PLAN: OwnerPlanResponse = {
  id:                    "plan-free",
  name:                  "Free",
  yearlyDiscountPercent: 0,
  currency:              "EUR",
  yearlySavingAmount:    null,
  yearlyMonthsFree:      null,
  allowBrandingRemoval:  false,
  maxArtists:               1,
  maxAppointmentsPerMonth:  15,
  maxNotificationsPerMonth: 50,
  maxStorageGb:             1,
  maxLocations:             1,
  allowApiAccess:           false,
  prioritySupport:          false,
  allowMarketingCampaigns: false,
  prices: [
    { id: "price-free-m", interval: "Monthly", price: 0, isActive: true, isPurchasable: true },
  ],
};
const SUB_TRIALING: SubscriptionResponse    = { ...BASE_SUB, status: "Trialing",    planId: null };
const SUB_GRACE: SubscriptionResponse       = { ...BASE_SUB, status: "GracePeriod", planId: null };
const SUB_PAST_DUE: SubscriptionResponse    = { ...BASE_SUB, status: "PastDue" };
const SUB_CANCELLED: SubscriptionResponse   = { ...BASE_SUB, status: "Cancelled",   planId: null };

const USAGE: PlanUsageResponse = {
  planName:              "Starter",
  artists:               { current: 2,   max: 6 },
  appointmentsPerMonth:  { current: 12,  max: 40 },
  smsPerMonth:           { current: 30,  max: 50 },
  storageGb:             { current: 1.2, max: 2 },
  locations:             { current: 1,   max: 1 },
};

// The page sets window.location.href when it sends the owner to POK: mock it for testing
Object.defineProperty(window, "location", {
  value: { href: "", assign: vi.fn() },
  writable: true,
});

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  // RUN17: complete business details for the tax invoice, so a paid plan can be paid.
  http.get("http://localhost/api/v1/billing/details", () => HttpResponse.json({ isComplete: true, billingName: "Ink Test", addressLine: "Rruga Test 1", city: "Tirana", countryCode: "AL", idKind: "Nipt", nipt: "X00000000T", personalNumberLast3: null, updatedAt: null, prefill: null })),
  http.get("http://localhost/api/v1/billing/subscription", () =>
    HttpResponse.json(SUB_ACTIVE_CASH),
  ),
  http.get("http://localhost/api/v1/billing/plans", () =>
    HttpResponse.json(PLANS),
  ),
  http.get("http://localhost/api/v1/studios/me", () =>
    HttpResponse.json(ACTIVE_STUDIO),
  ),
  http.get("http://localhost/api/v1/billing/usage", () =>
    HttpResponse.json(null),
  ),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); vi.clearAllMocks(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore() {
  return configureStore({
    reducer: {
      auth:                      authReducer,
      ui:                        uiReducer,
      [billingApi.reducerPath]:  billingApi.reducer,
      [studiosApi.reducerPath]:  studiosApi.reducer,
    },
    middleware: (gd) => gd().concat(billingApi.middleware, studiosApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u3", email: "owner@ink.test" }, token: "fake-token", tenantId: "t1", role: "owner", pendingReferralCode: null, impersonation: null } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

function renderPage(initialPath = "/billing") {
  const store = makeStore();
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[initialPath]}>
        <Routes>
          <Route path="/billing"           element={<BillingPage />} />
          <Route path="/billing/subscribe" element={<div data-testid="subscribe-page" />} />
          <Route path="/login"             element={<div data-testid="login-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("BillingPage", () => {

  // --- Loading / error states ---

  it("shows a skeleton loading state while data is loading", () => {
    renderPage();
    expect(screen.getByLabelText("Loading billing information")).toBeInTheDocument();
  });

  it("shows an error message when the subscription fetch fails", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json({ message: "Server error" }, { status: 500 }),
      ),
    );
    renderPage();
    expect(await screen.findByText(/failed to load subscription/i)).toBeInTheDocument();
  });

  // --- Header ---

  it("renders the Billing header", async () => {
    renderPage();
    // The header contains a span with "Billing" text (not just any text with "billing")
    expect(await screen.findByText("Billing")).toBeInTheDocument();
  });

  // --- Active (cash-billed) ---

  it("shows the Active status label", async () => {
    renderPage();
    expect(await screen.findByText("Active")).toBeInTheDocument();
  });

  it("shows the unconfirmed POK card payment with a way back to the plans (W1 S2)", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json({ ...BASE_SUB, pokSubscriptionState: "pending" }),
      ),
    );
    renderPage();
    expect(await screen.findByText(/card payment not confirmed yet/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /back to plans/i })).toBeInTheDocument();
  });

  it("shows no POK payment card when no card payment is waiting", async () => {
    renderPage();
    await screen.findByText("Active");
    expect(screen.queryByText(/card payment not confirmed yet/i)).not.toBeInTheDocument();
  });

  it("shows how long a cash plan is paid for", async () => {
    renderPage();
    expect(await screen.findByText(/paid until/i)).toBeInTheDocument();
  });

  it("shows the current plan name when planId resolves to a known plan", async () => {
    renderPage();
    // plan-1 = "Starter"
    expect(await screen.findByText("Starter")).toBeInTheDocument();
  });

  it("shows the cash-billed subscription card for an Active plan that isn't billed by card through POK", async () => {
    renderPage();
    expect(await screen.findByText(/cash-billed subscription/i)).toBeInTheDocument();
  });

  it("cash card says the owner pays on POK's page, without promising self-serve plan changes", async () => {
    renderPage();
    expect(await screen.findByText(/you pay on POK's secure page/i)).toBeInTheDocument();
    expect(screen.getByText(/prefer to keep paying cash\?/i)).toBeInTheDocument();
    expect(screen.queryByText(/manage your plan yourself/i)).not.toBeInTheDocument();
  });

  it("where paid plans can't be bought (Billing:Provider = None), the cash card offers no switch to card billing", async () => {
    server.use(http.get("http://localhost/api/v1/billing/subscription", () =>
      HttpResponse.json({ ...SUB_ACTIVE_CASH, billingProvider: "None" })));
    renderPage();
    expect(await screen.findByText("Your subscription is settled in cash.")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /switch to card billing/i })).not.toBeInTheDocument();
    expect(screen.queryByText(/POK's secure page/i)).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Cancel plan" })).toBeInTheDocument();
    // Without a card to choose there is nothing to prefer cash to.
    expect(screen.getByText(/questions about your payment\?/i)).toBeInTheDocument();
    expect(screen.queryByText(/prefer to keep paying cash/i)).not.toBeInTheDocument();
  });

  describe("CASH-PLANS: the month paid by hand is over", () => {
    // 23:30 in Tirana on the 19th: the notice names the studio's day, as the emails do, not this machine's.
    const UNPAID: SubscriptionResponse = {
      ...SUB_ACTIVE_CASH, currentPeriodEnd: "2027-01-19T22:30:00Z",
      cashUnpaidSince: "2027-01-19T22:30:00Z", cashMovesToFreeOn: "2027-01-27T07:17:00Z",
    };
    const show = (sub: SubscriptionResponse) => server.use(
      http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json(sub)),
      http.get("http://localhost/api/v1/studios/me", () => HttpResponse.json({ ...ACTIVE_STUDIO, timezone: "Europe/Tirane" })));

    it("says what happens and when, above the plan, with both ways to pay", async () => {
      show(UNPAID);
      const user = userEvent.setup();
      renderPage();
      const notice = await screen.findByTestId("cash-plan-unpaid");
      await waitFor(() => expect(notice).toHaveTextContent(
        "Your paid month ended on 19 Jan 2027. Pay the next month by 27 Jan 2027 to keep Starter. After that your studio moves to the Free plan. Nothing is deleted."));
      expect(notice).toHaveAttribute("role", "status");
      expect(notice.compareDocumentPosition(screen.getByText("Active")) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
      expect(within(notice).getByRole("link", { name: "Contact us" })).toHaveAttribute("href", expect.stringMatching(/^mailto:\S+@\S+$/));
      // Each way to pay stands once on the page.
      expect(screen.getAllByRole("link", { name: "Contact us" })).toHaveLength(1);
      expect(screen.getAllByRole("button", { name: /switch to card billing/i })).toHaveLength(1);
      expect(screen.getByRole("button", { name: "Cancel plan" })).toBeInTheDocument();

      await user.click(within(notice).getByRole("button", { name: "Switch to card billing" }));
      expect(screen.getByTestId("subscribe-page")).toBeInTheDocument();
    });

    it("where a plan can't be bought by card, only 'Contact us' is offered", async () => {
      show({ ...UNPAID, billingProvider: "None" });
      renderPage();
      const notice = await screen.findByTestId("cash-plan-unpaid");
      expect(within(notice).getByRole("link", { name: "Contact us" })).toBeInTheDocument();
      expect(screen.queryByRole("button", { name: /switch to card billing/i })).not.toBeInTheDocument();
    });

    it("says nothing while the month is paid, and for a plan that is left alone", async () => {
      show({ ...UNPAID, cashUnpaidSince: null, cashMovesToFreeOn: null });
      renderPage();
      expect(await screen.findByText(/paid until/i)).toBeInTheDocument();
      expect(screen.queryByTestId("cash-plan-unpaid")).not.toBeInTheDocument();
      expect(screen.getByRole("button", { name: /switch to card billing/i })).toBeInTheDocument();
      expect(screen.getByRole("link", { name: "Contact us" })).toBeInTheDocument();
    });
  });

  it("Switch to card billing button navigates to /billing/subscribe", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText(/cash-billed subscription/i);

    await user.click(screen.getByRole("button", { name: /switch to card billing/i }));

    expect(screen.getByTestId("subscribe-page")).toBeInTheDocument();
  });

  it("does not show the Subscribe/Reactivate button when subscription is Active", async () => {
    renderPage();
    await screen.findByText("Active");
    expect(screen.queryByRole("button", { name: /^subscribe$/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^reactivate$/i })).not.toBeInTheDocument();
  });

  // --- Trialing ---

  it("shows the Trial status label when Trialing", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_TRIALING),
      ),
    );
    renderPage();
    expect(await screen.findByText("Trial")).toBeInTheDocument();
  });

  it("shows the Subscribe button when Trialing", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_TRIALING),
      ),
    );
    renderPage();
    expect(await screen.findByRole("button", { name: /^subscribe$/i })).toBeInTheDocument();
  });

  it("shows trial end date and days remaining when Trialing", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_TRIALING),
      ),
    );
    renderPage();
    expect(await screen.findByText(/trial ends/i)).toBeInTheDocument();
    expect(screen.getByText(/days remaining/i)).toBeInTheDocument();
  });

  it("Subscribe button (Trialing) navigates to /billing/subscribe", async () => {
    const user = userEvent.setup();
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_TRIALING),
      ),
    );
    renderPage();
    await screen.findByRole("button", { name: /^subscribe$/i });

    await user.click(screen.getByRole("button", { name: /^subscribe$/i }));

    expect(screen.getByTestId("subscribe-page")).toBeInTheDocument();
  });

  // --- GracePeriod ---

  it("shows the Grace Period status label when in GracePeriod", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_GRACE),
      ),
    );
    renderPage();
    expect(await screen.findByText("Grace Period")).toBeInTheDocument();
  });

  it("shows the Subscribe button when in GracePeriod", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_GRACE),
      ),
    );
    renderPage();
    expect(await screen.findByRole("button", { name: /^subscribe$/i })).toBeInTheDocument();
  });

  it("shows amber read-only warning with days left when in GracePeriod", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_GRACE),
      ),
    );
    renderPage();
    expect(await screen.findByText(/read-only mode/i)).toBeInTheDocument();
    expect(screen.getByText(/days left/i)).toBeInTheDocument();
  });

  // --- PastDue ---

  it("shows the Payment Failed status label when PastDue", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_PAST_DUE),
      ),
    );
    renderPage();
    expect(await screen.findByText("Payment Failed")).toBeInTheDocument();
  });

  it("shows the Reactivate button when PastDue", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_PAST_DUE),
      ),
    );
    renderPage();
    expect(await screen.findByRole("button", { name: /reactivate/i })).toBeInTheDocument();
  });

  it("shows the red payment-failed warning when PastDue", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_PAST_DUE),
      ),
    );
    renderPage();
    expect(await screen.findByText(/your last payment failed/i)).toBeInTheDocument();
    // W9: no payment method to update (that was the Stripe portal); the header's Reactivate leads to the plans.
    expect(screen.getByText("Choose a plan again to restore access.")).toBeInTheDocument();
    expect(screen.queryByText(/update your payment method/i)).not.toBeInTheDocument();
  });

  // --- Cancelled ---

  it("shows the Cancelled status label when Cancelled", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_CANCELLED),
      ),
    );
    renderPage();
    expect(await screen.findByText("Cancelled")).toBeInTheDocument();
  });

  it("shows the Reactivate button when Cancelled", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_CANCELLED),
      ),
    );
    renderPage();
    expect(await screen.findByRole("button", { name: /reactivate/i })).toBeInTheDocument();
  });

  it("shows subscription-cancelled message when Cancelled", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_CANCELLED),
      ),
    );
    renderPage();
    expect(await screen.findByText(/subscription has been cancelled/i)).toBeInTheDocument();
  });

  // --- Pending plan change ---

  it("shows the scheduled plan change card when pendingPlanId is set", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_PENDING),
      ),
    );
    renderPage();
    expect(await screen.findByText(/scheduled plan change/i)).toBeInTheDocument();
  });

  it("shows the pending plan name in the scheduled change card", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_PENDING),
      ),
    );
    renderPage();
    // plan-2 = "Pro"
    expect(await screen.findByText(/your plan changes to/i)).toBeInTheDocument();
    expect(await screen.findByText(/\bpro\b/i)).toBeInTheDocument();
  });

  it("Keep current plan button calls the cancelPlanChange mutation", async () => {
    const cancelSpy = vi.fn();
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_PENDING),
      ),
      http.delete(
        "http://localhost/api/v1/billing/subscription/plan/pending",
        () => {
          cancelSpy();
          return HttpResponse.json(SUB_ACTIVE_CASH);
        },
      ),
    );

    const user = userEvent.setup();
    renderPage();
    await screen.findByText(/scheduled plan change/i);

    await user.click(screen.getByRole("button", { name: /keep current plan/i }));

    await waitFor(() => expect(cancelSpy).toHaveBeenCalledOnce());
    await waitFor(() => expect(toast.success).toHaveBeenCalledWith("Scheduled plan change cancelled."));
  });

  it("a failed cancel of the scheduled plan change shows an error toast, not a silent no-op", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_PENDING),
      ),
      http.delete(
        "http://localhost/api/v1/billing/subscription/plan/pending",
        () => HttpResponse.json({ message: "Server error" }, { status: 500 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();
    await screen.findByText(/scheduled plan change/i);

    await user.click(screen.getByRole("button", { name: /keep current plan/i }));

    await waitFor(() =>
      expect(toast.error).toHaveBeenCalledWith("Failed to cancel the scheduled plan change."));
    expect(toast.success).not.toHaveBeenCalled();
  });

  // --- Studio suspension ---

  it("shows the studio-suspended card when the studio is not active", async () => {
    server.use(
      http.get("http://localhost/api/v1/studios/me", () =>
        HttpResponse.json(SUSPENDED_STUDIO),
      ),
    );
    renderPage();
    expect(await screen.findByText(/studio suspended/i)).toBeInTheDocument();
  });

  it("does not show the studio-suspended card when the studio is active", async () => {
    renderPage();
    await screen.findByText("Active");
    expect(screen.queryByText(/studio suspended/i)).not.toBeInTheDocument();
  });

  // ── Plan badge and price display ──────────────────────────────────────────────

  it("shows plan name as a badge (not 'Plan: Starter')", async () => {
    renderPage();
    expect(await screen.findByText("Starter")).toBeInTheDocument();
    expect(screen.queryByText(/^plan:/i)).not.toBeInTheDocument();
  });

  it("shows monthly price for Active subscription", async () => {
    renderPage();
    await screen.findByText("Active");
    // The price itself, not any "29": currentPeriodEnd is now + 30 days, so the renewal date reads "29 ..."
    // about one day a month (found by the clock sweep's leap-day leg).
    const priceEl = screen.getByText(/€\s?29(?!\d)/);
    expect(priceEl).toBeInTheDocument();
  });

  it("shows 'Paid until' (never 'Next charge') for Active cash-billed subscription", async () => {
    renderPage();
    await screen.findByText("Active");
    expect(await screen.findByText(/paid until/i)).toBeInTheDocument();
    expect(screen.queryByText(/next charge/i)).not.toBeInTheDocument();
  });

  it("shows '/ year' and the yearly price for a yearly-billed subscription, not '/ month'", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_YEARLY_CASH),
      ),
    );
    renderPage();
    await screen.findByText("Active");
    expect(screen.getAllByText(/490/).length).toBeGreaterThan(0);
    expect(screen.getAllByText(/\/\s*year/i).length).toBeGreaterThan(0);
    expect(screen.queryByText(/\/\s*month/i)).not.toBeInTheDocument();
  });

  // ── Status badge visual indicator ─────────────────────────────────────────────

  it("renders the Active status as a pill element (not just colored text)", async () => {
    renderPage();
    await screen.findByText("Active");
    const activePill = screen.getByText("Active");
    expect(activePill.tagName.toLowerCase()).toBe("span");
  });

  // ── W9: the Stripe customer portal and the Stripe plan change are gone ──────────

  it("shows no Manage billing and no Change plan button for a plan that isn't billed by card through POK", async () => {
    renderPage();
    await screen.findByText("Active");
    expect(screen.queryByRole("button", { name: /manage billing/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /change plan/i })).not.toBeInTheDocument();
  });

  it("ignores a session_id left in the URL by an old Stripe checkout link: nothing is called", async () => {
    // onUnhandledFrame is "error": a call to the removed finalize route would fail this test.
    renderPage("/billing?session_id=cs_test_xxx");
    expect(await screen.findByText("Active")).toBeInTheDocument();
    expect(toast.success).not.toHaveBeenCalled();
  });

  // ── Plan usage panel ───────────────────────────────────────────────────────────

  it("does not show the usage panel when the usage endpoint returns null", async () => {
    renderPage();
    await screen.findByText("Active");
    expect(screen.queryByText(/plan usage/i)).not.toBeInTheDocument();
  });

  it("shows the usage panel with all four displayed dimensions when usage data is present", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/usage", () => HttpResponse.json(USAGE)),
    );
    renderPage();
    await screen.findByText(/plan usage/i);

    expect(screen.getByText("Artists")).toBeInTheDocument();
    expect(screen.getByText("Appointments this month")).toBeInTheDocument();
    expect(screen.getByText("SMS this month")).toBeInTheDocument();
    expect(screen.queryByText("Notifications this month")).not.toBeInTheDocument();
    expect(screen.getByText("Storage")).toBeInTheDocument();
    // Locations isn't enforced yet (D3) — not shown on the owner's usage card.
    expect(screen.queryByText("Locations")).not.toBeInTheDocument();
  });

  it("shows current/max for a capped dimension", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/usage", () => HttpResponse.json(USAGE)),
    );
    renderPage();
    await screen.findByText(/plan usage/i);

    expect(screen.getByText("2 / 6")).toBeInTheDocument();
  });

  it("more artists than the plan includes: says that everyone keeps working and nobody can be added", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () =>
      HttpResponse.json({ ...USAGE, artists: { current: 2, max: 1 } })));
    renderPage();
    expect(await screen.findByText("Your plan includes 1 artist. Everyone keeps working, but you can't add another.")).toBeInTheDocument();
    expect(screen.getByText("2 / 1")).toBeInTheDocument();
  });

  it("artists at the plan's limit: no such sentence", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () =>
      HttpResponse.json({ ...USAGE, artists: { current: 6, max: 6 } })));
    renderPage();
    expect(await screen.findByText("6 / 6")).toBeInTheDocument();
    expect(screen.queryByText(/can't add another/)).not.toBeInTheDocument();
  });

  it("shows 'Unlimited' for a dimension with a null max", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/usage", () =>
        HttpResponse.json({ ...USAGE, appointmentsPerMonth: { current: 12, max: null } }),
      ),
    );
    renderPage();
    await screen.findByText(/plan usage/i);

    expect(screen.getByText(/12 · Unlimited/)).toBeInTheDocument();
  });

  it("shows the fractional storage value with one decimal", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/usage", () => HttpResponse.json(USAGE)),
    );
    renderPage();
    await screen.findByText(/plan usage/i);

    expect(screen.getByText("1.2 / 2 GB")).toBeInTheDocument();
  });

  // W3: the SMS allowance row.
  it("shows SMS used against the allowance, with no used-up note while some are left", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () => HttpResponse.json(USAGE)));
    renderPage();
    await screen.findByText(/plan usage/i);

    expect(screen.getByText("30 / 50")).toBeInTheDocument();
    expect(screen.queryByText(/SMS (for this month )?used up/i)).not.toBeInTheDocument();
  });

  it("says messages go by email, and everything else keeps working, when the month's SMS are used up", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () =>
      HttpResponse.json({ ...USAGE, smsPerMonth: { current: 50, max: 50 } })));
    renderPage();
    await screen.findByText(/plan usage/i);

    expect(screen.getByText("50 / 50")).toBeInTheDocument();
    expect(screen.getByText("SMS for this month used up. Messages go by email until the 1st of next month. Everything else keeps working."))
      .toBeInTheDocument();
  });

  it("on a plan with no SMS (Free) says reminders go by email instead of drawing an empty bar", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () =>
      HttpResponse.json({ ...USAGE, smsPerMonth: { current: 0, max: 0 } })));
    renderPage();
    await screen.findByText(/plan usage/i);

    expect(screen.getByText("0 of 0 — reminders go by email")).toBeInTheDocument();
  });

  it("leaves the SMS row out when the API sends no SMS figure (an API from before W3)", async () => {
    const { smsPerMonth: _omit, ...withoutSms } = USAGE;
    void _omit;
    server.use(http.get("http://localhost/api/v1/billing/usage", () => HttpResponse.json(withoutSms)));
    renderPage();
    await screen.findByText(/plan usage/i);

    expect(screen.getByText("Artists")).toBeInTheDocument();
    expect(screen.queryByText("SMS this month")).not.toBeInTheDocument();
  });

  // W4 (R8): over a capped plan's monthly bookings, the usage card says the requests were kept and links to upgrade.
  it("shows the over-limit booking callout in the usage card when appointments are over the cap", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () =>
      HttpResponse.json({ ...USAGE, appointmentsPerMonth: { current: 41, max: 40 } })));
    renderPage();
    await screen.findByText(/plan usage/i);

    expect(screen.getByTestId("booking-cap-callout")).toHaveTextContent("41 of 40 booking requests this month");
  });

  // FU10: a trialing studio (no plan yet) sees the card, with SMS capped at the trial allowance and the rest unlimited.
  const TRIAL_USAGE: PlanUsageResponse = {
    planName:              "Trial",
    artists:               { current: 2,   max: null },
    appointmentsPerMonth:  { current: 9,   max: null },
    smsPerMonth:           { current: 31,  max: 120 },
    storageGb:             { current: 0.4, max: null },
    locations:             { current: 1,   max: null },
    isTrial:               true,
  };

  it("during the trial shows the usage card with the trial SMS allowance and everything else unlimited", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () => HttpResponse.json(TRIAL_USAGE)));
    renderPage();
    await screen.findByText("Usage during your trial");

    expect(screen.queryByText("Plan usage")).not.toBeInTheDocument();
    // RUN8 Phase 9: 120 for the whole trial, not a month.
    expect(screen.getByText("Your trial includes 120 SMS in total. Everything else is unlimited."))
      .toBeInTheDocument();
    expect(screen.getByText("31 / 120")).toBeInTheDocument();
    expect(screen.getByText("SMS")).toBeInTheDocument();
    expect(screen.queryByText("SMS this month")).not.toBeInTheDocument();
    expect(screen.getByText("2 · Unlimited")).toBeInTheDocument();
    expect(screen.queryByTestId("booking-cap-callout")).not.toBeInTheDocument();
  });

  it("RUN8 Phase 9: a trial's used-up SMS allowance lasts for the rest of the trial, not until the 1st", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () =>
      HttpResponse.json({ ...TRIAL_USAGE, smsPerMonth: { current: 120, max: 120 } })));
    renderPage();

    expect(await screen.findByText("Trial SMS used up. Messages now go by email for the rest of your trial. Everything else keeps working."))
      .toBeInTheDocument();
    expect(screen.queryByText(/until the 1st of next month/)).not.toBeInTheDocument();
  });

  it("during the trial, a used-up SMS allowance says messages go by email", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () =>
      HttpResponse.json({ ...TRIAL_USAGE, smsPerMonth: { current: 120, max: 120 } })));
    renderPage();
    await screen.findByText("Usage during your trial");

    expect(screen.getByText("120 / 120")).toBeInTheDocument();
    expect(screen.getByText(/Trial SMS used up\. Messages now go by email/)).toBeInTheDocument();
  });

  it("a paid plan's card keeps the \"Plan usage\" heading and no trial note", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () =>
      HttpResponse.json({ ...USAGE, isTrial: false })));
    renderPage();
    await screen.findByText(/plan usage/i);

    expect(screen.queryByText("Usage during your trial")).not.toBeInTheDocument();
    expect(screen.queryByText(/your trial includes/i)).not.toBeInTheDocument();
  });

  it("hides the usage card, and the rest of Billing still works, when the usage request fails", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () => new HttpResponse(null, { status: 500 })));
    renderPage();
    await screen.findByText("Active");

    expect(screen.queryByText(/plan usage/i)).not.toBeInTheDocument();
    expect(screen.queryByText("Usage during your trial")).not.toBeInTheDocument();
  });

  it("shows no booking callout at or under the cap", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () => HttpResponse.json(USAGE)));
    renderPage();
    await screen.findByText(/plan usage/i);

    expect(screen.queryByTestId("booking-cap-callout")).not.toBeInTheDocument();
  });

  // ── Free plan ──────────────────────────────────────────────────────────────────

  it("shows 'Upgrade' button when the studio is on an active Free plan", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, FREE_PLAN]),
      ),
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_FREE),
      ),
    );
    renderPage();
    expect(await screen.findByRole("button", { name: /^upgrade$/i })).toBeInTheDocument();
  });

  it("hides the 'Cash-billed subscription' card when the studio is on a Free plan", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, FREE_PLAN]),
      ),
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_FREE),
      ),
    );
    renderPage();
    await screen.findByText("Active");
    expect(screen.queryByText(/cash-billed subscription/i)).not.toBeInTheDocument();
  });

  it("shows the 'Free plan' info card with an Upgrade CTA when on a Free plan", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, FREE_PLAN]),
      ),
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_FREE),
      ),
    );
    renderPage();
    expect(await screen.findByText(/permanent Free plan/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /upgrade plan/i })).toBeInTheDocument();
  });

  it("shows a 'Free' price label (not €0) when on a Free plan", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, FREE_PLAN]),
      ),
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_FREE),
      ),
    );
    renderPage();
    await screen.findByText("Active");
    // "Free" appears twice: the plan-name badge + the price line
    expect(screen.getAllByText("Free")).toHaveLength(2);
    expect(screen.queryByText(/€\s?0/)).not.toBeInTheDocument();
  });

  it("does not show a renewal date when on a Free plan", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, FREE_PLAN]),
      ),
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_FREE),
      ),
    );
    renderPage();
    await screen.findByText("Active");
    expect(screen.queryByText(/paid until/i)).not.toBeInTheDocument();
    expect(screen.queryByText(/next charge/i)).not.toBeInTheDocument();
  });
});

// ── E05b-2 (O07): a cancellation can't outrun its quote ─────────────────────────

const YEARLY_QUOTE: CancellationQuoteResponse = {
  billingInterval: "Yearly", refundAmount: 553, monthsUsed: 3, accessEndDate: new Date().toISOString(),
  amountPaid: 790, monthlyReferencePrice: 79, invoiceId: "inv-1",
};
const NEXT_MONTH_QUOTE: CancellationQuoteResponse = { ...YEARLY_QUOTE, refundAmount: 474, monthsUsed: 4 };
const CASH_QUOTE: CancellationQuoteResponse = {
  billingInterval: "Monthly", refundAmount: 0, monthsUsed: null, accessEndDate: new Date().toISOString(),
  amountPaid: null, monthlyReferencePrice: null, invoiceId: null,
};

async function openCancelDialog(): Promise<HTMLElement> {
  const user = userEvent.setup();
  await user.click(await screen.findByRole("button", { name: "Cancel plan" }));
  return screen.findByRole("alertdialog");
}

// W9: the plan with a refund to quote is a yearly card plan billed through POK (before, a Stripe yearly plan).
describe("Cancel plan dialog (E05b-2)", () => {
  it("confirms exactly the quote on screen", async () => {
    let posted: unknown = null;
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json(SUB_POK_YEARLY)),
      http.get("http://localhost/api/v1/billing/subscription/cancel/quote", () => HttpResponse.json(YEARLY_QUOTE)),
      http.post("http://localhost/api/v1/billing/subscription/cancel", async ({ request }) => {
        posted = await request.json();
        return HttpResponse.json({ ...SUB_ACTIVE_FREE, refundOwedAmount: 553, refundOwedCurrency: "EUR" });
      }),
    );
    renderPage();
    const dialog = await openCancelDialog();
    await within(dialog).findByText(/553/);
    expect(within(dialog).getByText("3 months used of €790 paid")).toBeInTheDocument();

    await userEvent.setup().click(within(dialog).getByRole("button", { name: "Cancel plan" }));

    await waitFor(() => expect(toast.success).toHaveBeenCalledWith(expect.stringMatching(/^Your plan has ended\. Refund of €553 owed\./)));
    expect(posted).toEqual({ billingInterval: "Yearly", refundAmount: 553, monthsUsed: 3, amountPaid: 790, invoiceId: "inv-1" });
  });

  it("can't be confirmed when the quote fails, and offers a retry instead of a bypass", async () => {
    const cancelSpy = vi.fn();
    let quoteCalls = 0;
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json(SUB_POK_YEARLY)),
      http.get("http://localhost/api/v1/billing/subscription/cancel/quote", () => {
        quoteCalls += 1;
        // No message in the body: a POK plan's dialog shows the server's own reason when there is one (pok tests).
        return quoteCalls === 1
          ? HttpResponse.json({}, { status: 500 })
          : HttpResponse.json(YEARLY_QUOTE);
      }),
      http.post("http://localhost/api/v1/billing/subscription/cancel", () => {
        cancelSpy();
        return HttpResponse.json(SUB_POK_YEARLY);
      }),
    );
    renderPage();
    const dialog = await openCancelDialog();

    expect(await within(dialog).findByText(/can't be cancelled yet/i)).toBeInTheDocument();
    expect(within(dialog).getByRole("button", { name: "Cancel plan" })).toBeDisabled();
    expect(cancelSpy).not.toHaveBeenCalled();

    await userEvent.setup().click(within(dialog).getByRole("button", { name: /try again/i }));

    await within(dialog).findByText(/553/);
    await waitFor(() => expect(within(dialog).getByRole("button", { name: "Cancel plan" })).toBeEnabled());
  });

  it("when the quote changed, cancels nothing and shows the new refund to confirm again", async () => {
    let quoteCalls = 0;
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json(SUB_POK_YEARLY)),
      http.get("http://localhost/api/v1/billing/subscription/cancel/quote", () => {
        quoteCalls += 1;
        return HttpResponse.json(quoteCalls === 1 ? YEARLY_QUOTE : NEXT_MONTH_QUOTE);
      }),
      http.post("http://localhost/api/v1/billing/subscription/cancel", () =>
        HttpResponse.json(
          { status: 409, message: "Your refund changed since you opened this.", code: "CANCELLATION_QUOTE_CHANGED" },
          { status: 409 },
        ),
      ),
    );
    renderPage();
    const dialog = await openCancelDialog();
    await within(dialog).findByText(/553/);

    await userEvent.setup().click(within(dialog).getByRole("button", { name: "Cancel plan" }));

    expect(await within(dialog).findByTestId("quote-changed")).toBeInTheDocument();
    expect(await within(dialog).findByText(/474/)).toBeInTheDocument();
    expect(within(dialog).queryByText(/553/)).not.toBeInTheDocument();
    expect(toast.success).not.toHaveBeenCalled();
    expect(toast.error).not.toHaveBeenCalled();
    await waitFor(() => expect(within(dialog).getByRole("button", { name: "Cancel plan" })).toBeEnabled());
  });

  it("cash-billed plans get a quote too, and confirm its zero refund", async () => {
    let posted: unknown = null;
    server.use(
      http.get("http://localhost/api/v1/billing/subscription/cancel/quote", () => HttpResponse.json(CASH_QUOTE)),
      http.post("http://localhost/api/v1/billing/subscription/cancel", async ({ request }) => {
        posted = await request.json();
        return HttpResponse.json({ ...SUB_ACTIVE_CASH, status: "Cancelled" });
      }),
    );
    renderPage();
    const dialog = await openCancelDialog();
    expect(await within(dialog).findByText(/billed in cash/i)).toBeInTheDocument();

    await userEvent.setup().click(within(dialog).getByRole("button", { name: "Cancel plan" }));

    await waitFor(() => expect(toast.success).toHaveBeenCalled());
    expect(posted).toEqual({ billingInterval: "Monthly", refundAmount: 0, monthsUsed: null, amountPaid: null, invoiceId: null });
  });
});

// W5: a plan activated by the TattooOS team (cash or transfer) cancels at the end of the paid period, then Free.
describe("Cash/transfer plan cancels at period end (W5)", () => {
  const CASH_PERIOD_QUOTE: CancellationQuoteResponse = {
    ...CASH_QUOTE, accessEndDate: new Date(Date.now() + 20 * 86_400_000).toISOString(),
  };

  it("the dialog says the plan runs to the paid period's end, then the Free plan, with no refund", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription/cancel/quote", () => HttpResponse.json(CASH_PERIOD_QUOTE)),
    );
    renderPage();
    const dialog = await openCancelDialog();

    expect(await within(dialog).findByText(/keep your plan until/i)).toBeInTheDocument();
    expect(within(dialog).getByText(/moves to the Free plan/i)).toBeInTheDocument();
    expect(within(dialog).getByText(/no refund applies/i)).toBeInTheDocument();
    expect(within(dialog).queryByText(/lose access today/i)).not.toBeInTheDocument();
  });

  it("once cancelled, shows the ending card with the Free plan and Keep my plan, and no second Cancel plan", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json({ ...SUB_ACTIVE_CASH, cancelAtPeriodEnd: true })),
    );
    renderPage();

    expect(await screen.findByText("Subscription ending")).toBeInTheDocument();
    expect(screen.getByText(/then your studio moves to the Free plan/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /keep my plan/i })).toBeInTheDocument();
    expect(screen.getByText(/cancels on/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Cancel plan" })).not.toBeInTheDocument();
  });

  it("Keep my plan undoes it", async () => {
    let kept = false;
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json({ ...SUB_ACTIVE_CASH, cancelAtPeriodEnd: !kept })),
      http.delete("http://localhost/api/v1/billing/subscription/cancel", () => {
        kept = true;
        return HttpResponse.json({ ...SUB_ACTIVE_CASH, cancelAtPeriodEnd: false });
      }),
    );
    renderPage();

    await userEvent.setup().click(await screen.findByRole("button", { name: /keep my plan/i }));

    await waitFor(() => expect(kept).toBe(true));
    expect(await screen.findByRole("button", { name: "Cancel plan" })).toBeInTheDocument();
  });

});
