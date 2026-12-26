import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within, fireEvent } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes, useLocation } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse, delay } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import uiReducer from "@/features/ui/uiSlice";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { savedPaymentMethodsApi } from "@/features/saved-payment-methods/savedPaymentMethodsApi";
import { DepositCheckoutPage } from "@/features/payments/components/DepositCheckoutPage";
import { CardUnavailableReasons, type ClientTokenResponse, type PaymentCapabilitiesResponse } from "@/features/payments/payment.types";

// ── POK widget mock ──────────────────────────────────────────────────────────
// GuestCheckoutForm mounts a real card form against POK's servers — mock the whole module.

vi.mock("@nebula-ltd/pok-payments-js/react", () => ({
  GuestCheckoutForm: (props: { orderId: string; onSuccess?: () => void }) => (
    <div data-testid="pok-checkout-form" data-order-id={props.orderId}>
      <button type="button" onClick={() => props.onSuccess?.()}>Authorise deposit</button>
    </div>
  ),
}));

// ── Seed data ──────────────────────────────────────────────────────────────────

const SECRET_RESP: ClientTokenResponse = {
  clientToken: "order-abc-xyz",
  amount:      100.5,
  currency:    "EUR",
};

const CAPABILITIES_AVAILABLE: PaymentCapabilitiesResponse = {
  cardPaymentsAvailable: true, pokEnvironment: "staging", currency: "EUR", cardUnavailableReason: null,
  savedCardsAvailable: false,
};

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  http.get("http://localhost/api/v1/payments/:id/client-token", ({ params }) => {
    if (params.id === "pay-001") return HttpResponse.json(SECRET_RESP);
    return HttpResponse.json({ message: "Not found" }, { status: 404 });
  }),
  http.get("http://localhost/api/v1/payments/capabilities", () =>
    HttpResponse.json(CAPABILITIES_AVAILABLE),
  ),
  http.post("http://localhost/api/v1/payments/:id/confirm", () =>
    HttpResponse.json({ status: "Captured" }),
  ),
  http.get("http://localhost/api/v1/saved-payment-methods", () => HttpResponse.json([])),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// RUN16 (5.10): POK's card form loads only after the payer clicks "Pay by card".
async function openCardForm(): Promise<HTMLElement> {
  fireEvent.click(await screen.findByRole("button", { name: "Pay by card" }));
  return screen.findByTestId("pok-checkout-form");
}

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore() {
  return configureStore({
    reducer: {
      auth:                      authReducer,
      ui:                        uiReducer,
      [paymentsApi.reducerPath]: paymentsApi.reducer,
      [savedPaymentMethodsApi.reducerPath]: savedPaymentMethodsApi.reducer,
    },
    middleware: (gd) => gd().concat(paymentsApi.middleware, savedPaymentMethodsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u-002", email: "client@test.com" }, token: "fake-token", tenantId: "s-001", role: "client", pendingReferralCode: null, impersonation: null } as any,
      ui:   { readOnlyError: null, sessionExpired: false, studioSuspended: false, planLimitError: null, impersonationScopeError: null, impersonationSessionExpired: false },
    },
  });
}

function ResultProbe() {
  const location = useLocation();
  return <p data-testid="result-page">{location.pathname + location.search}</p>;
}

