import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter, Route, Routes } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { billingApi } from "@/features/billing/billingApi";
import { PokReturnPage } from "@/features/billing/components/PokReturnPage";
import { markPokCardUpdateStarted, readPokCardUpdateFlag, clearPokCardUpdateFlag } from "@/features/billing/pokCardUpdate";

// W1 S2: the page POK sends the owner back to. It asks the server (never trusting the URL) and polls while pending.

const FINALIZE = "http://localhost/api/v1/billing/subscription/pok-checkout/finalize";
let finalizeCalls = 0;
const server = setupServer(
  http.post(FINALIZE, () => {
    finalizeCalls++;
    return HttpResponse.json({ status: "pending", subscription: null });
  }),
);

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); finalizeCalls = 0; clearPokCardUpdateFlag(); });
afterAll(() => server.close());

function renderAt(url: string, props: { pollMs?: number; giveUpMs?: number } = {}) {
  const store = configureStore({
    reducer: { auth: authReducer, [billingApi.reducerPath]: billingApi.reducer },
    middleware: (gd) => gd().concat(billingApi.middleware),
    preloadedState: {
      // eslint-disable-next-line @typescript-eslint/no-explicit-any
      auth: { user: { id: "u3", email: "owner@ink.test" }, token: "t", tenantId: "t1", role: "owner", pendingReferralCode: null, impersonation: null } as any,
    },
  });
  render(
    <Provider store={store}>
      <MemoryRouter initialEntries={[url]}>
        <Routes>
          <Route path="/billing/pok-return" element={<PokReturnPage {...props} />} />
        </Routes>
      </MemoryRouter>
    </Provider>,
  );
}

describe("PokReturnPage", () => {
  it("confirms an active payment and links to Billing", async () => {
    let body: unknown = null;
    server.use(http.post(FINALIZE, async ({ request }) => {
      body = await request.json();
      return HttpResponse.json({ status: "active", subscription: null });
    }));
    renderAt("/billing/pok-return?subscriptionId=sub-abc");

    expect(await screen.findByText(/you're all set/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /go to billing/i })).toHaveAttribute("href", "/billing");
    expect(body).toEqual({ subscriptionId: "sub-abc" });
  });

  it("shows the confirming state, then the active state once POK confirms", async () => {
    server.use(http.post(FINALIZE, () => {
      finalizeCalls++;
      return HttpResponse.json(finalizeCalls < 2 ? { status: "pending", subscription: null } : { status: "active", subscription: null });
    }));
    renderAt("/billing/pok-return?subscriptionId=sub-abc", { pollMs: 30 });

    expect(await screen.findByText(/we're confirming your payment/i)).toBeInTheDocument();
    expect(await screen.findByText(/you're all set/i, {}, { timeout: 3000 })).toBeInTheDocument();
  });

  it("stops polling after the time limit and says it can take a few minutes", async () => {
    renderAt("/billing/pok-return?subscriptionId=sub-abc", { pollMs: 20, giveUpMs: 0 });

    expect(await screen.findByText(/this can take a few minutes/i)).toBeInTheDocument();
    const callsAtTimeout = finalizeCalls;
    await new Promise((r) => setTimeout(r, 120));
    expect(finalizeCalls).toBe(callsAtTimeout);
    expect(screen.queryByText(/email/i)).not.toBeInTheDocument();
  });

  it("shows a failed payment from the fail URL without asking the server", async () => {
    renderAt("/billing/pok-return?subscriptionId=sub-abc&failed=1");

    expect(await screen.findByText(/payment wasn't completed/i)).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /back to plans/i })).toHaveAttribute("href", "/billing/subscribe");
    expect(finalizeCalls).toBe(0);
  });

  it("shows a failed payment when POK reports it expired or canceled", async () => {
    server.use(http.post(FINALIZE, () => HttpResponse.json({ status: "failed", subscription: null })));
    renderAt("/billing/pok-return?subscriptionId=sub-abc");

    expect(await screen.findByText(/payment wasn't completed/i)).toBeInTheDocument();
  });

  it("says the plan is already set up when the link is for a subscription the studio already pays on, and stops asking", async () => {
    server.use(http.post(FINALIZE, () => { finalizeCalls++; return HttpResponse.json({ status: "current", subscription: null }); }));
    renderAt("/billing/pok-return?subscriptionId=sub-abc", { pollMs: 20 });

    expect(await screen.findByText("Your plan is already set up")).toBeInTheDocument();
    expect(screen.getByRole("link", { name: /go to billing/i })).toHaveAttribute("href", "/billing");
    expect(screen.queryByText(/we're confirming your payment/i)).not.toBeInTheDocument();
    const calls = finalizeCalls;
    await new Promise((resolve) => setTimeout(resolve, 60));
    expect(finalizeCalls).toBe(calls);
  });

  it("says it can't find a payment when there is no id", async () => {
    renderAt("/billing/pok-return");

    expect(await screen.findByText(/couldn't find that payment/i)).toBeInTheDocument();
    expect(finalizeCalls).toBe(0);
  });

  it("says it can't find the payment when the id isn't this studio's own checkout (404), with no retry", async () => {
    server.use(http.post(FINALIZE, () => HttpResponse.json({ message: "Not found." }, { status: 404 })));
    renderAt("/billing/pok-return?subscriptionId=someone-elses");

    expect(await screen.findByText(/couldn't find that payment/i)).toBeInTheDocument();
    expect(screen.queryByRole("button", { name: /try again/i })).not.toBeInTheDocument();
    expect(screen.getByRole("link", { name: /go to billing/i })).toHaveAttribute("href", "/billing");
  });

  it("offers a retry when the check fails", async () => {
    server.use(http.post(FINALIZE, () => HttpResponse.json({ message: "POK is unavailable" }, { status: 503 })));
    const user = userEvent.setup();
    renderAt("/billing/pok-return?subscriptionId=sub-abc");

    expect(await screen.findByText(/couldn't check your payment/i)).toBeInTheDocument();
    server.use(http.post(FINALIZE, () => HttpResponse.json({ status: "active", subscription: null })));
    await user.click(screen.getByRole("button", { name: /try again/i }));

    expect(await screen.findByText(/you're all set/i)).toBeInTheDocument();
  });
  // ── W1 S3: back from POK's card page (the Billing page set the flag before leaving) ──────────────────────────────

  const SUBSCRIPTION = "http://localhost/api/v1/billing/subscription";

  it.each([
    ["Active", /your card is updated/i],
    ["PastDue", /card saved/i],
  ])("after a card change shows the card outcome from the subscription (%s), never the checkout check", async (status, title) => {
    server.use(http.get(SUBSCRIPTION, () => HttpResponse.json({ status })));
    markPokCardUpdateStarted();
    renderAt("/billing/pok-return?subscriptionId=sub-abc");

    expect(await screen.findByText(title)).toBeInTheDocument();
    if (status === "PastDue") expect(screen.getByText(/you can retry the payment from billing/i)).toBeInTheDocument();
    expect(finalizeCalls).toBe(0);
    expect(readPokCardUpdateFlag()).toBe(false); // applies to this one return only
  });

  it("after a card change from the fail URL says the card wasn't changed", async () => {
    markPokCardUpdateStarted();
    renderAt("/billing/pok-return?subscriptionId=sub-abc&failed=1");

    expect(await screen.findByText(/your card wasn't changed/i)).toBeInTheDocument();
    expect(finalizeCalls).toBe(0);
  });
});
