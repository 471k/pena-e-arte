import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import { toast } from "sonner";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { billingApi } from "@/features/billing/billingApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { BillingPage } from "@/features/billing/components/BillingPage";
import type {
  SubscriptionResponse, OwnerPlanResponse, PokPlanChangeQuoteResponse, ChangePokPlanRequest,
} from "@/features/billing/billing.types";
import type { StudioResponse } from "@/features/studios/studiosApi";

// W1 S4c: changing a card plan paid through POK from Billing: the quote, an upgrade going to POK's page, a downgrade
// scheduled (no "Keep current plan": POK can't undo it), and the "confirm with your card" card once it came due.

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

const API = "http://localhost/api/v1";

function plan(id: string, name: string, monthly: number, yearly: number | null, free = false): OwnerPlanResponse {
  return {
    id, name, yearlyDiscountPercent: 17, currency: "EUR",
    yearlySavingAmount: null, yearlyMonthsFree: null, allowBrandingRemoval: false,
    maxArtists: 1, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: null, maxStorageGb: null, maxLocations: null,
    allowApiAccess: false, prioritySupport: false, allowMarketingCampaigns: false,
    prices: [{ id: `price-${id}`, interval: "Monthly", price: free ? 0 : monthly, isActive: true, isPurchasable: true }],
    pokPrices: free ? null : [
      { interval: "Monthly", amount: monthly, currency: "ALL" },
      ...(yearly === null ? [] : [{ interval: "Yearly" as const, amount: yearly, currency: "ALL" as const }]),
    ],
  };
}

const FREE = plan("plan-free", "Free", 0, null, true);
const SOLO = plan("plan-solo", "Solo", 2000, 20000);
const STUDIO_PLAN = plan("plan-studio", "Studio", 4500, 45000);

const STUDIO = {
  id: "stud-0001", name: "Ink Soul", slug: "ink-soul", city: "Tirana", timezone: "Europe/Tirane", isActive: true,
  currency: "ALL", currencyLocked: true, countryCode: "AL",
} as unknown as StudioResponse;

const POK_ACTIVE: SubscriptionResponse = {
  id: "sub-0001", studioId: "stud-0001", planId: "plan-solo", billingInterval: "Monthly",
  pendingPlanId: null, pendingBillingInterval: null, status: "Active", trialExpiresAt: null,
  currentPeriodEnd: "2027-01-03T11:00:00Z", gracePeriodEnd: "2026-12-10T00:00:00Z",
  stripeSubscriptionId: null, cancelAtPeriodEnd: false,
  billingProvider: "Pok", pokCurrency: "ALL", pokSubscriptionState: "active", pastDueSince: null, pokBilled: true,
};

const UPGRADE_QUOTE: PokPlanChangeQuoteResponse = {
  kind: "Upgrade", planId: "plan-studio", planName: "Studio", billingInterval: "Monthly", newPrice: 4500,
  currency: "ALL", isLaunchOffer: false, effectiveAt: "2026-12-06T12:00:00Z", refundAmount: 666,
  refundRule: "UpgradeUnusedDays", refundChargeId: "chg-row-1", unusedDays: 10, daysInPeriod: 30, monthsUsed: null,
};

let subscription: SubscriptionResponse = POK_ACTIVE;
let quote: PokPlanChangeQuoteResponse = UPGRADE_QUOTE;
let changeBody: ChangePokPlanRequest | null = null;
let checkoutBody: unknown = null;
const quoteParams: string[] = [];

