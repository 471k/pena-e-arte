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
  cancelAtPeriodEnd: false,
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
  // RUN17: complete business details for the tax invoice, so a paid plan can be paid.
  http.get("http://localhost/api/v1/billing/details", () => HttpResponse.json({ isComplete: true, billingName: "Ink Test", addressLine: "Rruga Test 1", city: "Tirana", countryCode: "AL", idKind: "Nipt", nipt: "X00000000T", personalNumberLast3: null, updatedAt: null, prefill: null })),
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

  // S4-auto. The server says the mode in the quote (savedCardCharge); without it every test above is today's dialog.
  describe("on the saved card (the quote says savedCardCharge)", () => {
    const SAVED_CARD_QUOTE: PokPlanChangeQuoteResponse = { ...UPGRADE_QUOTE, savedCardCharge: true };

    function answerChange(body: Record<string, unknown>, status = 200) {
      server.use(http.post(`${API}/billing/subscription/pok-change`, async ({ request }) => {
        changeBody = (await request.json()) as ChangePokPlanRequest;
        return HttpResponse.json(body, { status });
      }));
    }

    it("says the saved card is charged now, with the amount, and names the button after the charge", async () => {
      quote = SAVED_CARD_QUOTE;
      const { dialog } = await openChangeAndPick(/Studio/);

      const summary = await within(dialog).findByTestId("pok-change-summary");
      expect(summary).toHaveTextContent(/Studio \(monthly\) starts now/);
      expect(summary).toHaveTextContent(/we charge .*4,?500.* to the card saved for your current plan/);
      expect(summary).toHaveTextContent(/No payment page opens/);
      expect(summary).toHaveTextContent(/10 unused days of your current 30-day period by bank transfer within 14 days/);
      expect(within(dialog).getByRole("button", { name: /Charge .*4,?500.* to your saved card/ })).toBeInTheDocument();
      expect(within(dialog).queryByRole("button", { name: /on POK/ })).not.toBeInTheDocument();
    });

    it("a charged card changes the plan with no redirect, says so, and re-reads the subscription", async () => {
      quote = SAVED_CARD_QUOTE;
      answerChange({ kind: "Upgrade", confirmUrl: null, subscription: { ...POK_ACTIVE, planId: "plan-studio" }, savedCard: "charged" });
      const { user, dialog } = await openChangeAndPick(/Studio/);
      await within(dialog).findByTestId("pok-change-summary");
      subscription = { ...POK_ACTIVE, planId: "plan-studio" };

      await user.click(within(dialog).getByRole("button", { name: /to your saved card/ }));

      await waitFor(() => expect(toast.success).toHaveBeenCalledWith(
        expect.stringMatching(/Your plan is now Studio\. We charged .*4,?500.* to your saved card\./)));
      expect(window.location.href).toBe("");
      expect(changeBody).toEqual({
        planId: "plan-studio", billingInterval: "Monthly", kind: "Upgrade", newPrice: 4500, refundAmount: 666,
        refundChargeId: "chg-row-1", effectiveAt: "2026-12-06T12:00:00Z", savedCardCharge: true,
      });
      await waitFor(() => expect(screen.queryByRole("dialog")).not.toBeInTheDocument());
      // The page now shows the new plan: the subscription was read again.
      await user.click(await screen.findByRole("button", { name: "Change plan" }));
      const reopened = await screen.findByRole("dialog");
      expect(within(reopened).getByText(/You're on Studio \(monthly\)/)).toBeInTheDocument();
    });

    it("a card that was not charged opens no page: it says nothing changed and offers POK's page as a button", async () => {
      quote = SAVED_CARD_QUOTE;
      answerChange({ kind: "Upgrade", confirmUrl: "https://pok.example.test/confirm/fallback", subscription: null, savedCard: "failed" });
      const { user, dialog } = await openChangeAndPick(/Studio/);
      await within(dialog).findByTestId("pok-change-summary");

      await user.click(within(dialog).getByRole("button", { name: /to your saved card/ }));

      const alert = await within(dialog).findByTestId("pok-change-saved-card-failed");
      expect(alert).toHaveTextContent(/Your saved card was not charged and your plan has not changed/);
      expect(window.location.href).toBe("");
      expect(within(dialog).queryByRole("button", { name: /to your saved card/ })).not.toBeInTheDocument();
      expect(toast.success).not.toHaveBeenCalled();

      await user.click(within(dialog).getByRole("button", { name: /Pay .*4,?500.* on POK/ }));
      expect(window.location.href).toBe("https://pok.example.test/confirm/fallback");
    });

    it("picking another plan after a failed card clears the offer of POK's page", async () => {
      quote = SAVED_CARD_QUOTE;
      answerChange({ kind: "Upgrade", confirmUrl: "https://pok.example.test/confirm/fallback", subscription: null, savedCard: "failed" });
      const { user, dialog } = await openChangeAndPick(/Studio/);
      await within(dialog).findByTestId("pok-change-summary");
      await user.click(within(dialog).getByRole("button", { name: /to your saved card/ }));
      await within(dialog).findByTestId("pok-change-saved-card-failed");

      await user.click(within(dialog).getByRole("radio", { name: "Yearly" }));

      expect(within(dialog).queryByTestId("pok-change-saved-card-failed")).not.toBeInTheDocument();
      expect(within(dialog).queryByRole("button", { name: /on POK/ })).not.toBeInTheDocument();
    });

    it("a 503 after the charge was asked for never claims that nothing changed", async () => {
      quote = SAVED_CARD_QUOTE;
      answerChange({ message: "We couldn't confirm the payment with POK. Check the Billing page in a few minutes before you try again." }, 503);
      const { user, dialog } = await openChangeAndPick(/Studio/);
      await within(dialog).findByTestId("pok-change-summary");

      await user.click(within(dialog).getByRole("button", { name: /to your saved card/ }));

      await waitFor(() => expect(toast.error).toHaveBeenCalledWith(expect.stringMatching(/couldn't confirm the payment with POK/)));
      expect(toast.error).not.toHaveBeenCalledWith(expect.stringMatching(/Nothing was changed/));
      expect(window.location.href).toBe("");
    });

    it("a downgrade quote without the flag is scheduled as before and never asks for the saved card", async () => {
      subscription = { ...POK_ACTIVE, planId: "plan-studio" };
      quote = {
        ...UPGRADE_QUOTE, kind: "Downgrade", planId: "plan-solo", planName: "Solo", newPrice: 2000, savedCardCharge: false,
        effectiveAt: "2027-01-03T11:00:00Z", refundAmount: 0, refundRule: null, refundChargeId: null, unusedDays: null, daysInPeriod: null,
      };
      const { user, dialog } = await openChangeAndPick(/Solo/);
      await within(dialog).findByTestId("pok-change-summary");

      await user.click(within(dialog).getByRole("button", { name: "Schedule the change" }));

      await waitFor(() => expect(changeBody?.kind).toBe("Downgrade"));
      expect(changeBody).not.toHaveProperty("savedCardCharge");
    });
  });

  it("with savedCardCharge false in the quote the dialog and the request are the ones from before", async () => {
    quote = { ...UPGRADE_QUOTE, savedCardCharge: false };
    const { user, dialog } = await openChangeAndPick(/Studio/);

    const summary = await within(dialog).findByTestId("pok-change-summary");
    expect(summary).toHaveTextContent(/Studio \(monthly\) starts as soon as you pay/);
    expect(within(dialog).queryByRole("button", { name: /to your saved card/ })).not.toBeInTheDocument();
    await user.click(within(dialog).getByRole("button", { name: /Pay .*4,?500.* on POK/ }));

    await waitFor(() => expect(window.location.href).toBe("https://pok.example.test/confirm/up"));
    expect(changeBody).toEqual({
      planId: "plan-studio", billingInterval: "Monthly", kind: "Upgrade", newPrice: 4500, refundAmount: 666,
      refundChargeId: "chg-row-1", effectiveAt: "2026-12-06T12:00:00Z",
    });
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

  describe("S4-auto: the saved card at the period end, and S5b: the step-up", () => {
    const DOWNGRADE_QUOTE: PokPlanChangeQuoteResponse = {
      ...UPGRADE_QUOTE, kind: "Downgrade", planId: "plan-solo", planName: "Solo", newPrice: 2000, savedCardCharge: true,
      effectiveAt: "2027-01-03T11:00:00Z", refundAmount: 0, refundRule: null, refundChargeId: null, unusedDays: null, daysInPeriod: null,
    };
    const SCHEDULED: SubscriptionResponse = {
      ...POK_ACTIVE, planId: "plan-studio", cancelAtPeriodEnd: true, pendingPlanId: "plan-solo", pendingBillingInterval: "Monthly",
      pokScheduledChargeKind: "downgrade", pokScheduledChargeAmount: 2000, pokScheduledChargeCurrency: "ALL",
      pokScheduledChargeAt: "2027-01-03T11:00:00Z", pokScheduledChargeStoppable: true,
    };

    it("a downgrade quote with the flag says the saved card pays at the period end and the request asks for it", async () => {
      subscription = { ...POK_ACTIVE, planId: "plan-studio" };
      quote = DOWNGRADE_QUOTE;
      const { user, dialog } = await openChangeAndPick(/Solo/);

      const summary = await within(dialog).findByTestId("pok-change-summary");
      expect(summary).toHaveTextContent(/That day we charge .*2,?000.* to the card saved for your current plan/);
      expect(summary).toHaveTextContent(/stop this automatic charge on the Billing page/);
      await user.click(within(dialog).getByRole("button", { name: "Schedule the change" }));

      await waitFor(() => expect(changeBody?.savedCardCharge).toBe(true));
      expect(changeBody?.kind).toBe("Downgrade");
      await waitFor(() => expect(toast.success).toHaveBeenCalledWith(expect.stringMatching(/We charge .* to your saved card that day/)));
      expect(window.location.href).toBe("");
    });

    it("a scheduled saved-card charge shows the amount and the day, and the owner can stop it", async () => {
      subscription = SCHEDULED;
      let stopped = 0;
      server.use(http.post(`${API}/billing/subscription/pok-change/automatic-charge/stop`, () => {
        stopped += 1;
        subscription = { ...SCHEDULED, pokScheduledChargeKind: null, pokScheduledChargeAmount: null, pokScheduledChargeCurrency: null,
          pokScheduledChargeAt: null, pokScheduledChargeStoppable: false };
        return new HttpResponse(null, { status: 204 });
      }));
      const user = userEvent.setup();
      renderPage();

      const charge = await screen.findByTestId("pok-scheduled-charge");
      expect(charge).toHaveTextContent(/That day we charge .*2,?000.* to your saved card, and Solo starts/);
      await user.click(screen.getByRole("button", { name: "Stop the automatic charge" }));

      await waitFor(() => expect(stopped).toBe(1));
      await waitFor(() => expect(toast.success).toHaveBeenCalledWith(expect.stringMatching(/automatic charge is stopped/)));
      await waitFor(() => expect(screen.queryByTestId("pok-scheduled-charge")).not.toBeInTheDocument());
      expect(screen.getByTestId("pok-change-scheduled")).toHaveTextContent(/until you confirm the new plan with your card/);
    });

    it("a stop the server refuses shows its message", async () => {
      subscription = SCHEDULED;
      server.use(http.post(`${API}/billing/subscription/pok-change/automatic-charge/stop`, () =>
        HttpResponse.json({ detail: "The charge has already started, so it can't be stopped." }, { status: 409 })));
      const user = userEvent.setup();
      renderPage();

      await user.click(await screen.findByRole("button", { name: "Stop the automatic charge" }));

      await waitFor(() => expect(toast.error).toHaveBeenCalled());
    });

    it("a charge that has started has no stop button", async () => {
      subscription = { ...SCHEDULED, pokScheduledChargeStoppable: false };
      renderPage();

      await screen.findByTestId("pok-scheduled-charge");
      expect(screen.queryByRole("button", { name: "Stop the automatic charge" })).not.toBeInTheDocument();
    });

    it("after the period end, while the saved card is being charged, Confirm with your card is not offered", async () => {
      subscription = {
        ...POK_ACTIVE, planId: "plan-free", pokBilled: false, pokSubscriptionState: "pending",
        pendingPlanId: "plan-solo", pendingBillingInterval: "Monthly",
        pokScheduledChargeKind: "downgrade", pokScheduledChargeAmount: 2000, pokScheduledChargeCurrency: "ALL",
        pokScheduledChargeAt: "2027-01-03T11:00:00Z", pokScheduledChargeStoppable: false,
      };
      renderPage();

      const card = await screen.findByTestId("pok-plan-ready");
      expect(within(card).getByTestId("pok-period-end-charging")).toHaveTextContent(/charging your saved card/);
      expect(within(card).queryByRole("button", { name: /Confirm with your card/ })).not.toBeInTheDocument();
    });

    // #596 (a)/(b): past the period end the studio keeps its plan while the card is charged or tried again.
    const KEPT: SubscriptionResponse = {
      ...POK_ACTIVE, planId: "plan-studio", pokBilled: false, pokSubscriptionState: null,
      pendingPlanId: "plan-solo", pendingBillingInterval: "Monthly",
    };

    it("while the kept plan's charge runs, Billing says the plan is kept and offers no checkout", async () => {
      subscription = { ...KEPT, pokChargeHold: "charging", pokPlanKeptUntil: "2027-01-04T11:00:00Z" };
      renderPage();

      const card = await screen.findByTestId("pok-charge-hold");
      expect(card).toHaveTextContent(/We are charging your saved card for Solo/);
      expect(card).toHaveTextContent(/You keep your current plan meanwhile/);
      expect(within(card).queryByRole("button", { name: /Confirm with your card/ })).not.toBeInTheDocument();
      expect(screen.queryByTestId("pok-plan-ready")).not.toBeInTheDocument();
      expect(screen.queryByText("Scheduled plan change")).not.toBeInTheDocument();
    });

    it("during the retries Billing shows the deadline and the next try, and the owner can confirm with a card", async () => {
      subscription = {
        ...KEPT, pokChargeHold: "retrying", pokPlanKeptUntil: "2027-01-10T11:00:00Z", pokChargeNextTryAt: "2027-01-06T11:00:00Z",
      };
      const user = userEvent.setup();
      renderPage();

      const card = await screen.findByTestId("pok-charge-hold");
      expect(card).toHaveTextContent(/Confirm your Solo plan with your card/);
      const text = within(card).getByTestId("pok-charge-retrying");
      expect(text).toHaveTextContent(/You keep your current plan until/);
      expect(text).toHaveTextContent(/We try your card again on/);
      expect(text).toHaveTextContent(/moves to the Free plan/);
      await user.click(within(card).getByRole("button", { name: /Confirm with your card/ }));

      await waitFor(() => expect(window.location.href).toBe("https://pok.example.test/confirm/ready"));
      expect(checkoutBody).toEqual({ planId: "plan-solo", billingInterval: "Monthly" });
    });

    it("on the last retry there is no next try to name", async () => {
      subscription = { ...KEPT, pokChargeHold: "retrying", pokPlanKeptUntil: "2027-01-10T11:00:00Z", pokChargeNextTryAt: null };
      renderPage();

      const text = await screen.findByTestId("pok-charge-retrying");
      expect(text).not.toHaveTextContent(/We try your card again/);
      expect(text).toHaveTextContent(/You keep your current plan until/);
    });

    it("after the launch offer the notice shows the standard price and the first renewal it applies to", async () => {
      subscription = {
        ...POK_ACTIVE, pokBilledAmount: 400, pokBilledCurrency: "ALL",
        launchOfferStepUpAmount: 2000, launchOfferStepUpCurrency: "ALL", launchOfferStepUpFrom: "2027-02-08T12:00:00Z",
      };
      renderPage();

      const banner = await screen.findByTestId("launch-offer-step-up");
      expect(banner).toHaveTextContent(/The launch offer has ended/);
      expect(banner).toHaveTextContent(/standard price of .*2,?000/);
      expect(banner).toHaveTextContent(/cancel your plan/);
    });

    it("a scheduled step-up without the saved card says the owner confirms the standard price with a card", async () => {
      subscription = {
        ...POK_ACTIVE, cancelAtPeriodEnd: true, pendingPlanId: "plan-solo", pendingBillingInterval: "Monthly",
        launchOfferStepUpAmount: 2000, launchOfferStepUpCurrency: "ALL", launchOfferStepUpFrom: "2027-02-08T12:00:00Z",
      };
      renderPage();

      const card = await screen.findByTestId("pok-change-scheduled");
      expect(card).toHaveTextContent(/Your plan moves to the standard price/);
      expect(card).toHaveTextContent(/confirm Solo at the standard price of .*2,?000.* with your card/);
      expect(screen.queryByTestId("launch-offer-step-up")).not.toBeInTheDocument();
      expect(screen.queryByRole("button", { name: "Stop the automatic charge" })).not.toBeInTheDocument();
    });

    it("a scheduled step-up on the saved card names the charge and can be stopped", async () => {
      subscription = {
        ...POK_ACTIVE, cancelAtPeriodEnd: true, pendingPlanId: "plan-solo", pendingBillingInterval: "Monthly",
        pokScheduledChargeKind: "step_up", pokScheduledChargeAmount: 2000, pokScheduledChargeCurrency: "ALL",
        pokScheduledChargeAt: "2027-01-03T11:00:00Z", pokScheduledChargeStoppable: true,
        launchOfferStepUpAmount: 2000, launchOfferStepUpCurrency: "ALL", launchOfferStepUpFrom: "2026-12-30T12:00:00Z",
      };
      renderPage();

      const charge = await screen.findByTestId("pok-scheduled-charge");
      expect(charge).toHaveTextContent(/we charge the standard price of .*2,?000.* to your saved card, and Solo continues/);
      expect(screen.getByRole("button", { name: "Stop the automatic charge" })).toBeInTheDocument();
    });
  });
});
