import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { billingApi } from "@/features/billing/billingApi";
import { SubscribePage } from "@/features/billing/components/SubscribePage";
import type { SubscriptionResponse, OwnerPlanResponse } from "@/features/billing/billing.types";

// The subscribe page for a studio that isn't on a POK card plan: cycle toggle, plan cards, the Free plan, the cash
// cases, and Billing:Provider = None (W9). A paid plan's price is its POK price (pokPrices), here in EUR; the POK
// checkout itself is in SubscribePage.pok.test.tsx. W9 (9 Dec 2026) removed the Stripe checkout and change-plan cases.

// ── Seed data ──────────────────────────────────────────────────────────────────

// Starter offers Monthly only — used to prove a tier without a Yearly price stays
// visible (disabled) rather than being silently dropped when the cycle switches.
const PLAN_STARTER: OwnerPlanResponse = {
  id:                    "plan-starter",
  name:                  "Starter",
  yearlyDiscountPercent: 0,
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
    { id: "price-starter-m", interval: "Monthly", price: 29, isActive: true, isPurchasable: false },
  ],
  pokPrices: [{ interval: "Monthly", amount: 29, currency: "EUR" }],
};

// Premium offers both intervals: used for the per-month breakdown.
const PLAN_PREMIUM: OwnerPlanResponse = {
  id:                    "plan-premium",
  name:                  "Premium",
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
    { id: "price-premium-m", interval: "Monthly", price: 49, isActive: true, isPurchasable: false },
    { id: "price-premium-y", interval: "Yearly", price: 490, isActive: true, isPurchasable: false },
  ],
  pokPrices: [
    { interval: "Monthly", amount: 49, currency: "EUR" },
    { interval: "Yearly", amount: 490, currency: "EUR" },
  ],
};

// Growth has a Yearly list price, but no POK plan is on sale for it yet, so the server sends no Yearly
// POK price: must render disabled with the "not available" text, distinct from Starter's case above
// where the Yearly row is missing entirely.
const PLAN_GROWTH_NO_YEARLY_POK_PLAN: OwnerPlanResponse = {
  id:                    "plan-growth",
  name:                  "Growth",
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
  allowMarketingCampaigns: true,
  prices: [
    { id: "price-growth-m", interval: "Monthly", price: 59, isActive: true, isPurchasable: false },
    { id: "price-growth-y", interval: "Yearly", price: 590, isActive: true, isPurchasable: false },
  ],
  pokPrices: [{ interval: "Monthly", amount: 59, currency: "EUR" }],
};

const PLANS: OwnerPlanResponse[] = [PLAN_STARTER, PLAN_PREMIUM];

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

const BASE_SUB: SubscriptionResponse = {
  id:                     "sub-0001",
  studioId:               "stud-0001",
  planId:                 null,
  billingInterval:        "Monthly",
  pendingPlanId:          null,
  pendingBillingInterval: null,
  status:                 "Trialing",
  trialExpiresAt:         new Date(Date.now() + 7 * 86_400_000).toISOString(),
  currentPeriodEnd:       new Date(Date.now() + 30 * 86_400_000).toISOString(),
  gracePeriodEnd:         new Date(Date.now() + 7 * 86_400_000).toISOString(),
  cancelAtPeriodEnd:      false,
  billingProvider:        "Pok",
  pokCurrency:            "EUR",
  pokSubscriptionState:   null,
  pastDueSince:           null,
  pokBilled:              false,
};

const SUB_TRIALING: SubscriptionResponse = { ...BASE_SUB, status: "Trialing" };

const SUB_ACTIVE_CASH: SubscriptionResponse = {
  ...BASE_SUB,
  status:               "Active",
  planId:               "plan-starter",
  billingInterval:      "Monthly",
};

