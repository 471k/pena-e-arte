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

function plan(name: string, state: PokPlanStatusResponse["state"], isFounding = false): PokPlanStatusResponse {
  return {
    name, tier: "Solo", planId: "p", interval: "Monthly", currency: "ALL", amount: isFounding ? 1500 : 2000, isFounding,
    totalCycles: isFounding ? 12 : null, state, pokPlanIdPrefix: state === "Missing" ? null : isFounding ? "f0f0f0f0…" : "1a2b3c4d…",
  };
}

// W2: 12 catalogue plans (1 provisioned, 11 missing).
const OVERVIEW: PokPlansOverviewResponse = {
  billingProvider: "Pok",
  merchantPrefix: "abcd1234…",
  isConfigured: true,
  plans: [plan("TattooOS Solo (monthly)", "Provisioned"), ...Array.from({ length: 11 }, (_, i) => plan(`Plan ${i}`, "Missing"))],
};

const RESULT: PokProvisionResultResponse = {
  merchantPrefix: "abcd1234…",
  dunning: { ok: true, retryIntervalsDays: [1, 3, 7], terminalState: "unpaid", mismatch: null },
  items: [], created: 11, alreadyThere: 1, failed: 0, stopped: false,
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

    expect(await screen.findByText(/1 of 12 provisioned/i)).toBeInTheDocument();
    expect(screen.getAllByText("abcd1234…").length).toBeGreaterThan(0);
    const table = screen.getByRole("table", { name: /pok plans and their state/i });
    expect(within(table).getAllByText(/missing/i)).toHaveLength(11);
    expect(within(table).getByText("1a2b3c4d…")).toBeInTheDocument();
  });

  it("asks for confirmation naming the live business before creating plans", async () => {
    const user = userEvent.setup();
    renderPanel();

    await user.click(await screen.findByRole("button", { name: /provision missing plans/i }));

    expect(screen.getByText(/11 live plans/i)).toBeInTheDocument();
    expect(screen.getByText(/nothing is archived or deleted/i)).toBeInTheDocument();
    expect(provisionCalls).toBe(0);

    await user.click(screen.getByRole("button", { name: /yes, create them/i }));
    expect(await screen.findByText(/11 created, 1 already there/i)).toBeInTheDocument();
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
    await screen.findByText(/1 of 12 provisioned/i);
    expect(screen.queryByRole("button", { name: /archive|delete/i })).not.toBeInTheDocument();
  });

  it("lists founding plans made before W2 as retired, never as missing, and they don't change the count", async () => {
    server.use(http.get("http://localhost/api/v1/platform/pok/plans", () => HttpResponse.json({
      ...OVERVIEW,
      plans: [
        ...Array.from({ length: 12 }, (_, i) => plan(`Plan ${i}`, "Provisioned")),
        plan("TattooOS Solo founding (monthly, 12 charges)", "Retired", true),
        plan("TattooOS Studio founding (monthly, 12 charges)", "Retired", true),
        plan("TattooOS Studio Plus founding (monthly, 12 charges)", "Retired", true),
      ],
    } satisfies PokPlansOverviewResponse)));
    renderPanel();

    expect(await screen.findByText(/12 of 12 provisioned/i)).toBeInTheDocument();
    const table = screen.getByRole("table", { name: /pok plans and their state/i });
    expect(within(table).getAllByText(/founding \(retired, kept for history\)/i)).toHaveLength(3);
    expect(within(table).queryByText(/missing/i)).not.toBeInTheDocument();
    expect(within(table).getAllByText("f0f0f0f0…")).toHaveLength(3);
    // Nothing to provision: retired rows are not "missing".
    expect(screen.getByRole("button", { name: /provision missing plans/i })).toBeDisabled();
  });

  it("badges the launch-offer plans so the admin tells them from their standard twins (W1 S5a)", async () => {
    server.use(http.get("http://localhost/api/v1/platform/pok/plans", () => HttpResponse.json({
      ...OVERVIEW,
      plans: [
        plan("TattooOS Solo (monthly)", "Provisioned"),
        { ...plan("TattooOS Solo (monthly, launch offer)", "Missing"), amount: 400, isLaunchOffer: true },
      ],
    })));
    renderPanel();

    const offerRow = (await screen.findByText("TattooOS Solo (monthly, launch offer)")).closest("tr")!;
    expect(within(offerRow).getByText("Launch offer")).toBeInTheDocument();
    const standardRow = screen.getByText("TattooOS Solo (monthly)").closest("tr")!;
    expect(within(standardRow).queryByText("Launch offer")).not.toBeInTheDocument();
  });

  it("says when no POK business is set up", async () => {
    server.use(http.get("http://localhost/api/v1/platform/pok/plans", () =>
      HttpResponse.json({ billingProvider: "None", merchantPrefix: null, isConfigured: false, plans: [] })));
    renderPanel();

    expect(await screen.findByText(/no POK business is set up/i)).toBeInTheDocument();
    // W9: the panel names the mode this environment runs in; "None" is the only other one.
    expect(screen.getByText("none: paid plans can't be bought here")).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /provision/i })).not.toBeInTheDocument();
  });
});
