import { describe, it, expect, beforeAll, afterAll, afterEach } from "vitest";
import { cleanup, render, screen } from "@testing-library/react";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { delay, http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import { PurchasePackagePage } from "@/features/session-packages/components/PurchasePackagePage";
import { packagesApi } from "@/features/session-packages/packagesApi";
import { paymentsApi } from "@/features/payments/paymentsApi";
import { studiosApi } from "@/features/studios/studiosApi";
import authReducer from "@/features/auth/authSlice";
import type { PackageResponse } from "@/features/session-packages/packages.types";

const PKG: PackageResponse = {
  id: "pkg-1", studioId: "s-1", name: "Sleeve series", sessionCount: 5, price: 500, isActive: true,
  createdAt: "2026-11-01T00:00:00Z",
};
const NOTICE = "Packages can’t be bought online yet. Ask your studio about paying for several sessions.";
const capabilities = (giftCardAndPackageSalesAvailable?: boolean) => ({
  cardPaymentsAvailable: true, pokEnvironment: "staging", currency: "EUR", cardUnavailableReason: null,
  savedCardsAvailable: true, giftCardAndPackageSalesAvailable,
});

let packageRequests = 0;
const server = setupServer(
  http.get("http://localhost/api/v1/packages", () => { packageRequests += 1; return HttpResponse.json([PKG]); }),
  http.get("http://localhost/api/v1/studios/me", () => HttpResponse.json({ id: "s-1", currency: "EUR", countryCode: "PT" })),
  http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json(capabilities(false))),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { cleanup(); server.resetHandlers(); packageRequests = 0; });
afterAll(() => server.close());

function renderPage() {
  const store = configureStore({
    reducer: {
      auth: authReducer,
      [packagesApi.reducerPath]: packagesApi.reducer,
      [paymentsApi.reducerPath]: paymentsApi.reducer,
      [studiosApi.reducerPath]:  studiosApi.reducer,
    },
    middleware: (gdm) => gdm().concat(packagesApi.middleware, paymentsApi.middleware, studiosApi.middleware),
    preloadedState: {
      auth: {
        user: { id: "u-1", email: "client@test.test" }, token: "fake-token", tenantId: "s-1", role: "client",
        pendingReferralCode: null, impersonation: null,
      } as unknown as ReturnType<typeof authReducer>,
    },
  });
  render(<Provider store={store}><MemoryRouter><PurchasePackagePage /></MemoryRouter></Provider>);
}

// C-3 (a): packages aren't sold online, because nobody could pay for one.
describe("<PurchasePackagePage>", () => {
  it("not on sale: explains, links back to the client's studios, and never asks for the packages", async () => {
    for (const salesAvailable of [false, undefined]) {
      server.use(http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json(capabilities(salesAvailable))));
      renderPage();
      expect(await screen.findByText(NOTICE)).toBeInTheDocument();
      expect(screen.getByRole("link", { name: "Back to my studios" })).toHaveAttribute("href", "/my-studios");
      expect(screen.queryByText("Buy a Package")).not.toBeInTheDocument();
      expect(screen.queryByRole("button", { name: "Buy" })).not.toBeInTheDocument();
      expect(packageRequests).toBe(0);
      cleanup();
    }
  });

  it("shows placeholders, not the notice, while the answer loads", async () => {
    server.use(http.get("http://localhost/api/v1/payments/capabilities", async () => {
      await delay("infinite");
      return HttpResponse.json(capabilities(true));
    }));
    renderPage();
    expect(await screen.findByLabelText("Loading packages")).toBeInTheDocument();
    expect(screen.queryByText(NOTICE)).not.toBeInTheDocument();
    expect(packageRequests).toBe(0);
  });

  it("on sale: lists the active packages with Buy", async () => {
    server.use(http.get("http://localhost/api/v1/payments/capabilities", () => HttpResponse.json(capabilities(true))));
    renderPage();
    expect(await screen.findByText("Sleeve series")).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Buy" })).toBeInTheDocument();
    expect(screen.queryByText(NOTICE)).not.toBeInTheDocument();
  });
});
