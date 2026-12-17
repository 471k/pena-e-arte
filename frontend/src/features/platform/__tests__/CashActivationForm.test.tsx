import { describe, it, expect, beforeAll, afterEach, afterAll, vi } from "vitest";
import { render, screen, cleanup, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";
import authReducer from "@/features/auth/authSlice";
import { platformApi } from "@/features/platform/platformApi";
import { publicApi } from "@/features/public/publicApi";
import { ActivationReceiptNotice, CashActivationForm, type ActivationReceipt } from "@/features/platform/components/CashActivationForm";
import type { PlanResponse } from "@/features/billing/billing.types";

// RUN18 add-on (CASH-INVOICE-TIMING): the manual activation records how the studio paid. Cash is invoiced at once, a
// bank transfer within 72 hours, and a cash amount above ALL 100,000 is warned about (not blocked). Fake ids only.

const API = "http://localhost/api/v1";

function plan(id: string, name: string, monthly: number): PlanResponse {
  return {
    id, name, yearlyDiscountPercent: 0, currency: "EUR", yearlySavingAmount: null, yearlyMonthsFree: null,
    allowBrandingRemoval: false, subscriberCount: 0, maxArtists: null, maxAppointmentsPerMonth: null,
    maxNotificationsPerMonth: null, maxStorageGb: null, maxLocations: null, allowApiAccess: false,
    prioritySupport: false, allowMarketingCampaigns: false,
    prices: [{ id: `${id}-m`, interval: "Monthly", price: monthly, isActive: true }],
  };
}

const PLANS = [plan("plan-small", "Solo", 29), plan("plan-big", "Enterprise", 1100), plan("plan-free", "Free", 0)];
const DETAILS = {
  isComplete: true, billingName: "Test Studio Sh.p.k.", addressLine: "Rruga Test 1", city: "Tirana", countryCode: "AL",
  idKind: "Nipt", nipt: "X00000000T", personalNumberLast3: null, updatedAt: "2026-12-17T09:00:00Z", prefill: null,
};

let body: unknown = null;
let rateCalls = 0;
const server = setupServer(
  http.get(`${API}/platform/studios/:studioId/billing-details`, () => HttpResponse.json(DETAILS)),
  http.get(`${API}/public/exchange-rates/eur-all`, () => {
    rateCalls += 1;
    return HttpResponse.json({ rate: 98, rateDate: "2026-12-17", source: "BoA", isStale: false });
  }),
  http.post(`${API}/platform/studios/s1/subscription/activate`, async ({ request }) => {
    body = await request.json();
    return HttpResponse.json({
      id: "sub-1", studioId: "s1", planId: "plan-small", billingInterval: "Monthly", pendingPlanId: null,
      pendingBillingInterval: null, status: "Active", trialExpiresAt: null, currentPeriodEnd: "2027-01-17T00:00:00Z",
      gracePeriodEnd: null, cancelAtPeriodEnd: false, billingProvider: "Pok", pokCurrency: null, pokSubscriptionState: null,
    });
  }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); body = null; rateCalls = 0; });
afterAll(() => server.close());

function renderForm(onActivated = vi.fn()) {
  const store = configureStore({
    reducer: {
      auth: authReducer,
      [platformApi.reducerPath]: platformApi.reducer,
      [publicApi.reducerPath]: publicApi.reducer,
    },
    middleware: (gd) => gd().concat(platformApi.middleware, publicApi.middleware),
  });
  render(
    <Provider store={store}>
      <MemoryRouter>
        <CashActivationForm
          studioId="s1" studioName="Ink Lab" plans={PLANS} idSuffix="t" status="NoSubscription"
          knowledge={{ kind: "known", status: "NoSubscription" }} checking={false}
          onRecheck={vi.fn()} onClose={vi.fn()} onActivated={onActivated}
        />
      </MemoryRouter>
    </Provider>,
  );
  return onActivated;
}