const server = setupServer(
  http.get(`${API}/billing/subscription`, () => HttpResponse.json(subscription)),
  http.get(`${API}/billing/plans`, () => HttpResponse.json([FREE, SOLO, STUDIO_PLAN])),
  http.get(`${API}/studios/me`, () => HttpResponse.json(STUDIO)),
  http.get(`${API}/billing/usage`, () => HttpResponse.json(null)),
  http.get(`${API}/billing/subscription/pok-change/quote`, ({ request }) => {
    quoteParams.push(new URL(request.url).search);
    return HttpResponse.json(quote);
  }),
  http.post(`${API}/billing/subscription/pok-change`, async ({ request }) => {
    changeBody = (await request.json()) as ChangePokPlanRequest;
    return HttpResponse.json(changeBody.kind === "Upgrade"
      ? { kind: "Upgrade", confirmUrl: "https://pok.example.test/confirm/up", subscription: null }
      : { kind: "Downgrade", confirmUrl: null, subscription: { ...POK_ACTIVE, cancelAtPeriodEnd: true, pendingPlanId: "plan-solo" } });
  }),
  http.post(`${API}/billing/subscription/pok-checkout`, async ({ request }) => {
    checkoutBody = await request.json();
    return HttpResponse.json({ confirmUrl: "https://pok.example.test/confirm/ready" });
  }),
);

Object.defineProperty(window, "location", { value: { href: "", assign: vi.fn() }, writable: true });

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  server.resetHandlers(); cleanup(); vi.clearAllMocks();
  subscription = POK_ACTIVE; quote = UPGRADE_QUOTE; changeBody = null; checkoutBody = null; quoteParams.length = 0;
  window.location.href = "";
});
afterAll(() => server.close());

