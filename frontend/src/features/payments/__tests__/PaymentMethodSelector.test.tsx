import { describe, it, expect, vi, beforeAll, beforeEach, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within, fireEvent } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { giftCardsApi } from "@/features/gift-cards/giftCardsApi";
import { savedPaymentMethodsApi } from "@/features/saved-payment-methods/savedPaymentMethodsApi";
import { studiosApi } from "@/features/studios/studiosApi";
import { PaymentMethodSelector } from "@/features/payments/components/PaymentMethodSelector";
import { CardUnavailableReasons } from "@/features/payments/payment.types";
import type {
  PaymentResponse,
  PaymentIntentResponse,
  PaymentCapabilitiesResponse,
} from "@/features/payments/payment.types";

// ── POK widget mock ──────────────────────────────────────────────────────────
// GuestCheckoutForm mounts a real card form against POK's servers — mock the whole module.
// usePOK is mocked like the real SDK 2.0.1 hook: it records the order id it was called with and
// returns `order` (null until "loaded"), and captures onSuccess/onError/payByCardToken so tests can
// drive the saved-card 3DS flow by hand (simulating what POK's real step-up modal would do).

const LOADED_ORDER = { finalAmount: 75, currencyCode: "EUR" };

const pokHookState: {
  onSuccess?: () => void;
  onError?: (e: { message?: string }) => void;
  payByCardToken: ReturnType<typeof vi.fn>;
  order: { finalAmount?: number; currencyCode?: string } | null;
  orderIds: string[];
} = { payByCardToken: vi.fn(), order: LOADED_ORDER, orderIds: [] };

vi.mock("@nebula-ltd/pok-payments-js/react", () => ({
  GuestCheckoutForm: (props: { orderId: string; onSuccess?: () => void; onError?: (e: { message?: string }) => void }) => (
    <div data-testid="pok-checkout-form" data-order-id={props.orderId}>
      <button type="button" onClick={() => props.onSuccess?.()}>Authorise deposit</button>
      <button type="button" onClick={() => props.onError?.({ message: "3DS processing failed. Please try again" })}>
        Fail payment
      </button>
    </div>
  ),
  usePOK: (
    orderId: string,
    onSuccess?: () => void,
    onError?: (e: { message?: string }) => void,
  ) => {
    pokHookState.orderIds.push(orderId);
    pokHookState.onSuccess = onSuccess;
    pokHookState.onError = onError;
    return { order: pokHookState.order, payByCardToken: pokHookState.payByCardToken, fetching: false, loading: false };
  },
}));

// ── Seed data ──────────────────────────────────────────────────────────────────

const PAYMENT_ID     = "pay-sel-0001-0000-0000-000000000001";
const APPOINTMENT_ID = "appt-sel-0001";
const AMOUNT         = 75;

const INTENT_RESP: PaymentIntentResponse = {
  paymentId:    PAYMENT_ID,
  clientToken: "order-test-abcdefg",
  status:       "Pending",
};

const CASH_PAYMENT: PaymentResponse = {
  id:                    PAYMENT_ID,
  appointmentId:         APPOINTMENT_ID,
  amount:                AMOUNT,
  status:                "CashPending",
  method:                "Cash",
  providerReferenceId: null,
  clientToken:          null,
  cashNote:              null,
  paidAt:                null,
  clientName:            "",
  appointmentDate:       null,
  currency:              "EUR",
};

const CAPABILITIES_AVAILABLE: PaymentCapabilitiesResponse = {
  cardPaymentsAvailable: true, pokEnvironment: "staging", currency: "EUR", cardUnavailableReason: null,
  savedCardsAvailable: false,
};

const SAVED_METHOD = {
  id: "spm-001", cardBrand: "Visa", maskedPan: "**** 4242",
  expiryMonth: "12", expiryYear: "2030", isDefault: true, createdAt: "2024-01-01T00:00:00Z",
};

