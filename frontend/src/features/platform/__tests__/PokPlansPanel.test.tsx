import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { billingApi } from "@/features/billing/billingApi";
import { PokPlansPanel } from "@/features/platform/components/PokPlansPanel";
import { ActionReceiptArea } from "@/features/platform/components/ActionReceipt";
import type { PokPlanStatusResponse, PokPlansOverviewResponse, PokProvisionResultResponse } from "@/features/billing/billing.types";

// W1 S2: the admin "POK plans" panel: states, a confirmation that names the live business, no archive.

function plan(name: string, state: "Provisioned" | "Missing"): PokPlanStatusResponse {
  return {
    name, tier: "Solo", planId: "p", interval: "Monthly", currency: "ALL", amount: 2000, isFounding: false,
    totalCycles: null, state, pokPlanIdPrefix: state === "Provisioned" ? "1a2b3c4d…" : null,
  };
}

const OVERVIEW: PokPlansOverviewResponse = {
  billingProvider: "Stripe",
  merchantPrefix: "abcd1234…",
  isConfigured: true,
  plans: [plan("TattooOS Solo (monthly)", "Provisioned"), ...Array.from({ length: 14 }, (_, i) => plan(`Plan ${i}`, "Missing"))],
};

const RESULT: PokProvisionResultResponse = {
  merchantPrefix: "abcd1234…",
  dunning: { ok: true, retryIntervalsDays: [1, 3, 7], terminalState: "unpaid", mismatch: null },
  items: [], created: 14, alreadyThere: 1, failed: 0, stopped: false,
};

let provisionCalls = 0;
const server = setupServer(
  http.get("http://localhost/api/v1/platform/pok/plans", () => HttpResponse.json(OVERVIEW)),
  http.post("http://localhost/api/v1/platform/pok/plans/provision", () => {
    provisionCalls++;
    return HttpResponse.json(RESULT);
  }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); provisionCalls = 0; });
afterAll(() => server.close());

function renderPanel() {
  const store = configureStore({
    reducer: { auth: authReducer, [billingApi.reducerPath]: billingApi.reducer },
    middleware: (gd) => gd().concat(billingApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u4", email: "admin@platform.test" }, token: "t", tenantId: null, role: "admin", pendingReferralCode: null, impersonation: null } as any,
    },
  });
  render(
    <Provider store={store}>
      <MemoryRouter>
        <ActionReceiptArea initial={null}>
          <PokPlansPanel />
        </ActionReceiptArea>
      </MemoryRouter>
    </Provider>,
  );
}

describe("PokPlansPanel", () => {
  it("lists the plans with their state and the business by prefix only", async () => {
    renderPanel();

    expect(await screen.findByText(/1 of 15 provisioned/i)).toBeInTheDocument();
    expect(screen.getAllByText("abcd1234…").length).toBeGreaterThan(0);
    const table = screen.getByRole("table", { name: /pok plans and their state/i });
    expect(within(table).getAllByText(/missing/i)).toHaveLength(14);
    expect(within(table).getByText("1a2b3c4d…")).toBeInTheDocument();
  });

  it("asks for confirmation naming the live business before creating plans", async () => {
    const user = userEvent.setup();
    renderPanel();

    await user.click(await screen.findByRole("button", { name: /provision missing plans/i }));

    expect(screen.getByText(/14 live plans/i)).toBeInTheDocument();
    expect(screen.getByText(/nothing is archived or deleted/i)).toBeInTheDocument();
    expect(provisionCalls).toBe(0);

    await user.click(screen.getByRole("button", { name: /yes, create them/i }));
    expect(await screen.findByText(/14 created, 1 already there/i)).toBeInTheDocument();
    expect(provisionCalls).toBe(1);
  });

  it("cancelling the confirmation creates nothing", async () => {
    const user = userEvent.setup();
    renderPanel();

    await user.click(await screen.findByRole("button", { name: /provision missing plans/i }));
    await user.click(screen.getByRole("button", { name: /cancel/i }));

    expect(provisionCalls).toBe(0);
    expect(screen.getByRole("button", { name: /provision missing plans/i })).toBeInTheDocument();
  });

  it("explains a run that stopped on the retry policy", async () => {
    server.use(http.post("http://localhost/api/v1/platform/pok/plans/provision", () => HttpResponse.json({
      ...RESULT, created: 0, alreadyThere: 0, stopped: true,
      dunning: { ok: false, retryIntervalsDays: [2, 4], terminalState: "canceled", mismatch: "retry days are [2,4], expected [1,3,7]" },
    })));
    const user = userEvent.setup();
    renderPanel();

    await user.click(await screen.findByRole("button", { name: /provision missing plans/i }));
    await user.click(screen.getByRole("button", { name: /yes, create them/i }));

    expect(await screen.findByRole("alert")).toHaveTextContent(/retry days are \[2,4\]/);
  });

  it("has no archive or delete action", async () => {
    renderPanel();
    await screen.findByText(/1 of 15 provisioned/i);
    expect(screen.queryByRole("button", { name: /archive|delete/i })).not.toBeInTheDocument();
  });

  it("says when no POK business is set up", async () => {
    server.use(http.get("http://localhost/api/v1/platform/pok/plans", () =>
      HttpResponse.json({ billingProvider: "Stripe", merchantPrefix: null, isConfigured: false, plans: [] })));
    renderPanel();

    expect(await screen.findByText(/no POK business is set up/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /provision/i })).not.toBeInTheDocument();
  });
});
