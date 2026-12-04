import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { PokSettingsCard } from "@/features/studios/components/PokSettingsCard";
import { ownerTourSteps } from "@/features/help/tours/ownerTour";
import type { PaymentCapabilitiesResponse, PokConnectionStatusResponse } from "@/features/payments/payment.types";
import { billingApi } from "@/features/billing/billingApi";
import { studiosApi } from "@/features/studios/studiosApi";

const NOT_CONNECTED: PokConnectionStatusResponse = { connected: false, merchantId: null };
const CONNECTED: PokConnectionStatusResponse = { connected: true, merchantId: "merchant-abc" };
const CAPS_NOT_CONNECTED: PaymentCapabilitiesResponse = {
  cardPaymentsAvailable: false, pokEnvironment: null, currency: "ALL", cardUnavailableReason: "provider_not_connected",
  savedCardsAvailable: false,
};
const CAPS_SWITCHED_OFF: PaymentCapabilitiesResponse = {
  cardPaymentsAvailable: false, pokEnvironment: null, currency: "ALL", cardUnavailableReason: "provider_disabled",
  savedCardsAvailable: false,
};

const server = setupServer(
  http.get("http://localhost/api/v1/payments/pok/connection", () => HttpResponse.json(NOT_CONNECTED)),
  http.post("http://localhost/api/v1/payments/pok/connect", () => new HttpResponse(null, { status: 200 })),
  http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json(CAPS_NOT_CONNECTED)),
  // SubscriptionGatedButton reads the subscription and the studio (D05 phase 4b): an active owner by default.
  http.get("http://localhost/api/v1/billing/subscription", () => HttpResponse.json({ status: "Active" })),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

function makeStore() {
  return configureStore({
    reducer: {
      [billingApi.reducerPath]: billingApi.reducer, [studiosApi.reducerPath]: studiosApi.reducer,
      auth:                      authReducer,
      [paymentsApi.reducerPath]: paymentsApi.reducer,
    },
    middleware: (gd) => gd().concat(billingApi.middleware, studiosApi.middleware, paymentsApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u1", email: "owner@test.com" }, token: "fake", tenantId: "t1", role: "Owner" } as any,
    },
  });
}

function renderCard() {
  render(
    <Provider store={makeStore()}>
      <PokSettingsCard />
    </Provider>,
  );
}

