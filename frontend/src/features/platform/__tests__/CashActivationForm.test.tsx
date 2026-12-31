import { useState } from "react";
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
import { NO_PLAN, knownPlan, type CurrentPlan } from "@/features/platform/components/subscriptionKnowledge";
import { manualPaymentPeriod } from "@/features/platform/manualPaymentPeriod";
import { formatUtc } from "@/features/platform/components/subscriptionConsequences";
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

const PLANS = [{ ...plan("plan-small", "Solo", 29), maxArtists: 1 }, plan("plan-big", "Enterprise", 1100), plan("plan-free", "Free", 0)];
const DETAILS = {
  isComplete: true, billingName: "Test Studio Sh.p.k.", addressLine: "Rruga Test 1", city: "Tirana", countryCode: "AL",
  idKind: "Nipt", nipt: "X00000000T", personalNumberLast3: null, updatedAt: "2026-12-17T09:00:00Z", prefill: null,
};

/** The studio's admin summary, as far as the form reads it. */
const withArtists = (artistCount: number) =>
  http.get(`${API}/platform/studios/s1/summary`, () => HttpResponse.json({
    ownerEmail: "owner@example.test", ownerDisplayName: "Owner", artistCount, clientCount: 0, appointmentCount: 0, recentRefunds: [],
  }));

let body: unknown = null;
let rateCalls = 0;
const server = setupServer(
  http.get(`${API}/platform/studios/:studioId/billing-details`, () => HttpResponse.json(DETAILS)),
  withArtists(1),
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

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); body = null; rateCalls = 0; });
afterAll(() => server.close());

/** The form with the studio on `plan`; `recheckTo` is what the page finds when the form asks it to look again. */
function renderForm(onActivated = vi.fn(), plan: CurrentPlan = NO_PLAN, recheckTo: CurrentPlan = plan) {
  const store = configureStore({
    reducer: {
      auth: authReducer,
      [platformApi.reducerPath]: platformApi.reducer,
      [publicApi.reducerPath]: publicApi.reducer,
    },
    middleware: (gd) => gd().concat(platformApi.middleware, publicApi.middleware),
  });
  function Page() {
    const [now, setNow] = useState(plan);
    return (
      <CashActivationForm
        studioId="s1" studioName="Ink Lab" plans={PLANS} idSuffix="t"
        knowledge={knownPlan(now)} checking={false}
        onRecheck={() => setNow(recheckTo)} onClose={vi.fn()} onActivated={onActivated}
      />
    );
  }
  render(<Provider store={store}><MemoryRouter><Page /></MemoryRouter></Provider>);
  return onActivated;
}

