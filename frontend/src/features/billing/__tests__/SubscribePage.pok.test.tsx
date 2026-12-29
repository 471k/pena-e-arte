import { describe, it, expect, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse, delay } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { billingApi } from "@/features/billing/billingApi";
import { SubscribePage } from "@/features/billing/components/SubscribePage";
import type { OwnerPlanResponse, SubscriptionResponse } from "@/features/billing/billing.types";
import { formatBillingDate } from "@/features/billing/utils/formatBillingDate";

// W1 S2: SubscribePage when Billing:Provider = Pok. Prices come from the POK plan rows in the studio's own currency,
// founding plans never show, and paying sends the owner to the confirmUrl the server returned.

const BASE_PLAN: Omit<OwnerPlanResponse, "id" | "name" | "prices" | "pokPrices"> = {
  yearlyDiscountPercent: 0, currency: "EUR", yearlySavingAmount: null, yearlyMonthsFree: null,
  allowBrandingRemoval: false, maxArtists: null, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: null,
  maxStorageGb: null, maxLocations: null, allowApiAccess: false, prioritySupport: false, allowMarketingCampaigns: false,
};

const SOLO: OwnerPlanResponse = {
  ...BASE_PLAN, id: "plan-solo", name: "Solo",
  prices: [{ id: "p-solo-m", interval: "Monthly", price: 20, isActive: true, isPurchasable: false }],
  pokPrices: [
    { interval: "Monthly", amount: 2000, currency: "ALL" },
    { interval: "Yearly", amount: 20000, currency: "ALL" },
  ],
};
// Provisioned nowhere yet in this currency: shown, but not selectable.
const STUDIO: OwnerPlanResponse = {
  ...BASE_PLAN, id: "plan-studio", name: "Studio",
  prices: [{ id: "p-studio-m", interval: "Monthly", price: 45, isActive: true, isPurchasable: false }],
  pokPrices: [],
};

const SUB: SubscriptionResponse = {
  id: "sub-1", studioId: "studio-1", planId: null, billingInterval: "Monthly", pendingPlanId: null,
  pendingBillingInterval: null, status: "Trialing", trialExpiresAt: new Date(Date.now() + 5 * 86_400_000).toISOString(),
  currentPeriodEnd: new Date(Date.now() + 5 * 86_400_000).toISOString(), gracePeriodEnd: new Date(Date.now() + 12 * 86_400_000).toISOString(),
  cancelAtPeriodEnd: false,
  billingProvider: "Pok", pokCurrency: "ALL", pokSubscriptionState: null, pastDueSince: null, pokBilled: false,
};

let checkoutBody: unknown = null;
const server = setupServer(
  // RUN17: complete business details for the tax invoice, so a paid plan can be paid.
  http.get("http://localhost/api/v1/billing/details", () => HttpResponse.json({ isComplete: true, billingName: "Ink Test", addressLine: "Rruga Test 1", city: "Tirana", countryCode: "AL", idKind: "Nipt", nipt: "X00000000T", personalNumberLast3: null, updatedAt: null, prefill: null })),
  http.get("http://localhost/api/v1/billing/plans", () => HttpResponse.json([SOLO, STUDIO])),
  http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json(SUB)),
  http.post("http://localhost/api/v1/billing/subscription/pok-checkout", async ({ request }) => {
    checkoutBody = await request.json();
    return HttpResponse.json({ confirmUrl: "https://checkout.pok.example/confirm/abc" });
  }),
);

const realLocation = window.location;
beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
beforeEach(() => {
  checkoutBody = null;
  Object.defineProperty(window, "location", {
    configurable: true,
    value: { ...realLocation, origin: "http://localhost", href: "http://localhost/billing/subscribe" },
  });
});
afterEach(() => {
  server.resetHandlers();
  cleanup();
  Object.defineProperty(window, "location", { configurable: true, value: realLocation });
});
afterAll(() => server.close());