describe("PokSettingsCard", () => {
  it("shows the connect form when no account is connected", async () => {
    renderCard();
    expect(await screen.findByLabelText(/key id/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/key secret/i)).toBeInTheDocument();
    expect(screen.getByLabelText(/merchant id/i)).toBeInTheDocument();
  });

  it("is the target of the owner tour's Connect POK step (C-13)", async () => {
    renderCard();
    await screen.findByLabelText(/key id/i);
    const step = ownerTourSteps.find((s) => s.targetSelector === '[data-tour="owner-pok-card"]');
    // E05c: Studio Settings is grouped, so the step links to the group that holds the card.
    expect(step?.route).toBe("/studios/me?section=money");
    expect(document.querySelector(step!.targetSelector)).toHaveTextContent(/card deposits — pok/i);
  });

  it("warns that an automatic withdrawal can leave the Balance negative when a refund lands (Q24)", async () => {
    renderCard();
    await screen.findByLabelText(/key id/i);
    expect(screen.getByText(/refunds are paid out of your pok balance/i)).toHaveTextContent(
      /automatic withdrawal .* can leave it negative when a refund lands afterwards/i,
    );
  });

  it("connect button is disabled until all three fields are filled", async () => {
    const user = userEvent.setup();
    renderCard();
    const connectButton = await screen.findByRole("button", { name: /connect/i });
    expect(connectButton).toBeDisabled();

    await user.type(screen.getByLabelText(/key id/i), "key-1");
    await user.type(screen.getByLabelText(/key secret/i), "secret-1");
    await user.type(screen.getByLabelText(/merchant id/i), "merchant-1");

    expect(connectButton).toBeEnabled();
  });

  it("submits credentials and shows the connected state on success", async () => {
    const user = userEvent.setup();
    let posted: unknown;
    let getCalls = 0;
    server.use(
      http.post("http://localhost/api/v1/payments/pok/connect", async ({ request }) => {
        posted = await request.json();
        return new HttpResponse(null, { status: 200 });
      }),
      // First call (initial mount) still reports NOT_CONNECTED — only the refetch that
      // invalidatesTags triggers after a successful connect should reflect CONNECTED, so the
      // test proves the UI reflects a real server round-trip, not just optimistic local state.
      http.get("http://localhost/api/v1/payments/pok/connection", () => {
        getCalls += 1;
        return HttpResponse.json(getCalls > 1 ? CONNECTED : NOT_CONNECTED);
      }),
    );
    renderCard();

    await user.type(await screen.findByLabelText(/key id/i), "key-1");
    await user.type(screen.getByLabelText(/key secret/i), "secret-1");
    await user.type(screen.getByLabelText(/merchant id/i), "merchant-1");
    await user.click(screen.getByRole("button", { name: /connect/i }));

    expect(await screen.findByText(/connected/i)).toBeInTheDocument();
    expect(await screen.findByText(/merchant-abc/i)).toBeInTheDocument();
    expect(posted).toEqual({ keyId: "key-1", keySecret: "secret-1", merchantId: "merchant-1" });
  });

  it("shows the connected state with the merchant id and no credential fields", async () => {
    server.use(http.get("http://localhost/api/v1/payments/pok/connection", () => HttpResponse.json(CONNECTED)));
    renderCard();

    expect(await screen.findByText(/connected/i)).toBeInTheDocument();
    expect(screen.getByText(/merchant-abc/i)).toBeInTheDocument();
    expect(screen.queryByLabelText(/key secret/i)).not.toBeInTheDocument();
  });

  it("shows the backend error message when connecting fails", async () => {
    const user = userEvent.setup();
    server.use(
      http.post("http://localhost/api/v1/payments/pok/connect", () =>
        HttpResponse.json({ status: 422, message: "Invalid credentials." }, { status: 422 }),
      ),
    );
    renderCard();

    await user.type(await screen.findByLabelText(/key id/i), "key-1");
    await user.type(screen.getByLabelText(/key secret/i), "secret-1");
    await user.type(screen.getByLabelText(/merchant id/i), "merchant-1");
    await user.click(screen.getByRole("button", { name: /connect/i }));

    expect(await screen.findByText(/invalid credentials/i)).toBeInTheDocument();
  });

  it("says it is checking with POK while the keys are tested (C-7)", async () => {
    const user = userEvent.setup();
    server.use(
      http.post("http://localhost/api/v1/payments/pok/connect", async () => {
        await new Promise((r) => setTimeout(r, 50_000));
        return new HttpResponse(null, { status: 200 });
      }),
    );
    renderCard();

    await user.type(await screen.findByLabelText(/key id/i), "key-1");
    await user.type(screen.getByLabelText(/key secret/i), "secret-1");
    await user.type(screen.getByLabelText(/merchant id/i), "merchant-1");
    await user.click(screen.getByRole("button", { name: /connect/i }));

    expect(await screen.findByRole("button", { name: /checking with pok/i })).toBeDisabled();
  });

  it("tells the owner when card deposits are switched off platform-wide, and still allows linking", async () => {
    server.use(http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json(CAPS_SWITCHED_OFF)));
    renderCard();

    expect(await screen.findByRole("status")).toHaveTextContent(/card deposits aren't switched on in tattooos yet/i);
    expect(screen.getByRole("status")).toHaveTextContent(/clients pay their deposit in cash/i);
    expect(await screen.findByLabelText(/key id/i)).toBeInTheDocument();
  });

  it("shows no switched-off note when card deposits are on", async () => {
    renderCard();

    expect(await screen.findByLabelText(/key id/i)).toBeInTheDocument();
    expect(screen.queryByText(/aren't switched on/i)).not.toBeInTheDocument();
  });
});

describe("PokSettingsCard — Disconnect POK", () => {
  function connected(extra: Partial<PokConnectionStatusResponse> = {}) {
    let calls = 0;
    server.use(
      http.get("http://localhost/api/v1/payments/pok/connection", () => {
        calls += 1;
        return HttpResponse.json(calls === 1 ? { ...CONNECTED, ...extra } : NOT_CONNECTED);
      }),
    );
  }

  it("offers Disconnect POK only when an account is connected", async () => {
    renderCard();
    await screen.findByLabelText(/key id/i);
    expect(screen.queryByRole("button", { name: /disconnect pok/i })).not.toBeInTheDocument();
    cleanup();

    server.use(http.get("http://localhost/api/v1/payments/pok/connection", () => HttpResponse.json(CONNECTED)));
    renderCard();
    expect(await screen.findByRole("button", { name: /disconnect pok/i })).toBeInTheDocument();
  });

  it("confirms with no counts, disconnects, and the card returns to its not-connected state", async () => {
    const user = userEvent.setup();
    connected();
    let deleteUrl: string | null = null;
    server.use(
      http.delete("http://localhost/api/v1/payments/pok/connection", ({ request }) => {
        deleteUrl = request.url;
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderCard();

    await user.click(await screen.findByRole("button", { name: /disconnect pok/i }));
    const dialog = await screen.findByRole("alertdialog");
    expect(dialog).toHaveTextContent(/clients can no longer pay deposits by card/i);
    expect(dialog).toHaveTextContent(/delete the api key in pok business too/i);
    expect(dialog).not.toHaveTextContent(/refunded from pok business/i);
    expect(dialog).not.toHaveTextContent(/saved client card/i);

    await user.click(screen.getByRole("button", { name: /^disconnect$/i }));

    expect(await screen.findByLabelText(/key id/i)).toBeInTheDocument();
    expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument();
    expect(deleteUrl).toBe("http://localhost/api/v1/payments/pok/connection");
  });

  it("shows the refundable and saved-card counts and sends the confirmed count", async () => {
    const user = userEvent.setup();
    connected({ refundableCardPayments: 2, savedClientCards: 3 });
    let confirm: string | null = null;
    server.use(
      http.delete("http://localhost/api/v1/payments/pok/connection", ({ request }) => {
        confirm = new URL(request.url).searchParams.get("confirmRefundableCount");
        return new HttpResponse(null, { status: 204 });
      }),
    );
    renderCard();

    await user.click(await screen.findByRole("button", { name: /disconnect pok/i }));
    const dialog = await screen.findByRole("alertdialog");
    expect(dialog).toHaveTextContent(
      "After disconnecting, these 2 card payments can only be refunded from POK Business, not from TattooOS.",
    );
    expect(dialog).toHaveTextContent("3 saved client cards will be removed.");

    await user.click(screen.getByRole("button", { name: /^disconnect$/i }));

    expect(await screen.findByLabelText(/key id/i)).toBeInTheDocument();
    expect(confirm).toBe("2");
  });

  it("blocks the disconnect while card payments are in progress", async () => {
    const user = userEvent.setup();
    connected({ paymentsInProgress: 1 });
    renderCard();

    await user.click(await screen.findByRole("button", { name: /disconnect pok/i }));

    expect(await screen.findByRole("alert")).toHaveTextContent(
      "You have 1 card payment still in progress. Finish or cancel it before disconnecting POK.",
    );
    expect(screen.getByRole("button", { name: /^disconnect$/i })).toBeDisabled();
  });

  it("shows the server's 409 when a payment started after the dialog opened", async () => {
    const user = userEvent.setup();
    connected();
    server.use(
      http.delete("http://localhost/api/v1/payments/pok/connection", () =>
        HttpResponse.json(
          {
            status: 409, code: "POK_PAYMENTS_IN_PROGRESS", inProgressCount: 2,
            message: "You have 2 card payments still in progress. Finish or cancel them before disconnecting POK.",
          },
          { status: 409 },
        ),
      ),
    );
    renderCard();

    await user.click(await screen.findByRole("button", { name: /disconnect pok/i }));
    await user.click(await screen.findByRole("button", { name: /^disconnect$/i }));

    expect(await screen.findByRole("alert")).toHaveTextContent(/you have 2 card payments still in progress/i);
    expect(screen.getByRole("button", { name: /^disconnect$/i })).toBeDisabled();
    expect(screen.getByRole("alertdialog")).toBeInTheDocument();
  });

  it("asks again with the new numbers when the refundable count changed", async () => {
    const user = userEvent.setup();
    connected({ refundableCardPayments: 1 });
    const confirms: (string | null)[] = [];
    server.use(
      http.delete("http://localhost/api/v1/payments/pok/connection", ({ request }) => {
        const c = new URL(request.url).searchParams.get("confirmRefundableCount");
        confirms.push(c);
        if (c === "2") return new HttpResponse(null, { status: 204 });
        return HttpResponse.json(
          {
            status: 409, code: "POK_DISCONNECT_CONFIRMATION_REQUIRED", refundableCount: 2, savedCardCount: 1,
            message: "After disconnecting, these 2 card payments can only be refunded from POK Business, not from TattooOS.",
          },
          { status: 409 },
        );
      }),
    );
    renderCard();

    await user.click(await screen.findByRole("button", { name: /disconnect pok/i }));
    await user.click(await screen.findByRole("button", { name: /^disconnect$/i }));

    expect(await screen.findByText(/the numbers changed since you opened this/i)).toBeInTheDocument();
    const dialog = screen.getByRole("alertdialog");
    expect(dialog).toHaveTextContent("these 2 card payments can only be refunded from POK Business");
    expect(dialog).toHaveTextContent("1 saved client card will be removed.");

    await user.click(screen.getByRole("button", { name: /^disconnect$/i }));
    expect(await screen.findByLabelText(/key id/i)).toBeInTheDocument();
    expect(confirms).toEqual(["1", "2"]);
  });

  it("shows a generic error and keeps the dialog open when the request fails", async () => {
    const user = userEvent.setup();
    connected();
    server.use(
      http.delete("http://localhost/api/v1/payments/pok/connection", () => new HttpResponse(null, { status: 500 })),
    );
    renderCard();

    await user.click(await screen.findByRole("button", { name: /disconnect pok/i }));
    await user.click(await screen.findByRole("button", { name: /^disconnect$/i }));

    expect(await screen.findByRole("alert")).toHaveTextContent(/could not disconnect pok\. nothing was changed/i);
    expect(screen.getByRole("alertdialog")).toBeInTheDocument();
  });

  it("Cancel closes the dialog without a request", async () => {
    const user = userEvent.setup();
    server.use(http.get("http://localhost/api/v1/payments/pok/connection", () => HttpResponse.json(CONNECTED)));
    renderCard();

    await user.click(await screen.findByRole("button", { name: /disconnect pok/i }));
    await user.click(await screen.findByRole("button", { name: /cancel/i }));

    expect(screen.queryByRole("alertdialog")).not.toBeInTheDocument();
    expect(screen.getByText(/merchant-abc/i)).toBeInTheDocument();
  });
});