const SETUP_PENDING = {
  paymentId: PAYMENT_ID, status: "Pending", orderId: "order-saved-abc",
  cardTokenId: "card-abc", payerAuthSetupReferenceId: "ref-1",
  deviceDataCollection: { url: "https://ddc.test/collect", accessToken: "ddc-token" },
};

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  http.post(
    "http://localhost/api/v1/payments/deposit",
    () => HttpResponse.json(INTENT_RESP),
  ),
  http.post(
    "http://localhost/api/v1/payments/cash",
    () => HttpResponse.json(CASH_PAYMENT),
  ),
  http.get(
    "http://localhost/api/v1/payments/capabilities",
    () => HttpResponse.json(CAPABILITIES_AVAILABLE),
  ),
  http.get(
    "http://localhost/api/v1/saved-payment-methods",
    () => HttpResponse.json([]),
  ),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => {
  server.resetHandlers();
  cleanup();
  pokHookState.payByCardToken.mockClear();
  pokHookState.onSuccess = undefined;
  pokHookState.onError = undefined;
  pokHookState.order = LOADED_ORDER;
  pokHookState.orderIds = [];
});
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
      [paymentsApi.reducerPath]: paymentsApi.reducer,
      [giftCardsApi.reducerPath]: giftCardsApi.reducer,
      [savedPaymentMethodsApi.reducerPath]: savedPaymentMethodsApi.reducer,
      [studiosApi.reducerPath]: studiosApi.reducer,
    },
    middleware: (gd) => gd().concat(
      paymentsApi.middleware, giftCardsApi.middleware, savedPaymentMethodsApi.middleware, studiosApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "client@test.com" }, token: "fake", tenantId: "t1", role: "Client" } as any,
    },
  });
}

