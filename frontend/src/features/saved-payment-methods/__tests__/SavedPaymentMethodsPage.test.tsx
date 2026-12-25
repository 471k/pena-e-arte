import { describe, it, expect, vi, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { Toaster } from "sonner";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { savedPaymentMethodsApi } from "@/features/saved-payment-methods/savedPaymentMethodsApi";
import { SavedPaymentMethodsPage } from "@/features/saved-payment-methods/components/SavedPaymentMethodsPage";
import type { PaymentCapabilitiesResponse } from "@/features/payments/payment.types";
import type { SavedPaymentMethodResponse } from "@/features/saved-payment-methods/savedPaymentMethod.types";

// ── POK widget mock ──────────────────────────────────────────────────────────

vi.mock("@nebula-ltd/pok-payments-js/react", () => ({
  AddCardForm: (props: {
    buttonTitle?: string;
    onSuccess?: (data: unknown) => void;
    onError?: (e: { message?: string }) => void;
  }) => (
    <div data-testid="add-card-form">
      <button
        type="button"
        onClick={() =>
          props.onSuccess?.({
            csFlexCard: { jwe: "jwe-value" },
            securityCode: "123",
            billingInfo: {
              firstName: "Jamie", lastName: "Client", email: "jamie@test.com",
              countryCode: "AL", administrativeArea: "Tirana", locality: "Tirana",
              address1: "Rr. Myslym Shyri 10", postalCode: "1001", phoneNumber: "+355691234567",
            },
          })
        }
      >
        {props.buttonTitle ?? "Save card"}
      </button>
      <button type="button" onClick={() => props.onError?.({ message: "Card rejected." })}>
        Trigger error
      </button>
    </div>
  ),
}));

// ── Seed data ──────────────────────────────────────────────────────────────────

const METHOD_1: SavedPaymentMethodResponse = {
  id: "spm-001", cardBrand: "Visa", maskedPan: "**** 4242",
  expiryMonth: "12", expiryYear: "2030", isDefault: true, createdAt: "2024-01-01T00:00:00Z",
};

const METHOD_2: SavedPaymentMethodResponse = {
  id: "spm-002", cardBrand: "Mastercard", maskedPan: "**** 1111",
  expiryMonth: "6", expiryYear: "2028", isDefault: false, createdAt: "2024-02-01T00:00:00Z",
};

// Saved cards switched on (Payments:SavedCardsEnabled), as in production since 31 Oct 2026.
const CAPABILITIES_AVAILABLE: PaymentCapabilitiesResponse = {
  cardPaymentsAvailable: true, pokEnvironment: "staging", currency: "EUR", cardUnavailableReason: null,
  savedCardsAvailable: true,
};

// Card payments on, saving cards off: what a deployment without the C-9 switch shows.
const CAPABILITIES_SAVED_CARDS_OFF: PaymentCapabilitiesResponse = { ...CAPABILITIES_AVAILABLE, savedCardsAvailable: false };

// ── MSW server ─────────────────────────────────────────────────────────────────

const server = setupServer(
  http.get("http://localhost/api/v1/saved-payment-methods", () => HttpResponse.json([METHOD_1, METHOD_2])),
  http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json(CAPABILITIES_AVAILABLE)),
  http.post("http://localhost/api/v1/saved-payment-methods", () => HttpResponse.json(METHOD_1, { status: 201 })),
  http.delete("http://localhost/api/v1/saved-payment-methods/:id", () => new HttpResponse(null, { status: 204 })),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

// ── Helpers ────────────────────────────────────────────────────────────────────

function makeStore(tenantId: string | null = "t1") {
  return configureStore({
    reducer: {
      auth: authReducer,
      [savedPaymentMethodsApi.reducerPath]: savedPaymentMethodsApi.reducer,
      [paymentsApi.reducerPath]: paymentsApi.reducer,
    },
    middleware: (gd) => gd().concat(savedPaymentMethodsApi.middleware, paymentsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "client@test.com" }, token: "fake", tenantId, role: "Client" } as any,
    },
  });
}

function renderPage(tenantId: string | null = "t1") {
  render(
    <Provider store={makeStore(tenantId)}>
      <MemoryRouter>
        <Toaster />
        <SavedPaymentMethodsPage />
      </MemoryRouter>
    </Provider>,
  );
}

/** Counsel 5.10: POK's form loads only after this click. */
async function openForm(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole("button", { name: "Add a card" }));
}

// ── Tests ──────────────────────────────────────────────────────────────────────