function renderPage() {
  const store = configureStore({
    reducer: { auth: authReducer, ui: uiReducer, [billingApi.reducerPath]: billingApi.reducer },
    middleware: (gd) => gd().concat(billingApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u3", email: "owner@ink.test" }, token: "t", tenantId: "t1", role: "owner", pendingReferralCode: null, impersonation: null } as any,
      ui: { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={["/billing/subscribe"]}>
        <Routes>
          <Route path="/billing/subscribe" element={<SubscribePage />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

function withSub(patch: Partial<SubscriptionResponse>) {
  server.use(http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json({ ...SUB, ...patch })));
}

describe("SubscribePage in Pok mode", () => {
  it("shows the POK prices in the studio's currency and says where the owner pays", async () => {
    renderPage();

    const solo = await screen.findByRole("button", { name: /solo/i });
    expect(solo).toHaveTextContent(/ALL/);
    expect(solo).toHaveTextContent(/2,000|2\.000|2 000/);
    expect(screen.getByText(/pay on POK's secure page, in ALL/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /studio/i })).toBeDisabled();
  });

  it("never shows a founding plan (the server doesn't send one, and nothing else is invented)", async () => {
    renderPage();
    await screen.findByRole("button", { name: /solo/i });
    expect(screen.queryByText(/founding/i)).not.toBeInTheDocument();
  });

  it("sends the owner to the confirmUrl the server returned", async () => {
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /solo/i }));
    await user.click(screen.getByRole("button", { name: /continue to secure payment/i }));

    await waitFor(() => expect(window.location.href).toBe("https://checkout.pok.example/confirm/abc"));
    expect(checkoutBody).toEqual({ planId: "plan-solo", billingInterval: "Monthly" });
  });

  it("shows the loading copy while the payment page is being prepared", async () => {
    server.use(http.post("http://localhost/api/v1/billing/subscription/pok-checkout", async () => {
      await delay("infinite");
      return HttpResponse.json({});
    }));
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /solo/i }));
    await user.click(screen.getByRole("button", { name: /continue to secure payment/i }));

    expect(await screen.findByText(/opening POK's secure payment page/i)).toBeInTheDocument();
  });

  it.each([
    "Your paid period runs until 9 Jan 2027. You can switch to card payment from that date.",
    "This plan isn't available yet. Please try again later or contact us.",
    "We're still confirming your last payment. Please refresh the Billing page in a minute.",
  ])("shows the server's refusal: %s", async (message) => {
    server.use(http.post("http://localhost/api/v1/billing/subscription/pok-checkout", () =>
      HttpResponse.json({ message }, { status: 422 })));
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /solo/i }));
    await user.click(screen.getByRole("button", { name: /continue to secure payment/i }));

    expect(await screen.findByText(message)).toBeInTheDocument();
    expect(window.location.href).toBe("http://localhost/billing/subscribe");
  });

  it("shows a fallback error when the server gives no message", async () => {
    server.use(http.post("http://localhost/api/v1/billing/subscription/pok-checkout", () => HttpResponse.error()));
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /solo/i }));
    await user.click(screen.getByRole("button", { name: /continue to secure payment/i }));

    expect(await screen.findByText(/could not start the card payment/i)).toBeInTheDocument();
  });

  it("asks for an ALL or EUR studio currency first, with a link to the setting", async () => {
    withSub({ pokCurrency: null });
    renderPage();

    expect(await screen.findByText(/must be ALL or EUR/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /Studio Settings, Payments and artist pay/i })).toHaveAttribute("href", "/studios/me?section=money");
    expect(screen.queryByRole("button", { name: /continue to secure payment/i })).not.toBeInTheDocument();
  });

  it("tells a studio already paying through POK that changing plan isn't online yet", async () => {
    withSub({ status: "Active", planId: "plan-solo", pokSubscriptionState: "active" });
    renderPage();

    expect(await screen.findByText(/already pays by card/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /continue to secure payment/i })).not.toBeInTheDocument();
  });

  // The server refuses a checkout until such a plan has ended (CreatePokSubscriptionCheckoutCommand, point 3).
  it("a card plan that's set to end: when it ends, no cash words, no plans and no Continue", async () => {
    const currentPeriodEnd = "2027-01-20T11:00:00Z";
    withSub({
      status: "Active", planId: "plan-solo", pokSubscriptionState: "cancelling", pokBilled: true, cancelAtPeriodEnd: true,
      currentPeriodEnd,
    });
    renderPage();

    expect(await screen.findByTestId("pok-plan-ending")).toHaveTextContent(
      `Your plan ends on ${formatBillingDate(currentPeriodEnd)}; then your studio moves to the Free plan. You keep everything until then. `
      + "A card plan that's set to end can't be restarted before it ends: after that date, choose a plan again here.");
    expect(document.body).not.toHaveTextContent(/cash/i);
    expect(screen.queryByRole("button", { name: /solo/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /continue/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("group", { name: "Billing cycle" })).not.toBeInTheDocument();
  });

  it("a card plan that ends because a plan change is scheduled points to Billing instead", async () => {
    withSub({
      status: "Active", planId: "plan-solo", pokSubscriptionState: "cancelling", pokBilled: true, cancelAtPeriodEnd: true,
      pendingPlanId: "plan-studio",
    });
    renderPage();

    expect(await screen.findByTestId("pok-plan-ending")).toHaveTextContent("You've already scheduled a plan change.");
    expect(screen.getByRole("link", { name: "See it on Billing" })).toHaveAttribute("href", "/billing");
    expect(document.body).not.toHaveTextContent(/cash|moves to the Free plan/i);
    expect(screen.queryByRole("button", { name: /continue/i })).not.toBeInTheDocument();
  });

  it("a studio that pays by card isn't told to switch from cash", async () => {
    withSub({ status: "Active", planId: "plan-solo", pokSubscriptionState: "active", pokBilled: true });
    renderPage();

    expect(await screen.findByText(/already pays by card/i)).toBeInTheDocument();
    expect(document.body).not.toHaveTextContent(/cash|set up card billing/i);
  });

  describe("launch offer (W1 S5a)", () => {
    const END = new Date(Date.now() + 9 * 86_400_000).toISOString();
    const SOLO_OFFER: OwnerPlanResponse = {
      ...SOLO,
      pokOffer: {
        percentOff: 80, endsAtUtc: END,
        prices: [{ interval: "Monthly", amount: 400, currency: "ALL" }, { interval: "Yearly", amount: 4000, currency: "ALL" }],
      },
    };
    const withPlans = (plans: OwnerPlanResponse[]) =>
      server.use(http.get("http://localhost/api/v1/billing/plans", () => HttpResponse.json(plans)));
    const lastDay = new Intl.DateTimeFormat("en-GB", { timeZone: "Europe/Tirane", day: "numeric", month: "long" })
      .format(new Date(Date.parse(END) - 1));

    it("shows the offer price, the standard price struck through, and the offer's last day", async () => {
      withPlans([SOLO_OFFER, STUDIO]);
      renderPage();

      const solo = await screen.findByRole("button", { name: /solo/i });
      expect(solo).toHaveTextContent(/400/);
      const struck = solo.querySelector("s");
      expect(struck).not.toBeNull();
      expect(struck).toHaveTextContent(/2,000|2\.000|2 000/);
      // RUN8 Phase 10: the struck amount is the standard price, never a former one.
      expect(struck).toHaveTextContent(/^Standard price /);
      expect(solo).toHaveTextContent(`Launch offer: last day ${lastDay}`);
      const lastDayLong = new Intl.DateTimeFormat("en-GB", { timeZone: "Europe/Tirane", day: "numeric", month: "long", year: "numeric" })
        .format(new Date(Date.parse(END) - 1));
      expect(within(solo).getByTestId("offer-standard-price").textContent?.replace(/\u00a0/g, " "))
        .toMatch(new RegExp(`^Launch offer until ${lastDayLong}\\. Standard price after that: ALL 2,000 a month$`));
    });

    // SUBSCRIBE-PRICE-TOO-WIDE: a sentence in the price's column made the card wider than a phone. The widths are
    // measured in e2e/subscribe-page.spec.ts; this keeps the sentences out of that column.
    it.each([["Monthly", /400/, "a month"], ["Yearly", /4,000|4\.000|4 000/, "a year"]] as const)(
      "%s: the price's column has only amounts, and the offer's two lines stand below it",
      async (cycle, amount, per) => {
        withPlans([SOLO_OFFER, STUDIO]);
        const user = userEvent.setup();
        renderPage();
        await screen.findByRole("button", { name: /solo/i });
        await user.click(screen.getByRole("button", { name: new RegExp(`^${cycle}`) }));

        const solo = screen.getByRole("button", { name: /solo/i });
        const price = within(solo).getByTestId("plan-price");
        const lines = within(solo).getByTestId("offer-lines");
        expect(price).toHaveTextContent(amount);
        expect(price).not.toHaveTextContent(/launch offer|after that/i);
        expect(price).not.toContainElement(lines);
        expect(lines).toHaveTextContent(`Launch offer: last day ${lastDay}`);
        expect(within(lines).getByTestId("offer-standard-price")).toHaveTextContent(new RegExp(`Standard price after that: .* ${per}$`));
        // A screen reader hears the offer price first, then the last day, then the standard price.
        expect(price.compareDocumentPosition(lines) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
      });

    it("a plan without an offer, Free, and a plan that can't be bought have no offer lines", async () => {
      const free: OwnerPlanResponse = {
        ...BASE_PLAN, id: "plan-free", name: "Free", pokPrices: [], pokOffer: null,
        prices: [{ id: "p-free-m", interval: "Monthly", price: 0, isActive: true, isPurchasable: true }],
      };
      withPlans([free, SOLO, STUDIO]);
      renderPage();

      expect(within(await screen.findByRole("button", { name: /^Free Billed/ })).getByTestId("plan-price")).toHaveTextContent(/^Free$/);
      expect(within(screen.getByRole("button", { name: /solo/i })).getByTestId("plan-price")).toHaveTextContent(/2,000|2\.000|2 000/);
      expect(within(screen.getByRole("button", { name: /studio/i })).getByTestId("plan-price")).toBeEmptyDOMElement();
      expect(screen.queryByTestId("offer-lines")).not.toBeInTheDocument();
    });

    it("shows no offer when the server sends none, or once it has ended", async () => {
      withPlans([{ ...SOLO_OFFER, pokOffer: { ...SOLO_OFFER.pokOffer!, endsAtUtc: new Date(Date.now() - 1000).toISOString() } }, STUDIO]);
      renderPage();

      const solo = await screen.findByRole("button", { name: /solo/i });
      expect(solo).toHaveTextContent(/2,000|2\.000|2 000/);
      expect(solo.querySelector("s")).toBeNull();
      expect(screen.queryByText(/launch offer/i)).not.toBeInTheDocument();
    });

    it("still checks out the plan and interval only; the server picks the offer row", async () => {
      withPlans([SOLO_OFFER, STUDIO]);
      const user = userEvent.setup();
      renderPage();

      await user.click(await screen.findByRole("button", { name: /solo/i }));
      await user.click(screen.getByRole("button", { name: /continue to secure payment/i }));

      await waitFor(() => expect(checkoutBody).toEqual({ planId: "plan-solo", billingInterval: "Monthly" }));
    });
  });

  it("explains a checkout started earlier and still lets the owner continue", async () => {
    withSub({ pokSubscriptionState: "pending" });
    renderPage();

    expect(await screen.findByText(/you started a card payment earlier/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /continue to secure payment/i })).toBeInTheDocument();
  });
});