function renderSelector(
  onSuccess = vi.fn(),
  onError   = vi.fn(),
  cardPaymentOpensAt: string | null = null,
) {
  const store = makeStore();
  const tree = () => (
    <Provider store={store}>
      <PaymentMethodSelector
        appointmentId={APPOINTMENT_ID}
        amount={AMOUNT}
        onSuccess={onSuccess}
        onError={onError}
        cardPaymentOpensAt={cardPaymentOpensAt}
      />
    </Provider>
  );
  const utils = render(tree());
  return { rerender: () => utils.rerender(tree()), store, container: utils.container };
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("PaymentMethodSelector", () => {
  it("renders card tab by default", async () => {
    renderSelector();
    expect(await screen.findByRole("button", { name: /card/i })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /cash/i })).toBeInTheDocument();
  });

  // RUN16 (counsel 5.10): POK's form sends data to third parties as soon as it loads, so it loads only on the payer's
  // click, under the signed pack's line, verbatim.
  // C-3 (a): no gift card can be bought, so no code exists to type in. The payment tabs are unaffected.
  it("has no gift card code box while gift cards aren't sold online", async () => {
    renderSelector();
    await openCardForm();
    expect(screen.queryByLabelText(/gift card code/i)).not.toBeInTheDocument();
  });

  it("shows the gift card code box once they are sold online", async () => {
    server.use(http.get("http://localhost/api/v1/payments/capabilities", () =>
      HttpResponse.json({ ...CAPABILITIES_AVAILABLE, giftCardAndPackageSalesAvailable: true })));
    renderSelector();
    expect(await screen.findByLabelText(/gift card code/i)).toBeInTheDocument();
  });

  it("doesn't load POK's card form until the payer clicks Pay by card, with POK's line above the button", async () => {
    renderSelector();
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

  it("card tab creates the deposit intent and shows the POK checkout widget", async () => {
    renderSelector();

    const form = await openCardForm();
    expect(form).toBeInTheDocument();
    expect(form.dataset.orderId).toBe("order-test-abcdefg");
    expect(within(form).getByRole("button", { name: /authorise deposit/i })).toBeInTheDocument();
    expect(screen.getByText(/your card is charged now/i)).toBeInTheDocument();
  });

  // C-11 production test (28 Oct 2026): POK's card form doesn't show what it will charge.
  it("card tab shows the amount the server will charge, above the card form", async () => {
    server.use(
      http.post("http://localhost/api/v1/payments/deposit", () =>
        HttpResponse.json({ ...INTENT_RESP, amount: 100, currency: "ALL" })),
    );
    renderSelector();

    await openCardForm();
    const row = screen.getByText("Amount to pay").parentElement!;
    expect(row).toHaveTextContent(/100/);
    expect(row).toHaveTextContent(/ALL|L/);
  });

  it("card tab shows no amount line when the server sends none", async () => {
    renderSelector();
    await openCardForm();
    expect(screen.queryByText("Amount to pay")).not.toBeInTheDocument();
  });

  it("card tab shows loading state before the intent is ready", () => {
    server.use(
      http.post(
        "http://localhost/api/v1/payments/deposit",
        async () => {
          await new Promise((r) => setTimeout(r, 50_000));
          return HttpResponse.json(INTENT_RESP);
        },
      ),
    );

    renderSelector();

    expect(screen.queryByTestId("pok-checkout-form")).not.toBeInTheDocument();
    expect(screen.getByText(/preparing payment form/i)).toBeInTheDocument();
  });

  it("card tab shows server message when intent creation fails", async () => {
    server.use(
      http.post("http://localhost/api/v1/payments/deposit", () =>
        HttpResponse.json(
          { status: 422, message: "This appointment does not require a deposit." },
          { status: 422 },
        ),
      ),
    );

    renderSelector();

    expect(
      await screen.findByText(/does not require a deposit/i),
    ).toBeInTheDocument();
  });

  it("widget onSuccess re-confirms the deposit with the backend before calling onSuccess", async () => {
    const user      = userEvent.setup();
    const onSuccess = vi.fn();
    let depositCalls = 0;
    server.use(
      http.post("http://localhost/api/v1/payments/deposit", () => {
        depositCalls += 1;
        return HttpResponse.json({ ...INTENT_RESP, status: depositCalls > 1 ? "Captured" : "Pending" });
      }),
    );
    renderSelector(onSuccess);

    const form = await openCardForm();
    await user.click(within(form).getByRole("button", { name: /authorise deposit/i }));

    await vi.waitFor(() => {
      expect(onSuccess).toHaveBeenCalledExactlyOnceWith("card");
    });
    // Once on tab open, once more from the widget's onSuccess re-confirm — never trusts the
    // client-side callback alone (ADR-0001).
    expect(depositCalls).toBe(2);
  });

  it("widget onError replaces the form with a plain message and hides the 'charged now' note", async () => {
    const user    = userEvent.setup();
    const onError = vi.fn();
    renderSelector(vi.fn(), onError);

    const form = await openCardForm();
    await user.click(within(form).getByRole("button", { name: /fail payment/i }));

    const alert = await screen.findByRole("alert");
    expect(alert).toHaveTextContent("Your bank couldn't verify this card. Try again, or use a different card.");
    expect(alert).toHaveTextContent(/nothing was charged/i);
    expect(onError).toHaveBeenCalledExactlyOnceWith(
      "Your bank couldn't verify this card. Try again, or use a different card.",
    );
    expect(screen.queryByTestId("pok-checkout-form")).not.toBeInTheDocument();
    expect(screen.queryByText(/charged now/i)).not.toBeInTheDocument();
  });

  it("Try again re-checks the deposit, then shows a fresh card form when it's still unpaid", async () => {
    const user = userEvent.setup();
    let depositCalls = 0;
    server.use(
      http.post("http://localhost/api/v1/payments/deposit", () => {
        depositCalls += 1;
        return HttpResponse.json(INTENT_RESP);
      }),
    );
    renderSelector();

    const form = await openCardForm();
    await user.click(within(form).getByRole("button", { name: /fail payment/i }));
    await user.click(await screen.findByRole("button", { name: /try again/i }));

    // RUN16: the payer already clicked "Pay by card"; a retry brings the form straight back.
    expect(await screen.findByTestId("pok-checkout-form")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Pay by card" })).not.toBeInTheDocument();
    expect(screen.getByText(/charged now/i)).toBeInTheDocument();
    expect(screen.queryByRole("alert")).not.toBeInTheDocument();
    expect(depositCalls).toBe(2);
  });

  it("Try again reports success instead of a second payment when the deposit turns out authorised", async () => {
    const user      = userEvent.setup();
    const onSuccess = vi.fn();
    let depositCalls = 0;
    server.use(
      http.post("http://localhost/api/v1/payments/deposit", () => {
        depositCalls += 1;
        return HttpResponse.json({ ...INTENT_RESP, status: depositCalls > 1 ? "Captured" : "Pending" });
      }),
    );
    renderSelector(onSuccess);

    const form = await openCardForm();
    await user.click(within(form).getByRole("button", { name: /fail payment/i }));
    await user.click(await screen.findByRole("button", { name: /try again/i }));

    await vi.waitFor(() => expect(onSuccess).toHaveBeenCalledExactlyOnceWith("card"));
  });

  it("switches to cash tab on click", async () => {
    const user = userEvent.setup();
    renderSelector();

    await user.click(await screen.findByRole("button", { name: /cash/i }));

    expect(screen.getByText(/pay at the studio/i)).toBeInTheDocument();
  });

  it("cash tab shows 'pay at studio' info panel with amount", async () => {
    const user = userEvent.setup();
    renderSelector();

    await user.click(await screen.findByRole("button", { name: /cash/i }));

    expect(screen.getByText("€75")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /confirm.*cash/i })).toBeInTheDocument();
  });

  it("cash tab confirm button calls declareCashDeposit and triggers onSuccess with cash", async () => {
    const user      = userEvent.setup();
    const onSuccess = vi.fn();
    renderSelector(onSuccess);

    await user.click(await screen.findByRole("button", { name: /cash/i }));
    await user.click(screen.getByRole("button", { name: /confirm.*cash/i }));

    await vi.waitFor(() => {
      expect(onSuccess).toHaveBeenCalledExactlyOnceWith("cash");
    });
  });

  it("cash tab calls onError when declareCashDeposit mutation fails", async () => {
    const user    = userEvent.setup();
    const onError = vi.fn();

    server.use(
      http.post("http://localhost/api/v1/payments/cash", () =>
        new HttpResponse(null, { status: 422 }),
      ),
    );

    renderSelector(vi.fn(), onError);

    await user.click(await screen.findByRole("button", { name: /cash/i }));
    await user.click(screen.getByRole("button", { name: /confirm.*cash/i }));

    await vi.waitFor(() => {
      expect(onError).toHaveBeenCalledOnce();
    });
  });

  it("shows 'temporarily unavailable' and never creates a deposit intent when capabilities say card is unavailable", async () => {
    let depositRequested = false;
    server.use(
      http.get("http://localhost/api/v1/payments/capabilities", () =>
        HttpResponse.json({ cardPaymentsAvailable: false }),
      ),
      http.post("http://localhost/api/v1/payments/deposit", () => {
        depositRequested = true;
        return HttpResponse.json(INTENT_RESP);
      }),
    );

    renderSelector();

    expect(await screen.findByText(/temporarily unavailable/i)).toBeInTheDocument();
    expect(screen.queryByTestId("pok-checkout-form")).not.toBeInTheDocument();
    expect(depositRequested).toBe(false);
  });

  it("hides Card entirely and shows cash-only copy when the provider doesn't support the studio's currency", async () => {
    let depositRequested = false;
    server.use(
      http.get("http://localhost/api/v1/payments/capabilities", () =>
        HttpResponse.json({
          cardPaymentsAvailable: false, pokEnvironment: null,
          currency: "ALL", cardUnavailableReason: "provider_unsupported_currency",
        }),
      ),
      http.post("http://localhost/api/v1/payments/deposit", () => {
        depositRequested = true;
        return HttpResponse.json(INTENT_RESP);
      }),
    );

    renderSelector();

    expect(
      await screen.findByText(/card payments aren't available in ALL for this studio yet/i),
    ).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^card$/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /saved card/i })).not.toBeInTheDocument();
    expect(screen.getByText(/pay at the studio/i)).toBeInTheDocument();
    expect(depositRequested).toBe(false);
  });

  it("with saved cards switched off, shows no Saved card tab and never fetches saved cards, even if some exist", async () => {
    // C-9: Payments:SavedCardsEnabled off (the default) — CAPABILITIES_AVAILABLE has savedCardsAvailable: false.
    let savedMethodsRequested = false;
    server.use(
      http.get("http://localhost/api/v1/saved-payment-methods", () => {
        savedMethodsRequested = true;
        return HttpResponse.json([SAVED_METHOD]);
      }),
    );

    renderSelector();

    expect(await openCardForm()).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^card$/i })).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /saved card/i })).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /new card/i })).not.toBeInTheDocument();
    expect(savedMethodsRequested).toBe(false);
  });

  describe("saved card tab", () => {
    beforeEach(() => {
      server.use(
        http.get("http://localhost/api/v1/payments/capabilities", () =>
          HttpResponse.json({ ...CAPABILITIES_AVAILABLE, savedCardsAvailable: true }),
        ),
        http.get("http://localhost/api/v1/saved-payment-methods", () => HttpResponse.json([SAVED_METHOD])),
      );
    });

    it("defaults to the saved-card tab when the client has a saved card", async () => {
      renderSelector();

      expect(await screen.findByText(/visa.*4242/i)).toBeInTheDocument();
      expect(screen.getByRole("button", { name: /saved card/i })).toBeInTheDocument();
      expect(screen.getByRole("button", { name: /new card/i })).toBeInTheDocument();
    });

    // Counsel 5.10: this click is what contacts POK, so the same line stands above it. No extra click.
    it("shows POK's line above Pay with this card, and contacts nothing before that click", async () => {
      renderSelector();
      const button = await screen.findByRole("button", { name: /pay with this card/i });
      const notice = screen.getByText(
        "The card form is provided by POK. Opening it shares technical data with POK and its payment providers.",
      );
      expect(notice.compareDocumentPosition(button) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
      expect(pokHookState.payByCardToken).not.toHaveBeenCalled();
    });

    it("a setup without POK's device data never reaches the SDK: the person is told to try again", async () => {
      // SDK 2.1.2 rejects a saved-card payload without deviceDataCollection, so the app stops before calling it.
      const user = userEvent.setup();
      const onError = vi.fn();
      server.use(
        http.post("http://localhost/api/v1/payments/deposit/pay-with-saved-card", () =>
          HttpResponse.json({ ...SETUP_PENDING, deviceDataCollection: null }),
        ),
      );

      renderSelector(vi.fn(), onError);
      await screen.findByText(/visa.*4242/i);
      await user.click(screen.getByRole("button", { name: /pay with this card/i }));

      await vi.waitFor(() =>
        expect(onError).toHaveBeenCalledWith("Could not start the payment verification step. Please try again."));
      expect(pokHookState.payByCardToken).not.toHaveBeenCalled();
      expect(screen.queryByText(/verifying your card/i)).toBeNull();
    });

    it("selecting Pay sets up the 3DS challenge, and completing it re-confirms before calling onSuccess", async () => {
      const user = userEvent.setup();
      const onSuccess = vi.fn();
      let depositCalls = 0;
      server.use(
        http.post("http://localhost/api/v1/payments/deposit/pay-with-saved-card", () =>
          HttpResponse.json(SETUP_PENDING),
        ),
        http.post("http://localhost/api/v1/payments/deposit", () => {
          depositCalls += 1;
          return HttpResponse.json({ ...INTENT_RESP, status: "Captured" });
        }),
      );

      renderSelector(onSuccess);
      await screen.findByText(/visa.*4242/i);
      await user.click(screen.getByRole("button", { name: /pay with this card/i }));

      await vi.waitFor(() => {
        expect(pokHookState.payByCardToken).toHaveBeenCalledWith(
          // SDK 2.1.2: the device data is part of the payload, never left out.
          {
            creditDebitCard: { id: "card-abc" },
            payerAuthSetupReferenceId: "ref-1",
            deviceDataCollection: { url: "https://ddc.test/collect", accessToken: "ddc-token" },
          },
        );
      });

      // Simulate POK's step-up modal completing successfully.
      pokHookState.onSuccess?.();

      await vi.waitFor(() => {
        expect(onSuccess).toHaveBeenCalledExactlyOnceWith("card");
      });
      expect(depositCalls).toBe(1);
    });

    it("mounts usePOK only with the real order id, never an empty one", async () => {
      const user = userEvent.setup();
      server.use(
        http.post("http://localhost/api/v1/payments/deposit/pay-with-saved-card", () =>
          HttpResponse.json(SETUP_PENDING),
        ),
      );

      renderSelector();
      await screen.findByText(/visa.*4242/i);
      expect(pokHookState.orderIds).toEqual([]);

      await user.click(screen.getByRole("button", { name: /pay with this card/i }));

      await vi.waitFor(() => expect(pokHookState.payByCardToken).toHaveBeenCalledOnce());
      expect(new Set(pokHookState.orderIds)).toEqual(new Set(["order-saved-abc"]));
    });

    it("waits for POK to load the order before starting the 3DS check", async () => {
      const user = userEvent.setup();
      pokHookState.order = null;
      server.use(
        http.post("http://localhost/api/v1/payments/deposit/pay-with-saved-card", () =>
          HttpResponse.json(SETUP_PENDING),
        ),
      );

      const { rerender } = renderSelector();
      await screen.findByText(/visa.*4242/i);
      await user.click(screen.getByRole("button", { name: /pay with this card/i }));

      expect(await screen.findByText(/verifying your card/i)).toBeInTheDocument();
      expect(pokHookState.payByCardToken).not.toHaveBeenCalled();

      pokHookState.order = LOADED_ORDER;
      rerender();

      await vi.waitFor(() => expect(pokHookState.payByCardToken).toHaveBeenCalledOnce());
    });

    it("already-settled response skips the 3DS setup and reports success directly", async () => {
      const user = userEvent.setup();
      const onSuccess = vi.fn();
      server.use(
        http.post("http://localhost/api/v1/payments/deposit/pay-with-saved-card", () =>
          HttpResponse.json({ ...SETUP_PENDING, status: "Paid", orderId: null, cardTokenId: null, payerAuthSetupReferenceId: null }),
        ),
      );

      renderSelector(onSuccess);
      await screen.findByText(/visa.*4242/i);
      await user.click(screen.getByRole("button", { name: /pay with this card/i }));

      await vi.waitFor(() => {
        expect(onSuccess).toHaveBeenCalledExactlyOnceWith("card");
      });
      expect(pokHookState.payByCardToken).not.toHaveBeenCalled();
    });

    it("POK challenge failure calls onError", async () => {
      const user = userEvent.setup();
      const onError = vi.fn();
      server.use(
        http.post("http://localhost/api/v1/payments/deposit/pay-with-saved-card", () =>
          HttpResponse.json(SETUP_PENDING),
        ),
      );

      renderSelector(vi.fn(), onError);
      await screen.findByText(/visa.*4242/i);
      await user.click(screen.getByRole("button", { name: /pay with this card/i }));

      await vi.waitFor(() => expect(pokHookState.onError).toBeDefined());
      pokHookState.onError?.({ message: "Card declined." });

      await vi.waitFor(() => {
        expect(onError).toHaveBeenCalledWith("The card payment didn't go through. Try again, or use a different card.");
      });
    });

    it("switching to New card tab shows the GuestCheckoutForm widget instead", async () => {
      const user = userEvent.setup();
      renderSelector();

      await screen.findByText(/visa.*4242/i);
      await user.click(screen.getByRole("button", { name: /new card/i }));

      expect(await openCardForm()).toBeInTheDocument();
    });
  });
});