describe("CashActivationForm: a plan with room for fewer artists than the studio has", () => {
  const TOO_MANY = "Solo includes 1 artist and this studio has 2. They keep working, but the studio can't add another.";

  it("says so in \"What happens\", for that plan only, and doesn't stop the admin", async () => {
    server.use(withArtists(2));
    const user = userEvent.setup();
    renderForm();
    await user.selectOptions(screen.getByLabelText("Plan"), "plan-small");
    expect(await screen.findByText(TOO_MANY)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /activate subscription/i })).toBeEnabled();

    await user.selectOptions(screen.getByLabelText("Plan"), "plan-big"); // no limit
    expect(screen.queryByText(/can't add another/)).not.toBeInTheDocument();
  });

  it("says nothing when they fit, or when the count can't be read", async () => {
    const user = userEvent.setup();
    renderForm();
    await user.selectOptions(screen.getByLabelText("Plan"), "plan-small");
    await screen.findByTestId("activation-billing-summary");
    expect(screen.queryByText(/can't add another/)).not.toBeInTheDocument();
    cleanup();

    server.use(http.get(`${API}/platform/studios/s1/summary`, () => new HttpResponse(null, { status: 500 })));
    renderForm();
    await user.selectOptions(screen.getByLabelText("Plan"), "plan-small");
    await screen.findByTestId("activation-billing-summary");
    expect(screen.queryByText(/can't add another/)).not.toBeInTheDocument();
  });
});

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
    await waitFor(() => expect(body).toEqual({ planId: "plan-small", paymentMethod: "Cash", expectedPeriodEnd: null }));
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
    await waitFor(() => expect(body).toEqual({ planId: "plan-big", paymentMethod: "BankTransfer", expectedPeriodEnd: null }));
  });

  it("a free plan asks for no method and sends none, and reads no rate", async () => {
    const user = userEvent.setup();
    renderForm();

    await user.selectOptions(screen.getByLabelText("Plan"), "plan-free");
    expect(screen.queryByRole("group", { name: "How the studio paid" })).not.toBeInTheDocument();
    await user.click(screen.getByRole("button", { name: /activate subscription/i }));
    await waitFor(() => expect(body).toEqual({ planId: "plan-free", expectedPeriodEnd: null }));
    expect(rateCalls).toBe(0);
  });

  // ── CASH-PLANS: the next month of a plan paid in cash or by bank transfer ──

  const DAY = 24 * 60 * 60 * 1000;
  // Six digits after the second, as the server sends them: the form must not pass this through a Date.
  const iso = (daysFromNow: number) => new Date(Date.now() + daysFromNow * DAY).toISOString().replace("Z", "417Z");
  const cashPlan = (periodEnd: string): CurrentPlan =>
    ({ status: "Active", billedBy: "Cash", planId: "plan-small", planName: "Solo", periodEnd });
  const shown = (date: Date) => formatUtc(date);
  const monthAfter = (periodEnd: string) => {
    const month = manualPaymentPeriod(cashPlan(periodEnd), { id: "plan-small", isPaid: true }, new Date());
    return shown(month.end);
  };

  it("the next month: the plan is chosen already, the form says through when, and the period end goes back as it came", async () => {
    const user = userEvent.setup();
    const end = iso(6);
    server.use(http.post(`${API}/platform/studios/s1/subscription/activate`, async ({ request }) => {
      body = await request.json();
      return HttpResponse.json({ planId: "plan-small", status: "Active", currentPeriodEnd: "2031-04-12T09:30:00Z", renewal: true });
    }));
    const onActivated = renderForm(vi.fn(), cashPlan(end));

    expect(screen.getByRole("region", { name: "Record payment (cash or bank transfer)" })).toBeInTheDocument();
    expect(screen.getByLabelText("Plan")).toHaveValue("plan-small");
    expect(screen.getByText("Ink Lab stays on Solo, at €29 a month.")).toBeInTheDocument();
    expect(screen.getByText(`Paid through ${monthAfter(end)}, one month after ${shown(new Date(end))}.`)).toBeInTheDocument();
    expect(screen.queryByText(/full access straight away/i)).not.toBeInTheDocument();

    await screen.findByTestId("activation-billing-summary");
    await user.click(screen.getByRole("radio", { name: /^cash/i }));
    await user.click(screen.getByRole("button", { name: "Record payment" }));

    await waitFor(() => expect(body).toEqual({ planId: "plan-small", paymentMethod: "Cash", expectedPeriodEnd: end }));
    await waitFor(() => expect(onActivated).toHaveBeenCalledWith(expect.objectContaining({ renewedThrough: "2031-04-12T09:30:00Z" })));
  });

  it("more than a month late: the month starts with the payment, and the form says why", () => {
    renderForm(vi.fn(), cashPlan(iso(-40)));
    expect(screen.getByText(/one month from now: the month after .* is over already\.$/)).toBeInTheDocument();
  });

  it("another plan starts now, and the days left on the old one are named as lost", async () => {
    const user = userEvent.setup();
    const end = iso(6);
    renderForm(vi.fn(), cashPlan(end));
    await user.selectOptions(screen.getByLabelText("Plan"), "plan-big");

    expect(screen.getByText(`Starts now. The days left on Solo (until ${shown(new Date(end))}) are lost.`)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Activate subscription" })).toBeInTheDocument();
  });

  it("from Free nothing is lost and no plan is chosen; from a trial it says the trial ends", async () => {
    const user = userEvent.setup();
    renderForm(vi.fn(), { status: "Active", billedBy: null, planId: "plan-free", planName: "Free", periodEnd: "2076-01-01T00:00:00Z" });
    expect(screen.getByRole("region", { name: "Activate (cash or bank transfer)" })).toBeInTheDocument();
    expect(screen.getByLabelText("Plan")).toHaveValue("");
    await user.selectOptions(screen.getByLabelText("Plan"), "plan-small");
    expect(screen.queryByText(/are lost/)).not.toBeInTheDocument();
    cleanup();

    renderForm(vi.fn(), { status: "Trialing", billedBy: null, planId: null, planName: null, periodEnd: iso(6) });
    await user.selectOptions(screen.getByLabelText("Plan"), "plan-small");
    expect(screen.getByText("Its trial ends, and the studio has full access straight away.")).toBeInTheDocument();
  });

  async function failWith(message: string, plan: CurrentPlan, recheckTo: CurrentPlan) {
    const user = userEvent.setup();
    server.use(http.post(`${API}/platform/studios/s1/subscription/activate`, () => HttpResponse.json({ message }, { status: 409 })));
    renderForm(vi.fn(), plan, recheckTo);
    await screen.findByTestId("activation-billing-summary");
    await user.click(screen.getByRole("radio", { name: /^cash/i }));
    await user.click(screen.getByRole("button", { name: "Record payment" }));
    return screen.findByRole("alert");
  }

  it("after a failure it looks at the period end: moved on, the payment was recorded after all, and there is no second try", async () => {
    const alert = await failWith("Gateway timeout", cashPlan(iso(6)), cashPlan("2031-04-12T09:30:00Z"));
    expect(alert).toHaveTextContent("Recording failed: Gateway timeout");
    expect(alert).toHaveTextContent("The payment was recorded after all: paid through 12 Apr 2031, 09:30 UTC.");
    expect(screen.getByRole("button", { name: "Try again" })).toBeDisabled();
  });

  it("unchanged: nothing was recorded, so it can be tried again", async () => {
    const plan = cashPlan(iso(6));
    const alert = await failWith("Something went wrong", plan, plan);
    expect(alert).toHaveTextContent("Nothing was recorded, and your plan and note are kept. You can try again.");
    expect(screen.getByRole("button", { name: "Try again" })).toBeEnabled();
  });

  it("changed to something else: it says what the plan is now, and nothing can be recorded from this form", async () => {
    const alert = await failWith("This studio's plan changed while the form was open. Check it, then try again.", cashPlan(iso(6)),
      { status: "Active", billedBy: null, planId: "plan-free", planName: "Free", periodEnd: "2076-01-01T00:00:00Z" });
    expect(alert).toHaveTextContent("The studio's plan changed meanwhile: it's now Active on Free.");
    expect(alert).not.toHaveTextContent("recorded after all");
    expect(screen.getByRole("button", { name: "Try again" })).toBeDisabled();
  });

  it("a renewal's receipt names the day paid through", () => {
    render(
      <MemoryRouter>
        <ActivationReceiptNotice onDismiss={vi.fn()} receipt={{
          studioId: "s1", studioName: "Ink Lab", planName: "Solo", status: "Active", at: "2026-12-17T09:00:00Z",
          paymentMethod: "Cash", renewedThrough: "2031-04-12T09:30:00Z",
        }} />
      </MemoryRouter>,
    );
    expect(screen.getByRole("status")).toHaveTextContent("Payment recorded for Ink Lab: Solo is paid through 12 Apr 2031, 09:30 UTC.");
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