const SUB_ACTIVE_FREE: SubscriptionResponse = {
  ...BASE_SUB,
  status:               "Active",
  planId:               "plan-free",
  billingInterval:      "Monthly",
};

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  // RUN17: complete business details for the tax invoice, so a paid plan can be paid.
  http.get("http://localhost/api/v1/billing/details", () => HttpResponse.json({ isComplete: true, billingName: "Ink Test", addressLine: "Rruga Test 1", city: "Tirana", countryCode: "AL", idKind: "Nipt", nipt: "X00000000T", personalNumberLast3: null, updatedAt: null, prefill: null })),
  http.get("http://localhost/api/v1/billing/plans", () =>
    HttpResponse.json(PLANS),
  ),
  http.get("http://localhost/api/v1/billing/subscription", () =>
    HttpResponse.json(SUB_TRIALING),
  ),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore() {
  return configureStore({
    reducer: {
      auth:                     authReducer,
      ui:                       uiReducer,
      [billingApi.reducerPath]: billingApi.reducer,
    },
    middleware: (gd) => gd().concat(billingApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u3", email: "owner@ink.test" }, token: "fake-token", tenantId: "t1", role: "owner", pendingReferralCode: null, impersonation: null } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

function renderPage() {
  const store = makeStore();
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/billing/subscribe"]}>
        <Routes>
          <Route path="/billing/subscribe" element={<SubscribePage />} />
          <Route path="/billing"           element={<div data-testid="billing-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
  return store;
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("SubscribePage", () => {

  // --- Error / empty states ---

  it("shows an error message when the plans fetch fails", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json({ message: "Server error" }, { status: 500 }),
      ),
    );
    renderPage();
    expect(await screen.findByText(/failed to load plans/i)).toBeInTheDocument();
  });

  it("shows the no-plans message when the plans list is empty", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([]),
      ),
    );
    renderPage();
    expect(await screen.findByText(/no plans available/i)).toBeInTheDocument();
  });

  // --- Billing cycle toggle ---

  it("renders Monthly and Yearly toggle buttons", async () => {
    renderPage();
    await screen.findByRole("button", { name: /^monthly/i });
    expect(screen.getByRole("button", { name: /^monthly/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^yearly/i })).toBeInTheDocument();
  });

  it("defaults to the Monthly billing cycle", async () => {
    renderPage();
    await screen.findByText("Starter");
    expect(screen.getByRole("button", { name: /^monthly/i })).toHaveAttribute("aria-pressed", "true");
    expect(screen.getByRole("button", { name: /^yearly/i })).toHaveAttribute("aria-pressed", "false");
  });

  it("Yearly toggle button shows a badge computed from real prices (D7)", async () => {
    renderPage();
    await screen.findByRole("button", { name: /^monthly/i });
    // Only Premium (49/490) has a Yearly price; 588 - 490 = 98, 98/49 = 2.
    expect(screen.getByRole("button", { name: /^yearly/i })).toHaveTextContent(/2 months free/i);
  });

  // --- Plan listing ---

  it("shows all plans regardless of the selected cycle", async () => {
    renderPage();
    expect(await screen.findByText("Starter")).toBeInTheDocument();
    expect(screen.getByText("Premium")).toBeInTheDocument();
  });

  it("a tier with no price at the current cycle stays visible but disabled", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Starter");

    await user.click(screen.getByRole("button", { name: /^yearly/i }));

    // Starter has no Yearly price — still rendered, not silently dropped.
    expect(await screen.findByText("Starter")).toBeInTheDocument();
    expect(screen.getByText(/not available on this billing cycle yet/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /starter/i })).toBeDisabled();
  });

  it("shows Billed monthly label on monthly plan cards", async () => {
    renderPage();
    await screen.findByText("Starter");
    expect(screen.getAllByText("Billed monthly").length).toBeGreaterThan(0);
  });

  it("shows Billed yearly label on yearly-priced plan cards after switching cycle", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /^monthly/i });

    await user.click(screen.getByRole("button", { name: /^yearly/i }));
    await screen.findByText("Premium");

    expect(screen.getByText("Billed yearly")).toBeInTheDocument();
  });

  it("shows the per-month breakdown on yearly plan cards", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /^monthly/i });

    await user.click(screen.getByRole("button", { name: /^yearly/i }));
    await screen.findByText("Premium");

    // €490 / 12 ≈ €40.83 shown in the plan card (not the toggle badge). The platform bills
    // in EUR (MrrRules.PlatformCurrency) — this used to read $40.83 before the plan's own
    // .currency field existed and SubscribePage's formatter was hardcoded to USD (found
    // 2026-09-27 via the public Pricing page showing € while this page showed $).
    expect(screen.getByText(/€40\.83\/mo/i)).toBeInTheDocument();
    expect(screen.getByText(/2 months free/i, { selector: "p" })).toBeInTheDocument();
  });

  it("monthly plan cards show no per-month breakdown line", async () => {
    renderPage();
    await screen.findByText("Starter");
    // No "save X%"  inside a <p> (only the toggle badge which is inside a <span> in a <button>)
    expect(screen.queryByText(/save \d+%/i, { selector: "p" })).not.toBeInTheDocument();
  });

  it("switching billing cycle resets the plan selection", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /^monthly/i });

    await user.click(screen.getByRole("button", { name: /premium/i }));
    expect(screen.getByText("Selected")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /^yearly/i }));
    await screen.findByText("Premium");

    expect(screen.queryByText("Selected")).not.toBeInTheDocument();
    expect(screen.getByRole("button", { name: /continue to secure payment/i })).toBeDisabled();
  });

  // --- Plan selection ---

  it("submit button is disabled before any plan is selected", async () => {
    renderPage();
    const button = await screen.findByRole("button", { name: /continue to secure payment/i });
    expect(button).toBeDisabled();
  });

  it("submit button is enabled after a plan is selected", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Starter");

    await user.click(screen.getByRole("button", { name: /starter/i }));

    expect(screen.getByRole("button", { name: /continue to secure payment/i })).not.toBeDisabled();
  });

  it("shows the Selected indicator on the chosen plan card", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Starter");

    await user.click(screen.getByRole("button", { name: /starter/i }));

    expect(screen.getByText("Selected")).toBeInTheDocument();
  });

  // --- Header & context text ---

  it("renders the Choose a Plan header for non-active subscriptions", async () => {
    renderPage();
    expect(await screen.findByText("Choose a Plan")).toBeInTheDocument();
  });

  it("shows contextual description for non-active users", async () => {
    renderPage();
    expect(await screen.findByText(/select a plan to unlock full access/i)).toBeInTheDocument();
  });

  it("back button navigates to /billing", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Starter");

    await user.click(screen.getByRole("button", { name: /billing/i }));

    expect(screen.getByTestId("billing-page")).toBeInTheDocument();
  });

  // --- Cash-billed active user ---

  it("renders the Set up card billing header for cash-billed active users", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_CASH),
      ),
    );
    renderPage();
    expect(await screen.findByText("Set up card billing")).toBeInTheDocument();
  });

  it("offers the POK card checkout to cash-billed active users", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_CASH),
      ),
    );
    renderPage();
    await screen.findByText("Set up card billing");
    expect(screen.getByRole("button", { name: /continue to secure payment/i })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /switch plan/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /continue to checkout/i })).not.toBeInTheDocument();
  });

  it("shows the cash switch contextual description for cash-billed active users", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_CASH),
      ),
    );
    renderPage();
    expect(await screen.findByText(/switch from cash to automatic card billing/i)).toBeInTheDocument();
  });

  // --- Cash info section ---

  it("shows the cash payment info section when not Active", async () => {
    renderPage();
    await screen.findByText("Starter");
    expect(screen.getByText(/prefer to pay cash/i)).toBeInTheDocument();
  });

  it("hides the cash payment info section when Active", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_CASH),
      ),
    );
    renderPage();
    await screen.findByText("Set up card billing");
    expect(screen.queryByText(/prefer to pay cash/i)).not.toBeInTheDocument();
  });

  // --- Free plan ---

  it("shows the Free price label on the Free plan card", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, FREE_PLAN]),
      ),
    );
    renderPage();
    await screen.findByText("Starter");
    expect(screen.getAllByText("Free")).toHaveLength(2); // plan name + price label
  });

  it("shows 'Activate Free plan' button when the Free plan is selected", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, FREE_PLAN]),
      ),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /^free/i });

    await user.click(screen.getByRole("button", { name: /^free/i }));

    expect(await screen.findByRole("button", { name: /activate free plan/i })).toBeInTheDocument();
  });

  it("calls the direct subscribe endpoint (not checkout) for the Free plan and navigates to /billing", async () => {
    const subscribeSpy = vi.fn();
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, FREE_PLAN]),
      ),
      http.post(
        "http://localhost/api/v1/billing/subscription",
        async ({ request }) => {
          const body = await request.json();
          subscribeSpy(body);
          return HttpResponse.json({ ...SUB_ACTIVE_FREE });
        },
      ),
    );

    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /^free/i });

    await user.click(screen.getByRole("button", { name: /^free/i }));
    await user.click(screen.getByRole("button", { name: /activate free plan/i }));

    await waitFor(() =>
      expect(subscribeSpy).toHaveBeenCalledWith({ planId: "plan-free", billingInterval: "Monthly" }),
    );
    await screen.findByTestId("billing-page");
  });

  it("shows the server error message when Free plan activation fails", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, FREE_PLAN]),
      ),
      http.post(
        "http://localhost/api/v1/billing/subscription",
        () => HttpResponse.json({ message: "Free plan unavailable." }, { status: 400 }),
      ),
    );

    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /^free/i });

    await user.click(screen.getByRole("button", { name: /^free/i }));
    await user.click(screen.getByRole("button", { name: /activate free plan/i }));

    expect(await screen.findByText("Free plan unavailable.")).toBeInTheDocument();
  });

  it("shows 'Upgrade from Free' header when the studio is on an active Free plan", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, FREE_PLAN]),
      ),
      http.get("http://localhost/api/v1/billing/subscription", () =>
        HttpResponse.json(SUB_ACTIVE_FREE),
      ),
    );
    renderPage();
    expect(await screen.findByText("Upgrade from Free")).toBeInTheDocument();
  });

  // --- A cycle with no POK plan (D4) & Free-in-Yearly-view (D5) ---

  it("a paid tier with no POK plan for the Yearly cycle renders disabled with the unavailable text", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, PLAN_GROWTH_NO_YEARLY_POK_PLAN]),
      ),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByText("Growth");

    await user.click(screen.getByRole("button", { name: /^yearly/i }));
    await screen.findByText("Growth");

    expect(screen.getByRole("button", { name: /growth/i })).toBeDisabled();
    expect(screen.getAllByText(/not available on this billing cycle yet/i).length).toBeGreaterThan(0);
  });

  it("Free stays selectable and shows 'Free' when the toggle is on Yearly", async () => {
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, FREE_PLAN]),
      ),
    );
    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /^free/i });

    await user.click(screen.getByRole("button", { name: /^yearly/i }));
    await screen.findByRole("button", { name: /^free/i });

    expect(screen.getByRole("button", { name: /^free/i })).not.toBeDisabled();
    expect(screen.getAllByText("Free").length).toBeGreaterThan(0);
  });

  it("activating Free while the toggle is on Yearly still sends billingInterval: Monthly", async () => {
    const subscribeSpy = vi.fn();
    server.use(
      http.get("http://localhost/api/v1/billing/plans", () =>
        HttpResponse.json([...PLANS, FREE_PLAN]),
      ),
      http.post(
        "http://localhost/api/v1/billing/subscription",
        async ({ request }) => {
          const body = await request.json();
          subscribeSpy(body);
          return HttpResponse.json({ ...SUB_ACTIVE_FREE });
        },
      ),
    );

    const user = userEvent.setup();
    renderPage();
    await screen.findByRole("button", { name: /^free/i });

    await user.click(screen.getByRole("button", { name: /^yearly/i }));
    await screen.findByRole("button", { name: /^free/i });
    await user.click(screen.getByRole("button", { name: /^free/i }));
    await user.click(screen.getByRole("button", { name: /activate free plan/i }));

    await waitFor(() =>
      expect(subscribeSpy).toHaveBeenCalledWith({ planId: "plan-free", billingInterval: "Monthly" }),
    );
    await screen.findByTestId("billing-page");
  });

  // --- Billing:Provider = None (W9): staging and local have no paid checkout ---

  describe("where paid plans can't be bought (Billing:Provider = None)", () => {
    const SUB_NONE: SubscriptionResponse = { ...BASE_SUB, billingProvider: "None" };

    function useNoneMode(sub: SubscriptionResponse = SUB_NONE) {
      server.use(
        http.get("http://localhost/api/v1/billing/plans", () => HttpResponse.json([...PLANS, FREE_PLAN])),
        http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json(sub)),
      );
    }

    it("says so, lists the paid plans with their prices, and lets none of them be selected", async () => {
      useNoneMode();
      renderPage();

      const notice = await screen.findByTestId("paid-plans-unavailable");
      expect(notice).toHaveTextContent("Paid plans can't be bought in this environment.");
      const starter = await screen.findByRole("button", { name: /starter/i });
      expect(starter).toHaveTextContent("€29");
      expect(starter).toBeDisabled();
      expect(screen.getByRole("button", { name: /premium/i })).toBeDisabled();
      expect(screen.queryByText(/POK's secure page/i)).not.toBeInTheDocument();
    });

    it("still activates the Free plan", async () => {
      const subscribeSpy = vi.fn();
      useNoneMode();
      server.use(
        http.post("http://localhost/api/v1/billing/subscription", async ({ request }) => {
          subscribeSpy(await request.json());
          return HttpResponse.json({ ...SUB_ACTIVE_FREE, billingProvider: "None" });
        }),
      );
      const user = userEvent.setup();
      renderPage();

      const free = await screen.findByRole("button", { name: /^free/i });
      expect(free).not.toBeDisabled();
      expect(screen.getByTestId("paid-plans-unavailable")).toHaveTextContent(/the free plan can still be activated/i);
      await user.click(free);
      await user.click(screen.getByRole("button", { name: /activate free plan/i }));

      await waitFor(() =>
        expect(subscribeSpy).toHaveBeenCalledWith({ planId: "plan-free", billingInterval: "Monthly" }),
      );
      await screen.findByTestId("billing-page");
    });

    it("doesn't ask for an ALL or EUR currency first: nothing is paid by card here", async () => {
      useNoneMode({ ...SUB_NONE, pokCurrency: null });
      renderPage();

      await screen.findByTestId("paid-plans-unavailable");
      expect(await screen.findByRole("button", { name: /^free/i })).not.toBeDisabled();
      expect(screen.queryByText(/must be ALL or EUR/i)).not.toBeInTheDocument();
    });

    it("an Active studio isn't told it can activate Free (the server would refuse it)", async () => {
      useNoneMode({ ...SUB_ACTIVE_CASH, billingProvider: "None" });
      renderPage();

      const notice = await screen.findByTestId("paid-plans-unavailable");
      expect(notice).toHaveTextContent("Paid plans can't be bought in this environment.");
      expect(notice).not.toHaveTextContent(/free plan can still/i);
    });
  });

  // --- Retired plans (D1) ---

  it("a retired plan simply absent from the API response never appears", async () => {
    // The backend already excludes retired plans (no active price) from the owner-facing
    // response (GetPlansQuery.IncludeRetired=false) — the page needs no special handling,
    // it just never receives Pro in the list.
    renderPage();
    await screen.findByText("Starter");
    expect(screen.queryByText("Pro")).not.toBeInTheDocument();
  });
});