// Every new studio starts without POK. Its clients read "Card payments are temporarily unavailable" in red, on an open
// Card tab, while Help promised them cash only.
describe("PaymentMethodSelector: a studio that takes no cards (CASH-ONLY-STUDIO, 25 Dec 2026)", () => {
  const capabilitiesAnswer = (patch: Partial<PaymentCapabilitiesResponse>) =>
    http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json({ ...CAPABILITIES_AVAILABLE, ...patch }));
  const noCards = (reason: string): Partial<PaymentCapabilitiesResponse> =>
    ({ cardPaymentsAvailable: false, pokEnvironment: null, cardUnavailableReason: reason });

  it.each([
    [CardUnavailableReasons.ProviderNotConnected, false],
    [CardUnavailableReasons.ProviderDisabled, false],
    // The server never sends this pair; the page mustn't depend on that.
    [CardUnavailableReasons.ProviderNotConnected, true],
  ])("%s (saved cards on: %s): the cash panel at once, no tabs, no word about cards, no card order", async (reason, savedCardsAvailable) => {
    let depositRequested = false;
    server.use(
      capabilitiesAnswer({ ...noCards(reason), savedCardsAvailable }),
      http.get("http://localhost/api/v1/saved-payment-methods", () => HttpResponse.json([SAVED_METHOD])),
      http.post("http://localhost/api/v1/payments/deposit", () => {
        depositRequested = true;
        return HttpResponse.json(INTENT_RESP);
      }),
    );
    const { container } = renderSelector();

    expect(await screen.findByText("Pay at the studio")).toBeInTheDocument();
    expect(container).toHaveTextContent("in cash when you arrive. Your booking will be held");
    expect(screen.getAllByRole("button").map((b) => b.textContent)).toEqual(["Confirm — I'll pay cash at the studio"]);
    await new Promise((resolve) => setTimeout(resolve, 50));
    expect(container).not.toHaveTextContent(/card|unavailable/i);
    expect(depositRequested).toBe(false);
  });

  it("shows the loading line and no tab until the studio's answer is there", async () => {
    let answer: () => void = () => undefined;
    const waiting = new Promise<void>((resolve) => { answer = resolve; });
    server.use(http.get("http://localhost/api/v1/payments/capabilities", async () => {
      await waiting;
      return HttpResponse.json({ ...CAPABILITIES_AVAILABLE, ...noCards(CardUnavailableReasons.ProviderNotConnected) });
    }));
    renderSelector();

    expect(screen.getByText(/preparing payment form/i)).toBeInTheDocument();
    expect(screen.queryByRole("button")).not.toBeInTheDocument();
    answer();
    expect(await screen.findByText("Pay at the studio")).toBeInTheDocument();
  });

  it("if the answer can't be loaded, the tabs stay and the card tab points to cash", async () => {
    let requests = 0;
    server.use(http.get("http://localhost/api/v1/payments/capabilities", () => {
      requests++;
      return new HttpResponse(null, { status: 500 });
    }));
    renderSelector();

    expect(await screen.findByText("Card payments are temporarily unavailable. Pay in cash instead, or contact the studio.")).toBeInTheDocument();
    // The card tab asks once more as it opens. It must not go on asking.
    const settled = requests;
    await new Promise((resolve) => setTimeout(resolve, 200));
    expect(requests).toBe(settled);
    expect(requests).toBeLessThanOrEqual(3);
    fireEvent.click(screen.getByRole("button", { name: /^cash$/i }));
    expect(screen.getByText("Pay at the studio")).toBeInTheDocument();
  });

  it("a studio that loses its connection while this is open: the tabs stay and the card tab says so", async () => {
    const { store } = renderSelector();
    await openCardForm();

    server.use(capabilitiesAnswer(noCards(CardUnavailableReasons.ProviderNotConnected)));
    store.dispatch(paymentsApi.util.invalidateTags(["Payment"]));

    expect(await screen.findByText(/temporarily unavailable\. pay in cash instead/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /^cash$/i })).toBeInTheDocument();
  });
});

