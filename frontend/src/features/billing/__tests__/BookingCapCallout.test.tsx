import { describe, it, expect, beforeAll, afterAll, afterEach } from "vitest";
import { render, screen, cleanup, waitFor } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse, delay } from "msw";
import { setupServer } from "msw/node";
import authReducer from "@/features/auth/authSlice";
import { billingApi } from "../billingApi";
import { BookingCapCallout, OwnerBookingCapCallout } from "../components/BookingCapCallout";
import type { PlanUsageResponse } from "../billing.types";

// W4 (R8): the over-limit nudge. Clients can always book; the owner is told only once the count is OVER the cap.

const USAGE: PlanUsageResponse = {
  planName:             "Free",
  artists:              { current: 1, max: 1 },
  appointmentsPerMonth: { current: 23, max: 20 },
  storageGb:            { current: 0.2, max: 1 },
  locations:            { current: 1, max: 1 },
  smsPerMonth:          { current: 0, max: 0 },
};

const server = setupServer();
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

type AuthState = ReturnType<typeof authReducer>;

const AUTH: AuthState = {
  user: { id: "u1", email: "owner@studio.test" }, token: "fake", tenantId: "t1", role: "owner",
  pendingReferralCode: null, impersonation: null,
} as AuthState;

function renderOwnerCallout() {
  const store = configureStore({
    reducer: { auth: authReducer, [billingApi.reducerPath]: billingApi.reducer },
    middleware: (gd) => gd().concat(billingApi.middleware),
    preloadedState: { auth: AUTH },
  });
  render(
    <Provider store={store}>
      <MemoryRouter><OwnerBookingCapCallout /></MemoryRouter>
    </Provider>,
  );
}

describe("BookingCapCallout", () => {
  it("over the cap: shows N of max, says clients can still book, and links to upgrade", () => {
    render(<MemoryRouter><BookingCapCallout appointments={{ current: 23, max: 20 }} /></MemoryRouter>);

    const callout = screen.getByTestId("booking-cap-callout");
    expect(callout).toHaveTextContent("23 of 20 booking requests this month. Clients can still book; upgrade for unlimited.");
    expect(callout).not.toHaveTextContent(/Solo/); // K4: no plan name
    expect(screen.getByRole("link", { name: "Upgrade" })).toHaveAttribute("href", "/billing/subscribe");
  });

  it.each([
    ["under the cap", { current: 12, max: 20 }],
    ["exactly at the cap", { current: 20, max: 20 }],
    ["no cap (paid plan)", { current: 400, max: null }],
  ])("%s: shows nothing", (_label, appointments) => {
    render(<MemoryRouter><BookingCapCallout appointments={appointments} /></MemoryRouter>);
    expect(screen.queryByTestId("booking-cap-callout")).not.toBeInTheDocument();
  });

  it("no usage yet: shows nothing", () => {
    render(<MemoryRouter><BookingCapCallout appointments={undefined} /></MemoryRouter>);
    expect(screen.queryByTestId("booking-cap-callout")).not.toBeInTheDocument();
  });
});

describe("OwnerBookingCapCallout (owner home)", () => {
  it("shows the callout once usage loads over the cap", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", () => HttpResponse.json(USAGE)));
    renderOwnerCallout();

    expect(await screen.findByTestId("booking-cap-callout")).toHaveTextContent("23 of 20");
  });

  it("while loading: shows nothing (a nudge, not a placeholder)", async () => {
    server.use(http.get("http://localhost/api/v1/billing/usage", async () => { await delay("infinite"); return HttpResponse.json(USAGE); }));
    renderOwnerCallout();

    await new Promise((r) => setTimeout(r, 50));
    expect(screen.queryByTestId("booking-cap-callout")).not.toBeInTheDocument();
  });

  it("on an error: shows nothing and doesn't break the page", async () => {
    let called = false;
    server.use(http.get("http://localhost/api/v1/billing/usage", () => { called = true; return new HttpResponse(null, { status: 500 }); }));
    renderOwnerCallout();

    await waitFor(() => expect(called).toBe(true));
    expect(screen.queryByTestId("booking-cap-callout")).not.toBeInTheDocument();
  });

  it("with no plan yet (trial, usage null): shows nothing", async () => {
    let called = false;
    server.use(http.get("http://localhost/api/v1/billing/usage", () => { called = true; return HttpResponse.json(null); }));
    renderOwnerCallout();

    await waitFor(() => expect(called).toBe(true));
    expect(screen.queryByTestId("booking-cap-callout")).not.toBeInTheDocument();
  });
});
