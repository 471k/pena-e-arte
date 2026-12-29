import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, waitFor, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { MemoryRouter } from "react-router-dom";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { platformApi } from "@/features/platform/platformApi";
import { RefundsCard } from "@/features/platform/components/RefundInvestigation";
import { refundsToPaySummary } from "@/features/platform/components/subscriptionConsequences";
import type { SubscriptionRefundListItem, SubscriptionRefundsResponse } from "@/features/platform/platform.types";

// W1 S4b: the admin Refunds card. "To pay" = refunds TattooOS owes by bank transfer after a POK card plan was cancelled.

const API = "http://localhost/api/v1";

const OWED: SubscriptionRefundListItem = {
  id: "r-1", studioId: "s-1", studioName: "Ink Soul", amount: 154, currency: "eur", rule: "YearlyFormula",
  method: "BankTransfer", status: "Pending", createdAt: "2026-11-01T10:00:00Z", dueBy: "2026-11-15T10:00:00Z",
  paidAt: null, transferReference: null,
};
const PAID: SubscriptionRefundListItem = {
  ...OWED, id: "r-2", studioName: "Black Rose", amount: 2000, currency: "all", status: "Succeeded",
  paidAt: "2026-12-02T09:00:00Z", transferReference: "TRF-2026-0042",
};

let toPay: SubscriptionRefundsResponse = { items: [OWED], totalCount: 1 };

const server = setupServer(
  http.get(`${API}/platform/refunds`, ({ request }) =>
    HttpResponse.json(new URL(request.url).searchParams.get("tab") === "Paid" ? { items: [PAID], totalCount: 1 } : toPay)),
  http.get(`${API}/platform/refunds/failed`, () => HttpResponse.json({ items: [], totalCount: 0 })),
  http.get(`${API}/platform/stats`, () => HttpResponse.json({ refundsOwedCount: 1, refundsOwedOldestDays: 35 })),
);

beforeAll(() => server.listen({ onUnhandledFrame: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); toPay = { items: [OWED], totalCount: 1 }; });
afterAll(() => server.close());

function renderCard() {
  const store = configureStore({
    reducer: { auth: authReducer, [platformApi.reducerPath]: platformApi.reducer },
    middleware: (gd) => gd().concat(platformApi.middleware),
  });
  render(<Provider store={store}><MemoryRouter><RefundsCard /></MemoryRouter></Provider>);
}

describe("RefundsCard (W1 S4b)", () => {
  it("heads with how many are to pay and the oldest one's age", async () => {
    renderCard();
    expect(await screen.findByTestId("refunds-to-pay-summary")).toHaveTextContent("1 to pay, oldest 35 days.");
  });

  it("doesn't say \"Nothing to pay\" while the numbers load, or when they can't be loaded", async () => {
    let answered = false;
    server.use(http.get(`${API}/platform/stats`, () => { answered = true; return new HttpResponse(null, { status: 500 }); }));
    renderCard();
    expect(screen.queryByText("Nothing to pay.")).not.toBeInTheDocument();
    await waitFor(() => expect(answered).toBe(true));
    expect(await screen.findByText("Ink Soul")).toBeInTheDocument();
    expect(screen.queryByText("Nothing to pay.")).not.toBeInTheDocument();
  });

  it("To pay: the studio, the amount, and the due date, marked overdue once past it", async () => {
    renderCard();
    expect(await screen.findByRole("link", { name: "Ink Soul" })).toHaveAttribute("href", "/platform/studios/s-1");
    expect(screen.getByText(/€154/)).toBeInTheDocument();
    expect(screen.getByText(/Cancellation · Owed since 1 Nov 2026 · overdue: was due by 15 Nov 2026/)).toBeInTheDocument();
  });

  it("W1 S4c: a refund owed after an upgrade says so", async () => {
    toPay = { items: [{ ...OWED, rule: "UpgradeUnusedDays", amount: 7.33 }], totalCount: 1 };
    renderCard();
    expect(await screen.findByText(/Upgrade, unused days · Owed since 1 Nov 2026/)).toBeInTheDocument();
  });

  it("W1 S4d: a first-month refund owed says so", async () => {
    toPay = { items: [{ ...OWED, rule: "FirstMonth", amount: 22 }], totalCount: 1 };
    renderCard();
    expect(await screen.findByText(/First month, in full · Owed since 1 Nov 2026/)).toBeInTheDocument();
  });

  it("Mark as paid needs the transfer reference, sends it trimmed, and the row leaves To pay", async () => {
    let posted: { url: string; body: unknown } | null = null;
    server.use(http.post(`${API}/platform/refunds/:id/mark-paid`, async ({ request }) => {
      posted = { url: request.url, body: await request.json() };
      toPay = { items: [], totalCount: 0 };
      return new HttpResponse(null, { status: 204 });
    }));
    const user = userEvent.setup();
    renderCard();

    await user.click(await screen.findByRole("button", { name: "Mark as paid" }));
    const group = screen.getByRole("group", { name: /Mark .*154.* to Ink Soul as paid/ });
    const confirm = within(group).getByRole("button", { name: "Mark as paid" });
    expect(confirm).toBeDisabled();
    expect(group).toHaveTextContent(/Never an account number/);

    await user.type(within(group).getByLabelText("Transfer reference"), "  TRF-2026-0042 ");
    await user.click(confirm);

    await waitFor(() => expect(posted).not.toBeNull());
    expect(posted!.url).toBe(`${API}/platform/refunds/r-1/mark-paid`);
    expect(posted!.body).toEqual({ reference: "TRF-2026-0042" });
    expect(await screen.findByText("No refunds to pay.")).toBeInTheDocument();
  });

  it("an account number typed as the reference: the server's refusal is shown and nothing changes", async () => {
    server.use(http.post(`${API}/platform/refunds/:id/mark-paid`, () => HttpResponse.json(
      { status: 422, message: "Enter the transfer's reference, not an account number" }, { status: 422 })));
    const user = userEvent.setup();
    renderCard();

    await user.click(await screen.findByRole("button", { name: "Mark as paid" }));
    const group = screen.getByRole("group", { name: /to Ink Soul as paid/ });
    await user.type(within(group).getByLabelText("Transfer reference"), "AL47 2121 1009 0000 0002 3569 8741");
    await user.click(within(group).getByRole("button", { name: "Mark as paid" }));

    expect(await within(group).findByRole("alert")).toHaveTextContent("Enter the transfer's reference, not an account number");
    expect(screen.getByRole("link", { name: "Ink Soul" })).toBeInTheDocument();
  });

  it("Paid: the last 90 days, with when and the reference", async () => {
    const user = userEvent.setup();
    renderCard();
    await user.click(await screen.findByRole("tab", { name: "Paid" }));

    expect(await screen.findByRole("link", { name: "Black Rose" })).toBeInTheDocument();
    expect(screen.getByText(/Paid 2 Dec 2026 · reference TRF-2026-0042/)).toBeInTheDocument();
  });
});

describe("refundsToPaySummary", () => {
  it.each([
    [undefined, undefined, "Nothing to pay."],
    [0, null, "Nothing to pay."],
    [1, 1, "1 to pay, oldest 1 day."],
    [3, 0, "3 to pay, oldest 0 days."],
    [2, null, "2 to pay."],
  ])("%s owed, oldest %s days -> %s", (count, oldest, expected) => {
    expect(refundsToPaySummary(count, oldest)).toBe(expected);
  });
});
