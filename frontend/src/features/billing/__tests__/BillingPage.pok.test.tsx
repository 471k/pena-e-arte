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
import { readPokCardUpdateFlag, clearPokCardUpdateFlag } from "@/features/billing/pokCardUpdate";
import type { SubscriptionResponse, OwnerPlanResponse } from "@/features/billing/billing.types";
import type { StudioResponse } from "@/features/studios/studiosApi";

// W1 S3: the Billing page for a plan billed by card through POK: "Update card" (Active or past due), "Retry payment"
// (past due, after a confirmation that it uses one of POK's tries), the cancelling state, and none of the cash plan's actions.

vi.mock("sonner", () => ({ toast: { success: vi.fn(), error: vi.fn() } }));

const API = "http://localhost/api/v1";

const PLAN: OwnerPlanResponse = {
  id: "plan-solo", name: "Solo", yearlyDiscountPercent: 17, currency: "EUR",
  yearlySavingAmount: null, yearlyMonthsFree: null, allowBrandingRemoval: false,
  maxArtists: 1, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: null, maxStorageGb: null, maxLocations: null,
  allowApiAccess: false, prioritySupport: false, allowMarketingCampaigns: false,
  prices: [{ id: "price-solo-m", interval: "Monthly", price: 22, isActive: true, isPurchasable: true }],
  pokPrices: [{ interval: "Monthly", amount: 2000, currency: "ALL" }],
};

const STUDIO = {
  id: "stud-0001", name: "Ink Soul", slug: "ink-soul", city: "Tirana", latitude: 41.3, longitude: 19.8,
  showPlatformBranding: true, allowBrandingRemoval: false, allowApiAccess: false,
  trialExpiresAt: null, createdAt: "2026-01-01T00:00:00Z", isActive: true, slugLockedAt: null,
  phoneNumber: null, instagramHandle: null, nipt: null, isSolo: true, isPublished: true, timezone: "Europe/Tirane",
  addressLine1: null, addressLine2: null, postalCode: null, countryCode: "AL", currency: "ALL", currencyLocked: true,
} as unknown as StudioResponse;

const POK_ACTIVE: SubscriptionResponse = {
  id: "sub-0001", studioId: "stud-0001", planId: "plan-solo", billingInterval: "Monthly",
  pendingPlanId: null, pendingBillingInterval: null, status: "Active", trialExpiresAt: null,
  currentPeriodEnd: "2027-01-03T11:00:00Z", gracePeriodEnd: "2026-12-10T00:00:00Z",
  cancelAtPeriodEnd: false,
  billingProvider: "Pok", pokCurrency: "ALL", pokSubscriptionState: "active", pastDueSince: null, pokBilled: true,
};
const POK_PAST_DUE: SubscriptionResponse = {
  ...POK_ACTIVE, status: "PastDue", pokSubscriptionState: "past_due", pastDueSince: "2026-12-02T09:00:00Z",
};

let subscription: SubscriptionResponse = POK_ACTIVE;
const server = setupServer(
  // RUN17: complete business details for the tax invoice, so a paid plan can be paid.
  http.get("http://localhost/api/v1/billing/details", () => HttpResponse.json({ isComplete: true, billingName: "Ink Test", addressLine: "Rruga Test 1", city: "Tirana", countryCode: "AL", idKind: "Nipt", nipt: "X00000000T", personalNumberLast3: null, updatedAt: null, prefill: null })),
  http.get(`${API}/billing/subscription`, () => HttpResponse.json(subscription)),
  http.get(`${API}/billing/plans`, () => HttpResponse.json([PLAN])),
  http.get(`${API}/studios/me`, () => HttpResponse.json(STUDIO)),
  http.get(`${API}/billing/usage`, () => HttpResponse.json(null)),
);

Object.defineProperty(window, "location", { value: { href: "", assign: vi.fn() }, writable: true });

// "Update card" opens a blank tab inside the click, then points it at POK's page. A fake tab records where it went.
interface FakeTab { opener: unknown; location: { href: string }; close: ReturnType<typeof vi.fn> }
function fakeTab(): FakeTab { return { opener: window, location: { href: "" }, close: vi.fn() }; }
const openSpy = vi.spyOn(window, "open");

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  server.resetHandlers(); cleanup(); vi.clearAllMocks();
  subscription = POK_ACTIVE; window.location.href = ""; clearPokCardUpdateFlag();
});
afterAll(() => server.close());

