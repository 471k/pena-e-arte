import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse, delay } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { billingApi } from "@/features/billing/billingApi";
import { BillingDetailsCard } from "@/features/billing/components/BillingDetailsCard";
import type { BillingDetailsResponse, UpdateBillingDetailsRequest } from "@/features/billing/billing.types";

// RUN17 (D1, D2): the owner's business details for the tax invoice. Fake ids only.
const API = "http://localhost/api/v1";
const EMPTY: BillingDetailsResponse = {
  isComplete: false, billingName: null, addressLine: null, city: null, countryCode: null, idKind: "None",
  nipt: null, personalNumberLast3: null, updatedAt: null,
  prefill: { billingName: "Ink Test", addressLine: "Rruga 3", city: "Tirana", countryCode: "AL", nipt: null },
};
const SAVED_PN: BillingDetailsResponse = {
  ...EMPTY, isComplete: true, billingName: "Test Owner", addressLine: "Rruga 3", city: "Tirana", countryCode: "AL",
  idKind: "PersonalNumber", personalNumberLast3: "99Z", prefill: null,
};

let current: BillingDetailsResponse = EMPTY;
let saved: UpdateBillingDetailsRequest | null = null;
const server = setupServer(
  http.get(`${API}/billing/details`, () => HttpResponse.json(current)),
  http.put(`${API}/billing/details`, async ({ request }) => {
    saved = (await request.json()) as UpdateBillingDetailsRequest;
    current = { ...SAVED_PN, idKind: saved.idKind, nipt: saved.nipt, personalNumberLast3: saved.personalNumber?.slice(-3) ?? null };
    return HttpResponse.json(current);
  }),
);
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); current = EMPTY; saved = null; });
afterAll(() => server.close());

function renderCard(props: { beforePayment?: boolean } = {}) {
  const store = configureStore({
    reducer: { auth: authReducer, [billingApi.reducerPath]: billingApi.reducer },
    middleware: (gd) => gd().concat(billingApi.middleware),
  });
  render(<Provider store={store}><BillingDetailsCard {...props} /></Provider>);
}

describe("BillingDetailsCard", () => {
  it("shows a loading state, then the first-time form started from the studio's own details", async () => {
    server.use(http.get(`${API}/billing/details`, async () => { await delay(50); return HttpResponse.json(EMPTY); }));
    renderCard({ beforePayment: true });

    expect(screen.getByTestId("billing-details-card")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /save details/i })).not.toBeInTheDocument();
    expect(await screen.findByText(/before your first payment, add your business details/i)).toBeInTheDocument();
    expect(screen.getByLabelText("Name on the invoice")).toHaveValue("Ink Test");
    expect(screen.getByLabelText("Address")).toHaveValue("Rruga 3");
    expect(screen.getByLabelText("City")).toHaveValue("Tirana");
    expect(screen.getByRole("radio", { name: /my studio has a nipt/i })).toBeChecked();
  });

  it("refuses a malformed NIPT on save, tied to the field, and sends nothing", async () => {
    const user = userEvent.setup();
    renderCard();

    await user.type(await screen.findByLabelText("NIPT"), "X123");
    await user.click(screen.getByRole("button", { name: /save details/i }));

    const nipt = screen.getByLabelText("NIPT");
    expect(nipt).toHaveAttribute("aria-invalid", "true");
    expect(nipt).toHaveAccessibleDescription(/a letter, 8 digits and a letter/i);
    expect(saved).toBeNull();
  });

  it("saves a personal number, hints at an unusual shape without blocking, then shows only its last three characters", async () => {
    const user = userEvent.setup();
    renderCard();

    await user.click(await screen.findByRole("radio", { name: /no nipt: use my personal number/i }));
    await user.type(screen.getByLabelText("Personal number"), "ab12345");
    expect(screen.getByRole("status")).toHaveTextContent(/doesn't look like the usual personal number/i);
    await user.click(screen.getByRole("button", { name: /save details/i }));

    await waitFor(() => expect(saved).toEqual({
      billingName: "Ink Test", addressLine: "Rruga 3", city: "Tirana", countryCode: "AL",
      idKind: "PersonalNumber", nipt: null, personalNumber: "AB12345",
    }));
    const summary = await screen.findByTestId("billing-details-summary");
    expect(summary).toHaveTextContent("Personal number ending 345");
    expect(summary).not.toHaveTextContent("AB12345");
  });

  it("edits saved details: an empty personal number keeps the saved one", async () => {
    current = SAVED_PN;
    const user = userEvent.setup();
    renderCard();

    expect(await screen.findByTestId("billing-details-summary")).toHaveTextContent("Personal number ending 99Z");
    await user.click(screen.getByRole("button", { name: /edit/i }));
    expect(screen.getByLabelText("Personal number")).toHaveValue("");
    expect(screen.getByLabelText("Personal number")).toHaveAccessibleDescription(/leave it empty to keep the saved number \(ending 99Z\)/i);
    await user.clear(screen.getByLabelText("City"));
    await user.type(screen.getByLabelText("City"), "Durres");
    await user.click(screen.getByRole("button", { name: /save details/i }));

    await waitFor(() => expect(saved).toMatchObject({ city: "Durres", idKind: "PersonalNumber", personalNumber: null }));
  });

  it("says when the details can't be loaded, with Try again", async () => {
    server.use(http.get(`${API}/billing/details`, () => HttpResponse.json({}, { status: 500 })));
    renderCard();

    expect(await screen.findByText(/couldn't be loaded/i)).toBeInTheDocument();
    expect(screen.getByRole("button", { name: /try again/i })).toBeInTheDocument();
  });
});