// RUN17 (D1): a paid plan needs the business details for the tax invoice before POK's page opens.
describe("SubscribePage: business details before paying", () => {
  const MISSING = {
    isComplete: false, billingName: null, addressLine: null, city: null, countryCode: null, idKind: "None",
    nipt: null, personalNumberLast3: null, updatedAt: null,
    prefill: { billingName: "Ink Test", addressLine: "Rruga 3", city: "Tirana", countryCode: "AL", nipt: null },
  };

  it("keeps Continue disabled until the details are saved, then pays", async () => {
    let details: object = MISSING;
    server.use(
      http.get("http://localhost/api/v1/billing/details", () => HttpResponse.json(details)),
      http.put("http://localhost/api/v1/billing/details", async () => {
        details = { ...MISSING, isComplete: true, billingName: "Ink Test", addressLine: "Rruga 3", city: "Tirana", countryCode: "AL", idKind: "Nipt", nipt: "X00000000T", prefill: null };
        return HttpResponse.json(details);
      }),
    );
    const user = userEvent.setup();
    renderPage();

    await user.click(await screen.findByRole("button", { name: /solo/i }));
    expect(await screen.findByText(/before your first payment, add your business details/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /continue to secure payment/i })).toBeDisabled();

    await user.type(screen.getByLabelText("NIPT"), "x00000000t");
    await user.click(screen.getByRole("button", { name: /save details/i }));

    await waitFor(() => expect(screen.getByRole("button", { name: /continue to secure payment/i })).toBeEnabled());
    await user.click(screen.getByRole("button", { name: /continue to secure payment/i }));
    await waitFor(() => expect(checkoutBody).toEqual({ planId: "plan-solo", billingInterval: "Monthly" }));
  });

  it("shows nothing about it before a paid plan is chosen", async () => {
    server.use(http.get("http://localhost/api/v1/billing/details", () => HttpResponse.json(MISSING)));
    renderPage();

    await screen.findByRole("button", { name: /solo/i });
    expect(screen.queryByText(/business details/i)).not.toBeInTheDocument();
  });
});