describe("SavedPaymentMethodsPage", () => {
  it("renders the Payment Methods header", () => {
    renderPage();
    expect(screen.getByText("Payment Methods")).toBeInTheDocument();
  });

  it("lists each saved card with brand, masked PAN, and expiry", async () => {
    renderPage();
    expect(await screen.findByText(/visa.*4242/i)).toBeInTheDocument();
    expect(screen.getByText(/mastercard.*1111/i)).toBeInTheDocument();
    expect(screen.getByText(/expires 12\/2030/i)).toBeInTheDocument();
  });

  it("shows a Default badge only on the default card", async () => {
    renderPage();
    await screen.findByText(/visa.*4242/i);
    expect(screen.getAllByText("Default")).toHaveLength(1);
  });

  it("shows empty state when there are no saved cards", async () => {
    server.use(http.get("http://localhost/api/v1/saved-payment-methods", () => HttpResponse.json([])));
    renderPage();
    expect(await screen.findByText("No saved cards yet. Add one below to speed up checkout next time.")).toBeInTheDocument();
  });

  // Counsel 5.10: POK's form contacts POK and third parties as soon as it loads, so it loads only on the client's click,
  // under the signed pack's line, verbatim.
  it("doesn't mount the AddCardForm widget until Add a card is clicked, with POK's line above the button", async () => {
    const user = userEvent.setup();
    renderPage();
    const button = await screen.findByRole("button", { name: "Add a card" });
    const notice = screen.getByText(
      "The card form is provided by POK. Opening it shares technical data with POK and its payment providers.",
    );
    expect(notice.compareDocumentPosition(button) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy();
    expect(screen.getByRole("heading", { level: 2, name: "Add a card" })).toBeInTheDocument();
    expect(screen.queryByTestId("add-card-form")).not.toBeInTheDocument();

    await user.click(button);

    expect(screen.getByTestId("add-card-form")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Add a card" })).not.toBeInTheDocument();
    // The clicked button is gone: the focus is on what opened, not lost on <body>.
    expect(screen.getByRole("group", { name: "Card form" })).toHaveFocus();
  });

  it("a second card needs no second click: the form stays open after a card is saved", async () => {
    const user = userEvent.setup();
    let saves = 0;
    server.use(http.post("http://localhost/api/v1/saved-payment-methods", () => {
      saves += 1;
      return HttpResponse.json(METHOD_1, { status: 201 });
    }));
    renderPage();
    await openForm(user);
    await user.click(screen.getByRole("button", { name: /save card/i }));
    await screen.findByText("Card saved.");

    expect(screen.queryByRole("button", { name: "Add a card" })).not.toBeInTheDocument();
    await user.click(await screen.findByRole("button", { name: /save card/i }));
    await waitFor(() => expect(saves).toBe(2));
  });

  it("shows 'saving cards isn't available yet' instead of the form when capabilities say cards are unavailable", async () => {
    server.use(
      http.get("http://localhost/api/v1/payments/capabilities", () =>
        HttpResponse.json({ cardPaymentsAvailable: false, pokEnvironment: null }),
      ),
    );
    renderPage();
    expect(await screen.findByText(/saving cards isn't available yet/i)).toBeInTheDocument();
    expect(screen.queryByTestId("add-card-form")).not.toBeInTheDocument();
  });

  // CASH-ONLY-STUDIO: "You can pay with a card or in cash" isn't true at a studio that takes no cards.
  it.each(["provider_not_connected", "provider_disabled"])("%s: doesn't promise that you can pay by card", async (reason) => {
    server.use(
      http.get("http://localhost/api/v1/payments/capabilities", () =>
        HttpResponse.json({ cardPaymentsAvailable: false, pokEnvironment: null, cardUnavailableReason: reason })),
    );
    renderPage();
    expect(await screen.findByText("This studio takes deposits in cash, so there's no card to save.")).toBeInTheDocument();
    expect(screen.queryByText(/pay with a card/i)).not.toBeInTheDocument();
  });

  describe("with saved cards switched off (C-9)", () => {
    function switchOff() {
      server.use(
        http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json(CAPABILITIES_SAVED_CARDS_OFF)),
      );
    }

    it("shows the 'isn't available yet' line instead of the Add a card section", async () => {
      switchOff();
      renderPage();

      expect(await screen.findByText(/saving cards isn't available yet/i)).toBeInTheDocument();
      expect(screen.queryByText("Add a card")).not.toBeInTheDocument();
      expect(screen.queryByTestId("add-card-form")).not.toBeInTheDocument();
    });

    it("still lists and removes a card saved earlier", async () => {
      const user = userEvent.setup();
      switchOff();
      renderPage();

      await screen.findByText(/visa.*4242/i);
      await user.click(screen.getAllByRole("button", { name: /remove/i })[0]);

      expect(await screen.findByText("Card removed.")).toBeInTheDocument();
    });

    it("with no saved cards shows only the one line, not the 'add one below' empty state", async () => {
      switchOff();
      server.use(http.get("http://localhost/api/v1/saved-payment-methods", () => HttpResponse.json([])));
      renderPage();

      expect(await screen.findByText(/saving cards isn't available yet/i)).toBeInTheDocument();
      expect(screen.queryByText(/no saved cards yet/i)).not.toBeInTheDocument();
    });

    it("keeps the loading and error states of the list", async () => {
      switchOff();
      server.use(
        http.get("http://localhost/api/v1/saved-payment-methods", () => new HttpResponse(null, { status: 500 })),
      );
      renderPage();

      expect(screen.getByLabelText("Loading saved payment methods")).toBeInTheDocument();
      expect(await screen.findByText("Failed to load saved payment methods.")).toBeInTheDocument();
    });
  });

  it("saving a card calls addSavedPaymentMethod with the widget's payload and shows a success toast", async () => {
    const user = userEvent.setup();
    let capturedBody: Record<string, unknown> | undefined;
    server.use(
      http.post("http://localhost/api/v1/saved-payment-methods", async ({ request }) => {
        capturedBody = (await request.json()) as Record<string, unknown>;
        return HttpResponse.json(METHOD_1, { status: 201 });
      }),
    );

    renderPage();
    await openForm(user);
    await user.click(await screen.findByRole("button", { name: /save card/i }));

    expect(await screen.findByText("Card saved.")).toBeInTheDocument();
    expect(capturedBody?.jwe).toBe("jwe-value");
    expect(capturedBody?.securityCode).toBe("123");
    expect(capturedBody?.email).toBe("jamie@test.com");
    expect(capturedBody?.address1).toBe("Rr. Myslym Shyri 10");
  });

  it("saving a card that is already on file says so instead of 'Card saved.'", async () => {
    const user = userEvent.setup();
    server.use(
      http.post("http://localhost/api/v1/saved-payment-methods", () =>
        HttpResponse.json({ ...METHOD_1, alreadySaved: true }, { status: 200 }),
      ),
    );

    renderPage();
    await openForm(user);
    await user.click(await screen.findByRole("button", { name: /save card/i }));

    expect(
      await screen.findByText("This card is already saved — no second copy was added."),
    ).toBeInTheDocument();
    expect(screen.queryByText("Card saved.")).not.toBeInTheDocument();
  });

  it("shows an error toast when saving a card fails", async () => {
    const user = userEvent.setup();
    server.use(
      http.post("http://localhost/api/v1/saved-payment-methods", () =>
        HttpResponse.json({ message: "error" }, { status: 500 }),
      ),
    );

    renderPage();
    await openForm(user);
    await user.click(await screen.findByRole("button", { name: /save card/i }));

    expect(await screen.findByText("Failed to save card. Please try again.")).toBeInTheDocument();
  });

  it("shows the widget's own error message when AddCardForm reports an error", async () => {
    const user = userEvent.setup();
    renderPage();
    await openForm(user);
    await user.click(await screen.findByRole("button", { name: /trigger error/i }));

    expect(await screen.findByText("Card rejected.")).toBeInTheDocument();
  });

  it("removing a card calls deleteSavedPaymentMethod and shows a success toast", async () => {
    const user = userEvent.setup();
    renderPage();
    await screen.findByText(/visa.*4242/i);

    const removeButtons = screen.getAllByRole("button", { name: /remove/i });
    await user.click(removeButtons[0]);

    expect(await screen.findByText("Card removed.")).toBeInTheDocument();
  });

  // A card is saved against a specific studio's POK merchant — a client who hasn't joined
  // any studio yet has nowhere to route one to. Must show an actionable empty state, not
  // the misleading "temporarily unavailable" capabilities message (which implies an outage).
  it("shows a 'join a studio' empty state instead of querying capabilities when the client has no studio", async () => {
    let capabilitiesCalled = false;
    server.use(
      http.get("http://localhost/api/v1/payments/capabilities", () => {
        capabilitiesCalled = true;
        return HttpResponse.json(CAPABILITIES_AVAILABLE);
      }),
    );

    renderPage(null);

    expect(await screen.findByText(/haven't joined a studio yet/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /browse studios/i })).toHaveAttribute("href", "/discover");
    expect(screen.queryByText(/temporarily unavailable/i)).not.toBeInTheDocument();
    expect(screen.queryByRole("button", { name: "Add a card" })).not.toBeInTheDocument();
    expect(capabilitiesCalled).toBe(false);
  });

  it("shows a generic error with a retry option when the saved-methods fetch fails", async () => {
    server.use(
      http.get("http://localhost/api/v1/saved-payment-methods", () =>
        new HttpResponse(null, { status: 500 }),
      ),
    );
    renderPage();
    expect(await screen.findByText("Failed to load saved payment methods.")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /try again/i })).toBeInTheDocument();
  });

  it("shows an error toast when removing a card fails", async () => {
    const user = userEvent.setup();
    server.use(
      http.delete("http://localhost/api/v1/saved-payment-methods/:id", () =>
        HttpResponse.json({ message: "error" }, { status: 500 }),
      ),
    );

    renderPage();
    await screen.findByText(/visa.*4242/i);
    const removeButtons = screen.getAllByRole("button", { name: /remove/i });
    await user.click(removeButtons[0]);

    expect(await screen.findByText("Failed to remove card. Please try again.")).toBeInTheDocument();
  });
});