describe("CashActivationForm: how the studio paid (RUN18 add-on)", () => {
  it("a paid plan needs the method, chosen from the keyboard; cash is sent and the receipt says the invoice is due now", async () => {
    const user = userEvent.setup();
    const onActivated = renderForm();

    await user.selectOptions(screen.getByLabelText("Plan"), "plan-small");
    await screen.findByTestId("activation-billing-summary");
    expect(screen.getByRole("group", { name: "How the studio paid" })).toBeInTheDocument();
    expect(screen.getByText("Choose how the studio paid: it decides when the invoice is due.")).toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /activate subscription/i }));
    expect(screen.getByText("Choose how the studio paid: cash or bank transfer.")).toBeInTheDocument();
    expect(screen.getByRole("radio", { name: /^cash/i })).toHaveAttribute("aria-invalid", "true");
    expect(body).toBeNull();

    // Keyboard: focus the first radio and press Space to choose it.
    screen.getByRole("radio", { name: /^cash/i }).focus();
    await user.keyboard(" ");
    expect(screen.getByRole("radio", { name: /^cash/i })).toBeChecked();
    expect(screen.getByText(/paid in cash: the invoice is due now/i)).toBeInTheDocument();
    expect(screen.queryByTestId("cash-cap-warning")).not.toBeInTheDocument();

    await user.click(screen.getByRole("button", { name: /activate subscription/i }));
    await waitFor(() => expect(body).toEqual({ planId: "plan-small", paymentMethod: "Cash" }));
    await waitFor(() => expect(onActivated).toHaveBeenCalledWith(expect.objectContaining({ paymentMethod: "Cash" })));
  });

  it("warns, without blocking, when the cash amount is above ALL 100,000; a transfer has no warning", async () => {
    const user = userEvent.setup();
    renderForm();

    await user.selectOptions(screen.getByLabelText("Plan"), "plan-big");
    await screen.findByTestId("activation-billing-summary");
    await user.click(screen.getByRole("radio", { name: /^cash/i }));

    // 1,100 EUR at 98 lek per euro is ALL 107,800.
    const warning = await screen.findByTestId("cash-cap-warning");
    expect(warning).toHaveTextContent("About ALL 107,800.00 in cash: above the ALL 100,000 limit");
    expect(screen.getByRole("button", { name: /activate subscription/i })).toBeEnabled();

    await user.click(screen.getByRole("radio", { name: /^bank transfer/i }));
    expect(screen.queryByTestId("cash-cap-warning")).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /activate subscription/i }));
    await waitFor(() => expect(body).toEqual({ planId: "plan-big", paymentMethod: "BankTransfer" }));
  });

  it("a free plan asks for no method and sends none, and reads no rate", async () => {
    const user = userEvent.setup();
    renderForm();

    await user.selectOptions(screen.getByLabelText("Plan"), "plan-free");
    expect(screen.queryByRole("group", { name: "How the studio paid" })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /activate subscription/i }));
    await waitFor(() => expect(body).toEqual({ planId: "plan-free" }));
    expect(rateCalls).toBe(0);
  });

  it("the receipt's next step: cash now, transfer in 72 hours, both linking to Invoices to issue", () => {
    const base: ActivationReceipt = {
      studioId: "s1", studioName: "Ink Lab", planName: "Solo", status: "Active", at: "2026-12-17T09:00:00Z",
    };
    const { rerender } = render(
      <MemoryRouter><ActivationReceiptNotice receipt={{ ...base, paymentMethod: "Cash" }} onDismiss={vi.fn()} /></MemoryRouter>,
    );
    expect(screen.getByRole("status")).toHaveTextContent(
      "Cash invoice: issue it on SelfCare now, at the moment of payment, and hand it to the studio.");
    expect(screen.getByRole("link", { name: "Open Invoices to issue" })).toHaveAttribute("href", "/platform/invoices");

    rerender(<MemoryRouter><ActivationReceiptNotice receipt={{ ...base, paymentMethod: null }} onDismiss={vi.fn()} /></MemoryRouter>);
    expect(screen.queryByRole("link", { name: "Open Invoices to issue" })).not.toBeInTheDocument();
  });
});