describe("PaymentMethodSelector: card payment not open yet (2 Dec 2026)", () => {
  // 50 days before the appointment; POK refuses refunds after 55 days, so no card order is made before then.
  const OPENS_AT = "2027-07-27T10:00:00.000Z";

  it("offers cash only, says when card opens in the studio's calendar, and asks for no card order", async () => {
    let depositRequested = false;
    server.use(
      http.post("http://localhost/api/v1/payments/deposit", () => {
        depositRequested = true;
        return HttpResponse.json(INTENT_RESP);
      }),
      http.get("http://localhost/api/v1/studios/me", () => HttpResponse.json({ id: "s1", timezone: "Europe/Tirane" })),
    );

    renderSelector(vi.fn(), vi.fn(), OPENS_AT);

    expect(await screen.findByText(/card payment for this booking opens on tue,? 27 july 2027.*pay the deposit in cash/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /^card$/i })).not.toBeInTheDocument();
    expect(screen.getByText(/pay at the studio/i)).toBeInTheDocument();
    expect(depositRequested).toBe(false);
  });

  it("at a studio without card, says nothing about card opening later", async () => {
    server.use(
      http.get("http://localhost/api/v1/payments/capabilities", () =>
        HttpResponse.json({ ...CAPABILITIES_AVAILABLE, cardPaymentsAvailable: false, pokEnvironment: null,
          cardUnavailableReason: CardUnavailableReasons.ProviderNotConnected })),
    );

    renderSelector(vi.fn(), vi.fn(), OPENS_AT);

    expect(await screen.findByText("Pay at the studio")).toBeInTheDocument();
    expect(screen.queryByText(/card payment for this booking opens/i)).not.toBeInTheDocument();
  });
});