function renderPage() {
  const auth: ReturnType<typeof authReducer> = {
    ...authReducer(undefined, { type: "@@test/init" }), token: "t", tenantId: "t1", role: "owner",
  };
  const store = configureStore({
    reducer: {
      auth: authReducer, ui: uiReducer,
      [billingApi.reducerPath]: billingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer,
    },
    middleware: (gd) => gd().concat(billingApi.middleware, studiosApi.middleware),
    preloadedState: { auth },
  });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/billing"]}>
        <Routes>
          <Route path="/billing" element={<BillingPage />} />
          <Route path="/billing/subscribe" element={<div data-testid="subscribe-page" />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

async function openChangeAndPick(planName: RegExp, yearly = false) {
  const user = userEvent.setup();
  renderPage();
  await user.click(await screen.findByRole("button", { name: "Change plan" }));
  const dialog = await screen.findByRole("dialog");
  if (yearly) await user.click(within(dialog).getByRole("radio", { name: "Yearly" }));
  await user.click(within(dialog).getByRole("radio", { name: planName }));
  return { user, dialog };
}

describe("BillingPage: change a POK card plan (W1 S4c)", () => {
  it("lists the other card plans, not Free and not the current plan at the current interval", async () => {
    const user = userEvent.setup();
    renderPage();
    await user.click(await screen.findByRole("button", { name: "Change plan" }));
    const dialog = await screen.findByRole("dialog");

    expect(within(dialog).getByRole("radio", { name: /Studio/ })).toBeInTheDocument();
    expect(within(dialog).queryByRole("radio", { name: /Solo/ })).not.toBeInTheDocument();
    expect(within(dialog).queryByRole("radio", { name: /Free/ })).not.toBeInTheDocument();

    await user.click(within(dialog).getByRole("radio", { name: "Yearly" }));
    expect(within(dialog).getByRole("radio", { name: /Solo/ })).toBeInTheDocument();
  });

  it("an upgrade shows the full price and the unused-days refund, then goes to POK's page with the quote echoed", async () => {
    const { user, dialog } = await openChangeAndPick(/Studio/);

    const summary = await within(dialog).findByTestId("pok-change-summary");
    expect(summary).toHaveTextContent(/Studio \(monthly\) starts as soon as you pay/);
    expect(summary).toHaveTextContent(/666/);
    expect(summary).toHaveTextContent(/10 unused days of your current 30-day period by bank transfer within 14 days/);
    expect(quoteParams[0]).toContain("planId=plan-studio");
    expect(quoteParams[0]).toContain("billingInterval=Monthly");

    await user.click(within(dialog).getByRole("button", { name: /Pay .*4,?500.* on POK/ }));

    await waitFor(() => expect(window.location.href).toBe("https://pok.example.test/confirm/up"));
    expect(changeBody).toEqual({
      planId: "plan-studio", billingInterval: "Monthly", kind: "Upgrade", newPrice: 4500, refundAmount: 666,
      refundChargeId: "chg-row-1", effectiveAt: "2026-12-06T12:00:00Z",
    });
  });

  it("a downgrade is scheduled for the period end, says it can't be undone, and confirms with a toast", async () => {
    subscription = { ...POK_ACTIVE, planId: "plan-studio" };
    quote = {
      ...UPGRADE_QUOTE, kind: "Downgrade", planId: "plan-solo", planName: "Solo", newPrice: 2000,
      effectiveAt: "2027-01-03T11:00:00Z", refundAmount: 0, refundRule: null, refundChargeId: null, unusedDays: null, daysInPeriod: null,
    };
    const { user, dialog } = await openChangeAndPick(/Solo/);

    const summary = await within(dialog).findByTestId("pok-change-summary");
    expect(summary).toHaveTextContent(/Your plan changes to Solo \(monthly\) on/);
    expect(summary).toHaveTextContent(/can't be undone/);

    await user.click(within(dialog).getByRole("button", { name: "Schedule the change" }));

    await waitFor(() => expect(toast.success).toHaveBeenCalledWith(expect.stringMatching(/Your plan changes to Solo on/)));
    expect(changeBody?.kind).toBe("Downgrade");
    expect(window.location.href).toBe("");
  });

  it("a stale quote (409) shows the server's message and asks for a fresh quote", async () => {
    server.use(http.post(`${API}/billing/subscription/pok-change`, () =>
      HttpResponse.json({ message: "The price or refund changed. Check the new figures and confirm again." }, { status: 409 })));
    const { user, dialog } = await openChangeAndPick(/Studio/);
    await within(dialog).findByTestId("pok-change-summary");

    await user.click(within(dialog).getByRole("button", { name: /on POK/ }));

    await waitFor(() => expect(toast.error).toHaveBeenCalledWith(expect.stringMatching(/price or refund changed/)));
    await waitFor(() => expect(quoteParams.length).toBe(2));
    expect(window.location.href).toBe("");
  });

  it("POK not answering changes nothing and says so", async () => {
    server.use(http.post(`${API}/billing/subscription/pok-change`, () => HttpResponse.json({}, { status: 503 })));
    const { user, dialog } = await openChangeAndPick(/Studio/);
    await within(dialog).findByTestId("pok-change-summary");

    await user.click(within(dialog).getByRole("button", { name: /on POK/ }));

    await waitFor(() => expect(toast.error).toHaveBeenCalledWith(expect.stringMatching(/POK isn't answering. Nothing was changed/)));
  });

  it("a scheduled change shows its own card with no Keep current plan, and no Change plan or ending card", async () => {
    subscription = { ...POK_ACTIVE, planId: "plan-studio", cancelAtPeriodEnd: true, pendingPlanId: "plan-solo", pendingBillingInterval: "Monthly" };
    renderPage();

    const card = await screen.findByTestId("pok-change-scheduled");
    expect(card).toHaveTextContent(/Your plan changes to Solo on/);
    expect(card).toHaveTextContent(/can't be undone/);
    expect(screen.getByText(/Changes to Solo on/)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Keep current plan" })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Change plan" })).not.toBeInTheDocument();
    expect(screen.queryByTestId("pok-cancelling")).not.toBeInTheDocument();
  });

  it("once the change came due, the owner confirms the kept plan with a card on a new POK checkout", async () => {
    subscription = {
      ...POK_ACTIVE, planId: "plan-free", pokBilled: false, pokSubscriptionState: null,
      pendingPlanId: "plan-solo", pendingBillingInterval: "Yearly",
    };
    const user = userEvent.setup();
    renderPage();

    const card = await screen.findByTestId("pok-plan-ready");
    expect(card).toHaveTextContent(/Your Solo plan is ready/);
    expect(screen.queryByRole("button", { name: "Keep current plan" })).not.toBeInTheDocument();
    await user.click(within(card).getByRole("button", { name: /Confirm with your card/ }));

    await waitFor(() => expect(window.location.href).toBe("https://pok.example.test/confirm/ready"));
    expect(checkoutBody).toEqual({ planId: "plan-solo", billingInterval: "Yearly" });
  });
});