function renderPage() {
  const store = configureStore({
    reducer: {
      auth: authReducer, ui: uiReducer,
      [billingApi.reducerPath]: billingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer,
    },
    middleware: (gd) => gd().concat(billingApi.middleware, studiosApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u3", email: "owner@ink.test" }, token: "t", tenantId: "t1", role: "owner", pendingReferralCode: null, impersonation: null } as any,
    },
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

describe("BillingPage, plan billed by card through POK (W1 S3)", () => {
  it("offers Update card and none of the cash actions", async () => {
    renderPage();

    expect(await screen.findByRole("button", { name: /update card/i })).toBeEnabled();
    expect(screen.getByText(/paid by card/i)).toBeInTheDocument();
    expect(screen.getByText(/renews on/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /cancel plan/i })).toBeEnabled(); // W1 S4a: cancelled in the app now
    expect(screen.getByRole("button", { name: /change plan/i })).toBeEnabled(); // W1 S4c: changed in the app now
    for (const name of [/manage billing/i, /retry payment/i, /switch to card billing/i, /upgrade|subscribe|reactivate/i]) {
      expect(screen.queryByRole("button", { name })).not.toBeInTheDocument();
    }
    expect(screen.queryByText(/cash-billed subscription/i)).not.toBeInTheDocument();
  });

  it("Update card opens POK's card page in a new tab and keeps Billing here", async () => {
    let posted = false;
    server.use(http.post(`${API}/billing/subscription/pok-card`, () => {
      posted = true;
      return HttpResponse.json({ confirmUrl: "https://pay-staging.pokpay.io/card/abc" });
    }));
    const tab = fakeTab();
    openSpy.mockReturnValue(tab as unknown as Window);
    renderPage();

    await userEvent.click(await screen.findByRole("button", { name: /update card/i }));

    await waitFor(() => expect(tab.location.href).toBe("https://pay-staging.pokpay.io/card/abc"));
    expect(openSpy).toHaveBeenCalledWith("", "_blank");
    expect(tab.opener).toBeNull();
    expect(posted).toBe(true);
    expect(window.location.href).toBe("");
    expect(await screen.findByRole("status")).toHaveTextContent(/opened in a new tab/i);
  });

  it("coming back to the tab re-reads the plan, so a saved card shows without a reload", async () => {
    server.use(http.post(`${API}/billing/subscription/pok-card`, () =>
      HttpResponse.json({ confirmUrl: "https://pay-staging.pokpay.io/card/abc" })));
    let reads = 0;
    server.use(http.get(`${API}/billing/subscription`, () => { reads++; return HttpResponse.json(subscription); }));
    openSpy.mockReturnValue(fakeTab() as unknown as Window);
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: /update card/i }));
    await screen.findByRole("status");
    const before = reads;

    window.dispatchEvent(new Event("focus"));

    await waitFor(() => expect(reads).toBeGreaterThan(before));
  });

  it("with new tabs blocked, this tab goes to POK's card page and marks the return as a card change", async () => {
    server.use(http.post(`${API}/billing/subscription/pok-card`, () =>
      HttpResponse.json({ confirmUrl: "https://pay-staging.pokpay.io/card/abc" })));
    openSpy.mockReturnValue(null);
    renderPage();

    await userEvent.click(await screen.findByRole("button", { name: /update card/i }));

    await waitFor(() => expect(window.location.href).toBe("https://pay-staging.pokpay.io/card/abc"));
    expect(readPokCardUpdateFlag()).toBe(true);
  });

  it("a refused card change shows the server's reason, closes the blank tab and stays on the page", async () => {
    server.use(http.post(`${API}/billing/subscription/pok-card`, () =>
      HttpResponse.json({ message: "Your plan isn't paid by card through POK." }, { status: 409 })));
    const tab = fakeTab();
    openSpy.mockReturnValue(tab as unknown as Window);
    renderPage();

    await userEvent.click(await screen.findByRole("button", { name: /update card/i }));

    await waitFor(() => expect(toast.error).toHaveBeenCalledWith("Your plan isn't paid by card through POK."));
    expect(tab.close).toHaveBeenCalled();
    expect(window.location.href).toBe("");
    expect(readPokCardUpdateFlag()).toBe(false);
  });

  it("shows what the studio is billed (a launch-offer price), not the plan's list price (W1 S5a)", async () => {
    subscription = { ...POK_ACTIVE, pokBilledAmount: 400, pokBilledCurrency: "ALL" };
    renderPage();

    await screen.findByRole("button", { name: /update card/i });
    expect(screen.getByText(/ALL\s?400|400\s?ALL|Lek\s?400/)).toBeInTheDocument();
    expect(screen.queryByText(/2,000|2\.000|2 000/)).not.toBeInTheDocument();
  });

  it("falls back to the list price when no billed amount comes back", async () => {
    renderPage();

    await screen.findByRole("button", { name: /update card/i });
    expect(screen.getByText(/2,000|2\.000|2 000/)).toBeInTheDocument();
  });

  it("past due: says the studio keeps working, offers Update card and Retry payment, and no Reactivate", async () => {
    subscription = POK_PAST_DUE;
    renderPage();

    expect(await screen.findByTestId("pok-past-due")).toHaveTextContent(/your studio keeps working meanwhile/i);
    expect(screen.getByTestId("pok-past-due")).toHaveTextContent(/moves to the Free plan/i);
    expect(screen.getByRole("button", { name: /update card/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /retry payment/i })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /reactivate/i })).not.toBeInTheDocument();
    expect(screen.queryByText(/update your payment method to restore access/i)).not.toBeInTheDocument();
  });

  it("Retry payment asks first, saying it uses one of POK's tries, then charges and confirms", async () => {
    subscription = POK_PAST_DUE;
    let retried = 0;
    server.use(http.post(`${API}/billing/subscription/pok-retry`, () => {
      retried++;
      return HttpResponse.json({ charged: true, status: "Active", message: null });
    }));
    renderPage();

    await userEvent.click(await screen.findByRole("button", { name: /retry payment/i }));
    const dialog = await screen.findByRole("alertdialog");
    expect(dialog).toHaveTextContent(/uses one of POK's scheduled retries/i);
    expect(retried).toBe(0);

    await userEvent.click(screen.getAllByRole("button", { name: /retry payment/i }).at(-1)!);

    await waitFor(() => expect(toast.success).toHaveBeenCalledWith("The payment went through. Your plan is active again."));
    expect(retried).toBe(1);
  });

  it("a paid retry re-reads the studio too, so the app-wide past-due banner goes away", async () => {
    subscription = POK_PAST_DUE;
    let studioReads = 0;
    server.use(
      http.post(`${API}/billing/subscription/pok-retry`, () => HttpResponse.json({ charged: true, status: "Active", message: null })),
      http.get(`${API}/studios/me`, () => { studioReads++; return HttpResponse.json(STUDIO); }),
    );
    renderPage();
    await userEvent.click(await screen.findByRole("button", { name: /retry payment/i }));
    await screen.findByRole("alertdialog");
    await waitFor(() => expect(studioReads).toBeGreaterThan(0));
    const before = studioReads;

    await userEvent.click(screen.getAllByRole("button", { name: /retry payment/i }).at(-1)!);

    await waitFor(() => expect(studioReads).toBeGreaterThan(before));
  });

  it("a declined retry shows the fixed sentence, never the bank's reason", async () => {
    subscription = POK_PAST_DUE;
    server.use(http.post(`${API}/billing/subscription/pok-retry`, () =>
      HttpResponse.json({ charged: false, status: "PastDue", message: "The bank declined the payment." })));
    renderPage();

    await userEvent.click(await screen.findByRole("button", { name: /retry payment/i }));
    await userEvent.click((await screen.findAllByRole("button", { name: /retry payment/i })).at(-1)!);

    await waitFor(() => expect(toast.error).toHaveBeenCalledWith(
      "The bank declined the payment. Update your card, then try again."));
  });

  it("cancelling: the plan ends on its date, then Free, with no Keep my plan", async () => {
    subscription = { ...POK_ACTIVE, cancelAtPeriodEnd: true, pokSubscriptionState: "cancelling" };
    renderPage();

    // Billing dates are platform instants shown in the READER's zone (S01 audit, BillingPage = viewer): 11:00Z on
    // 3 Jan is already 4 Jan in Pacific/Kiritimati (UTC+14, Clock sweep), so the expectation follows the zone too.
    const periodEnd = new Date(POK_ACTIVE.currentPeriodEnd).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" });
    expect(await screen.findByTestId("pok-cancelling")).toHaveTextContent(`Your plan ends on ${periodEnd}; then your studio moves to the Free plan`);
    expect(screen.queryByRole("button", { name: /keep my plan/i })).not.toBeInTheDocument();
  });

  // ── W1 S4a: cancel in the app, next-retry date ─────────────────────────────

  const QUOTE = { billingInterval: "Monthly", refundAmount: 0, monthsUsed: null, accessEndDate: "2027-01-03T11:00:00Z",
    amountPaid: null, monthlyReferencePrice: null, invoiceId: null };

  it("Cancel plan says when the plan ends and that it can't be undone, then cancels at the period end", async () => {
    let posted: unknown = null;
    server.use(
      http.get(`${API}/billing/subscription/cancel/quote`, () => HttpResponse.json(QUOTE)),
      http.post(`${API}/billing/subscription/cancel`, async ({ request }) => {
        posted = await request.json();
        return HttpResponse.json({ ...POK_ACTIVE, cancelAtPeriodEnd: true });
      }),
    );
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /cancel plan/i }));

    const end = new Date(QUOTE.accessEndDate).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" });
    // The quote is fetched when the dialog opens, so its text arrives after the dialog does: wait for it.
    const dialog = await screen.findByRole("alertdialog");
    await waitFor(() => expect(dialog).toHaveTextContent(`Your plan ends on ${end}. You keep everything until then.`));
    expect(screen.getByTestId("pok-cancel-no-undo")).toHaveTextContent(`This can't be undone. You can subscribe again after ${end}.`);
    expect(screen.getByRole("button", { name: /don't cancel/i })).toBeInTheDocument();

    await user.click(screen.getAllByRole("button", { name: /^cancel plan$/i }).at(-1)!); // the dialog's confirm

    await waitFor(() => expect(toast.success).toHaveBeenCalledWith(`Your plan ends on ${end}. You keep everything until then.`));
    expect(posted).toMatchObject({ billingInterval: "Monthly", refundAmount: 0 });
  });

  it("W1 S4d (dormant): a first-month quote says the plan ends today and the whole first month comes back", async () => {
    const firstMonthQuote = { ...QUOTE, refundAmount: 2000, amountPaid: 2000, invoiceId: "c-1", rule: "FirstMonth" };
    let posted: unknown = null;
    server.use(
      http.get(`${API}/billing/subscription/cancel/quote`, () => HttpResponse.json(firstMonthQuote)),
      http.post(`${API}/billing/subscription/cancel`, async ({ request }) => {
        posted = await request.json();
        return HttpResponse.json({ ...POK_ACTIVE, status: "Active", planId: "plan-free", pokBilled: false });
      }),
    );
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /cancel plan/i }));

    const dialog = await screen.findByRole("alertdialog");
    await waitFor(() => expect(dialog).toHaveTextContent(/Your plan ends today and your studio moves to the Free plan\. As this is your first paid month, you get all of it back\./));
    expect(dialog).toHaveTextContent(/Refund of .*2,?000.* owed/);
    expect(screen.getByTestId("pok-cancel-no-undo")).toHaveTextContent("This can't be undone. You can choose a plan again at any time.");

    await user.click(screen.getAllByRole("button", { name: /^cancel plan$/i }).at(-1)!);

    await waitFor(() => expect(toast.success).toHaveBeenCalledWith(expect.stringMatching(/^Your plan has ended\. Refund of/)));
    expect(posted).toMatchObject({ billingInterval: "Monthly", refundAmount: 2000, invoiceId: "c-1" });
  });

  it("RUN8 HN4-FIX (dormant): a yearly first-payment quote says it applies within 30 days of the first payment", async () => {
    subscription = { ...POK_ACTIVE, billingInterval: "Yearly", pokBilledAmount: 20000, pokBilledCurrency: "ALL" };
    const firstYearQuote = { ...QUOTE, billingInterval: "Yearly", refundAmount: 20000, amountPaid: 20000, invoiceId: "c-1", rule: "FirstMonth" };
    server.use(http.get(`${API}/billing/subscription/cancel/quote`, () => HttpResponse.json(firstYearQuote)));
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /cancel plan/i }));

    const dialog = await screen.findByRole("alertdialog");
    await waitFor(() => expect(dialog).toHaveTextContent(
      /As you're cancelling your first yearly plan within 30 days of the first payment, you get all of it back\./));
    expect(dialog).not.toHaveTextContent(/first paid year/);
  });

  it("POK not answering: the cancel says nothing was changed", async () => {
    server.use(
      http.get(`${API}/billing/subscription/cancel/quote`, () => HttpResponse.json(QUOTE)),
      http.post(`${API}/billing/subscription/cancel`, () => HttpResponse.json({ status: 503, message: "x" }, { status: 503 })),
    );
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /cancel plan/i }));
    await screen.findByTestId("pok-cancel-no-undo");
    await user.click(screen.getAllByRole("button", { name: /^cancel plan$/i }).at(-1)!);

    await waitFor(() => expect(toast.error).toHaveBeenCalledWith("POK isn't answering. Nothing was changed. Try again in a few minutes."));
  });

  it("a yearly card plan (S4b): Cancel plan ends it today with the refund owed by bank transfer, in the plan's currency", async () => {
    subscription = { ...POK_ACTIVE, billingInterval: "Yearly", pokBilledAmount: 22000, pokBilledCurrency: "ALL" };
    const yearlyQuote = { ...QUOTE, billingInterval: "Yearly", refundAmount: 15400, monthsUsed: 3, amountPaid: 22000,
      monthlyReferencePrice: 2200, invoiceId: "c-1" };
    let posted: unknown = null;
    server.use(
      http.get(`${API}/billing/subscription/cancel/quote`, () => HttpResponse.json(yearlyQuote)),
      http.post(`${API}/billing/subscription/cancel`, async ({ request }) => {
        posted = await request.json();
        return HttpResponse.json({ ...POK_ACTIVE, status: "Cancelled" });
      }),
    );
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /cancel plan/i }));

    const dialog = await screen.findByRole("alertdialog");
    await waitFor(() => expect(dialog).toHaveTextContent("Your plan ends today and your studio moves to the Free plan."));
    expect(dialog).toHaveTextContent(/Refund of .*15,400.* owed\. We pay it by bank transfer, to an account in your studio's own name, within 14 days/);
    expect(dialog).toHaveTextContent(/3 months used of .*22,000.* paid/);
    expect(screen.getByTestId("pok-cancel-no-undo")).toHaveTextContent("You can choose a plan again at any time.");

    await user.click(screen.getAllByRole("button", { name: /^cancel plan$/i }).at(-1)!);

    await waitFor(() => expect(posted).toMatchObject({ billingInterval: "Yearly", refundAmount: 15400, invoiceId: "c-1" }));
    expect(toast.success).toHaveBeenCalledWith(expect.stringMatching(/^Your plan has ended\. Refund of .*15,400.* owed/));
  });

  it("a yearly refund that can't be worked out: the server's reason is shown and nothing can be confirmed", async () => {
    subscription = { ...POK_ACTIVE, billingInterval: "Yearly" };
    server.use(http.get(`${API}/billing/subscription/cancel/quote`, () => HttpResponse.json(
      { status: 409, message: "We couldn't work out the refund for this yearly plan, so nothing was changed. Write to support and we'll cancel it for you." },
      { status: 409 })));
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /cancel plan/i }));

    const dialog = await screen.findByRole("alertdialog");
    await waitFor(() => expect(dialog).toHaveTextContent(/Write to support and we'll cancel it for you/));
    expect(screen.getAllByRole("button", { name: /^cancel plan$/i }).at(-1)).toBeDisabled();
  });

  it("a refund owed after cancelling is on Billing until it's paid", async () => {
    subscription = { ...POK_ACTIVE, refundOwedAmount: 154, refundOwedCurrency: "EUR" };
    renderPage();

    expect(await screen.findByTestId("refund-owed")).toHaveTextContent(
      /Refund of .*154.* owed\. We pay it by bank transfer, to an account in your studio's own name, within 14 days; our support team will contact you/);
  });

  it("past due with a next try known: says when POK tries the card again, in the studio's zone", async () => {
    subscription = { ...POK_PAST_DUE, pokNextRetryAt: "2026-12-12T10:00:00Z" };
    renderPage();

    expect(await screen.findByTestId("pok-next-retry")).toHaveTextContent("12 Dec 2026");
    expect(screen.getByTestId("pok-past-due")).toHaveTextContent(/POK tries your card again on 12 Dec 2026/);
  });

  it("a plan already set to end offers no Cancel plan and no Keep my plan", async () => {
    subscription = { ...POK_ACTIVE, cancelAtPeriodEnd: true, pokSubscriptionState: "cancelling" };
    renderPage();

    expect(await screen.findByTestId("pok-cancelling")).toHaveTextContent(/can't be restarted before it ends/i);
    expect(screen.queryByRole("button", { name: /cancel plan/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /keep my plan/i })).not.toBeInTheDocument();
  });

  // ── RUN8 YRCX1: a yearly plan cancelled on POK's page can still end now in TattooOS ──

  const YEARLY_ENDING: SubscriptionResponse = { ...POK_ACTIVE, billingInterval: "Yearly", cancelAtPeriodEnd: true,
    pokSubscriptionState: "cancelling", pokBilledAmount: 22000, pokBilledCurrency: "ALL" };
  const YEARLY_QUOTE = { billingInterval: "Yearly", refundAmount: 15400, monthsUsed: 3, accessEndDate: "2026-12-11T10:00:00Z",
    amountPaid: 22000, monthlyReferencePrice: 2200, invoiceId: "c-1" };

  it("YRCX1: a yearly plan set to end offers ending it today with the live refund, and the cancel sends that quote", async () => {
    subscription = YEARLY_ENDING;
    let posted: unknown = null;
    server.use(
      http.get(`${API}/billing/subscription/cancel/quote`, () => HttpResponse.json(YEARLY_QUOTE)),
      http.post(`${API}/billing/subscription/cancel`, async ({ request }) => {
        posted = await request.json();
        return HttpResponse.json({ ...POK_ACTIVE, planId: "plan-free", pokBilled: false });
      }),
    );
    const user = userEvent.setup();
    renderPage();

    const note = await screen.findByTestId("pok-yearly-cancel-now");
    expect(note).toHaveTextContent(
      /^Changed your mind about waiting\? Cancel in TattooOS instead: your plan ends today and we refund .*15,?400.* by bank transfer\./);
    await user.click(within(note).getByRole("button", { name: /^cancel plan$/i }));
    await screen.findByRole("alertdialog");
    await waitFor(() => expect(screen.getAllByRole("button", { name: /^cancel plan$/i }).at(-1)).toBeEnabled());
    await user.click(screen.getAllByRole("button", { name: /^cancel plan$/i }).at(-1)!);

    await waitFor(() => expect(posted).toMatchObject({ billingInterval: "Yearly", refundAmount: 15400, monthsUsed: 3, invoiceId: "c-1" }));
  });

  it("YRCX1: with nothing left to refund (from month 10) the sentence and the button are left out", async () => {
    subscription = YEARLY_ENDING;
    server.use(http.get(`${API}/billing/subscription/cancel/quote`, () =>
      HttpResponse.json({ ...YEARLY_QUOTE, refundAmount: 0, monthsUsed: 10 })));
    renderPage();

    expect(await screen.findByTestId("pok-cancelling")).toHaveTextContent(/can't be restarted before it ends/i);
    // Give the quote time to arrive, then check nothing appeared.
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(screen.queryByTestId("pok-yearly-cancel-now")).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /cancel plan/i })).not.toBeInTheDocument();
  });

  it("a cash studio with a card switch waiting keeps its cash card (S2), not the POK actions", async () => {
    subscription = { ...POK_ACTIVE, pokBilled: false, pokSubscriptionState: "active" };
    renderPage();

    expect(await screen.findByText(/cash-billed subscription/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /update card/i })).not.toBeInTheDocument();
  });
});