function renderPage(paymentId: string, search = "") {
  render(
    <Provider store={makeStore()}>
      <MemoryRouter initialEntries={[`/pay/${paymentId}${search}`]}>
        <Routes>
          <Route path="/pay/:paymentId" element={<DepositCheckoutPage />} />
          <Route path="/payment-result" element={<ResultProbe />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("DepositCheckoutPage", () => {

  // ── Loading / error states ───────────────────────────────────────────────────

  it("shows 'Deposit payment' heading in the header", async () => {
    renderPage("pay-001");
    await screen.findByText(/loading payment details/i);
    expect(screen.getByText("Deposit payment")).toBeInTheDocument();
  });

  it("shows loading state while fetching the client secret", () => {
    server.use(
      http.get("http://localhost/api/v1/payments/:id/client-token", async () => {
        await new Promise((r) => setTimeout(r, 60_000));
        return HttpResponse.json(SECRET_RESP);
      }),
    );
    renderPage("pay-001");
    expect(screen.getByText(/loading payment details/i)).toBeInTheDocument();
  });

  it("shows error when payment is not found / access denied", async () => {
    renderPage("pay-999");
    expect(await screen.findByText(/payment not found/i)).toBeInTheDocument();
  });

  it("says there is nothing to pay, with no card form, when the server refuses a cancelled appointment (422)", async () => {
    server.use(
      http.get("http://localhost/api/v1/payments/:id/client-token", () =>
        HttpResponse.json(
          { message: "This appointment was cancelled, so there is nothing to pay." },
          { status: 422 },
        ),
      ),
    );
    renderPage("pay-001");
    expect(await screen.findByRole("status")).toHaveTextContent(
      "This appointment was cancelled, so there is nothing to pay.",
    );
    expect(screen.queryByText(/payment not found/i)).not.toBeInTheDocument();
    expect(screen.queryByTestId("pok-checkout-form")).not.toBeInTheDocument();
  });

  it("keeps the generic line for a 401, so a stranger learns nothing about the payment", async () => {
    server.use(
      http.get("http://localhost/api/v1/payments/:id/client-token", () =>
        HttpResponse.json({ message: "You can only access your own payment details." }, { status: 401 }),
      ),
    );
    renderPage("pay-001");
    expect(await screen.findByText(/payment not found/i)).toBeInTheDocument();
    expect(screen.queryByText(/your own payment details/i)).not.toBeInTheDocument();
  });

  // ── Card form ────────────────────────────────────────────────────────────────

  // RUN16 (counsel 5.10): POK's form sends data to third parties as soon as it loads, so it loads only on the payer's
  // click, under the signed pack's line, verbatim.
  it("doesn't load POK's card form until the payer clicks Pay by card, with POK's line above the button", async () => {
    renderPage("pay-001");
    const button = await screen.findByRole("button", { name: "Pay by card" });
    const notice = screen.getByText(
      "The card form is provided by POK. Opening it shares technical data with POK and its payment providers.",
    );
    expect(notice.compareDocumentPosition(button) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(screen.queryByTestId("pok-checkout-form")).not.toBeInTheDocument();

    fireEvent.click(button);

    expect(await screen.findByTestId("pok-checkout-form")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Pay by card" })).not.toBeInTheDocument();
    expect(screen.queryByText(/The card form is provided by POK/)).not.toBeInTheDocument();
  });

  it("shows the POK checkout widget with the order id from the client-token response", async () => {
    renderPage("pay-001");
    const form = await openCardForm();
    expect(form).toBeInTheDocument();
    expect(form.dataset.orderId).toBe("order-abc-xyz");
  });

  it("shows the server's own amount and currency in the form description", async () => {
    renderPage("pay-001");
    await openCardForm();
    expect(screen.getByText(/paying a deposit of/i)).toBeInTheDocument();
    expect(screen.getByText("€100.50")).toBeInTheDocument();
  });

  it("ignores a forged ?amount in the URL and renders the server amount instead", async () => {
    renderPage("pay-001", "?amount=1.00+EUR");
    await openCardForm();
    expect(screen.getByText("€100.50")).toBeInTheDocument();
    expect(screen.queryByText(/1\.00/)).not.toBeInTheDocument();
  });

  it("shows the POK security footer", async () => {
    renderPage("pay-001");
    await openCardForm();
    expect(screen.getByText(/secured by pok/i)).toBeInTheDocument();
  });

  it("re-confirms with the backend before showing the success state — never trusts the widget alone", async () => {
    const { default: userEvent } = await import("@testing-library/user-event");
    let confirmCalled = false;
    server.use(
      http.post("http://localhost/api/v1/payments/:id/confirm", ({ params }) => {
        confirmCalled = true;
        expect(params.id).toBe("pay-001");
        return HttpResponse.json({ status: "Captured" });
      }),
    );
    renderPage("pay-001");
    const form = await openCardForm();
    await userEvent.click(within(form).getByRole("button", { name: /authorise deposit/i }));

    expect(await screen.findByText(/deposit authorised/i)).toBeInTheDocument();
    expect(confirmCalled).toBe(true);
  });

  it("shows 'Deposit paid' when the backend confirms the card was charged (C-4: charged at booking)", async () => {
    const { default: userEvent } = await import("@testing-library/user-event");
    server.use(
      http.post("http://localhost/api/v1/payments/:id/confirm", () => HttpResponse.json({ status: "Paid" })),
    );
    renderPage("pay-001");
    const form = await openCardForm();
    await userEvent.click(within(form).getByRole("button", { name: /authorise deposit/i }));

    expect(await screen.findByText(/deposit paid/i)).toBeInTheDocument();
    expect(screen.getByText(/your card has been charged/i)).toBeInTheDocument();
    expect(screen.queryByText(/deposit authorised/i)).not.toBeInTheDocument();
  });

  it("shows an error instead of a false success when the backend confirm call fails", async () => {
    const { default: userEvent } = await import("@testing-library/user-event");
    server.use(
      http.post("http://localhost/api/v1/payments/:id/confirm", () =>
        new HttpResponse(null, { status: 500 }),
      ),
    );
    renderPage("pay-001");
    const form = await openCardForm();
    await userEvent.click(within(form).getByRole("button", { name: /authorise deposit/i }));

    expect(await screen.findByText(/couldn't confirm it yet/i)).toBeInTheDocument();
    expect(screen.queryByText(/deposit authorised/i)).not.toBeInTheDocument();
  });

  // ── Legacy ?status=complete (C08) ────────────────────────────────────────────
  // Nothing produces this return any more. It used to render "Deposit paid — your card has been
  // charged" from the URL alone; now it hands over to /payment-result, which asks the server first.

  it("?status=complete claims nothing and hands over to /payment-result for this payment", async () => {
    let secretFetched = false;
    server.use(
      http.get("http://localhost/api/v1/payments/:id/client-token", () => {
        secretFetched = true;
        return HttpResponse.json(SECRET_RESP);
      }),
    );

    renderPage("pay-001", "?status=complete&amount=75.00+EUR");

    expect(await screen.findByTestId("result-page")).toHaveTextContent("/payment-result?payment=pay-001");
    expect(document.body.textContent).not.toMatch(/deposit paid|has been charged/i);
    expect(screen.queryByTestId("pok-checkout-form")).not.toBeInTheDocument();
    expect(secretFetched).toBe(false);
  });

  // ── Capabilities guard ───────────────────────────────────────────────────────

  it("shows an unavailable message instead of the POK form when card payments are unavailable", async () => {
    server.use(
      http.get("http://localhost/api/v1/payments/capabilities", () =>
        HttpResponse.json({ cardPaymentsAvailable: false }),
      ),
    );
    renderPage("pay-001");
    expect(await screen.findByText(/temporarily unavailable for this link/i)).toBeInTheDocument();
    expect(screen.queryByTestId("pok-checkout-form")).not.toBeInTheDocument();
  });

  // CASH-ONLY-STUDIO: the studio stopped taking cards after it made the link.
  it.each(Object.values(CardUnavailableReasons))("%s: says to pay in cash, not that it's temporary", async (reason) => {
    server.use(http.get("http://localhost/api/v1/payments/capabilities", () =>
      HttpResponse.json({ ...CAPABILITIES_AVAILABLE, cardPaymentsAvailable: false, pokEnvironment: null, cardUnavailableReason: reason })));
    renderPage("pay-001");
    expect(await screen.findByText("You can't pay this deposit by card. Pay it in cash at the studio.")).toBeInTheDocument();
    expect(screen.queryByText(/temporarily/i)).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Pay by card" })).not.toBeInTheDocument();
  });

  it("shows no message about cards while it is still asking", async () => {
    server.use(http.get("http://localhost/api/v1/payments/capabilities", async () => {
      await delay("infinite");
      return HttpResponse.json(CAPABILITIES_AVAILABLE);
    }));
    renderPage("pay-001");
    await new Promise((resolve) => setTimeout(resolve, 100));
    expect(screen.getByText(/loading payment details/i)).toBeInTheDocument();
    expect(screen.queryByText(/unavailable|by card/i)).not.toBeInTheDocument();
  });
});

describe("DepositCheckoutPage — lek next to euro (Albanian EUR studios)", () => {
  function clientToken(overrides: Partial<ClientTokenResponse>) {
    server.use(
      http.get("http://localhost/api/v1/payments/:id/client-token", () =>
        HttpResponse.json({ ...SECRET_RESP, ...overrides })),
    );
  }

  it("shows the frozen lek next to the euro amount and the 'charged in euros' line", async () => {
    // 100.50 EUR x 90.74 = 9,119.37 -> frozen as 9,119 ALL when the order was created.
    clientToken({ studioCountryCode: "AL", referenceAmount: 9119, referenceCurrency: "ALL" });
    renderPage("pay-001");
    await openCardForm();

    // Intl puts a no-break space between "ALL" and the number; \s matches it.
    expect(screen.getByText(/^€100\.50 \(ALL\s9,119\)$/)).toBeInTheDocument();
    expect(screen.getByText(/your card is charged in euros\. if your card is in lek, your bank converts it/i))
      .toBeInTheDocument();
  });

  it("shows no lek and no 'charged in euros' line for a studio in Albania that prices in lek", async () => {
    server.use(
      http.get("http://localhost/api/v1/payments/capabilities", () =>
        HttpResponse.json({ ...CAPABILITIES_AVAILABLE, currency: "ALL" })),
    );
    clientToken({ amount: 5000, currency: "ALL", studioCountryCode: "AL" });
    renderPage("pay-001");
    await openCardForm();

    expect(screen.getByText(/^ALL\s5,000$/)).toBeInTheDocument();
    expect(screen.queryByText(/charged in euros/i)).not.toBeInTheDocument();
  });

  it("shows no 'charged in euros' line for a euro studio outside Albania", async () => {
    clientToken({ studioCountryCode: "XK" });
    renderPage("pay-001");
    await openCardForm();

    expect(screen.getByText("€100.50")).toBeInTheDocument();
    expect(screen.queryByText(/charged in euros/i)).not.toBeInTheDocument();
  });
});
