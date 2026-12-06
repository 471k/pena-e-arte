import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { reportsApi } from "@/features/reports/reportsApi";
import { MonthlySummaryCard } from "@/features/reports/components/MonthlySummaryCard";
import { monthLabel } from "@/features/reports/components/monthLabel";
import type { OwnerMonthlySummary } from "@/features/reports/report.types";
import { Role } from "@/shared/types/roles";

type AuthState = ReturnType<typeof authReducer>;

const URL = "http://localhost/api/v1/reports/monthly-summaries";

const NOVEMBER: OwnerMonthlySummary = {
  month: "2026-11",
  depositsKeptCount: 3,
  depositsKeptAmount: 120,
  currency: "EUR",
  depositsOtherCurrencyCount: 1,
  afterHoursBookingsCount: 7,
  remindersSentSms: 12,
  remindersSentEmail: 30,
  generatedAt: "2026-12-01T07:00:00Z",
};

const server = setupServer();
beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => {
  server.resetHandlers();
  cleanup();
});
afterAll(() => server.close());

function renderCard() {
  const auth: AuthState = {
    user: { id: "u1", email: "owner@example.test" },
    token: "t",
    refreshToken: null,
    tenantId: "s-001",
    role: Role.Owner,
    pendingReferralCode: null,
    impersonation: null,
  };
  const store = configureStore({
    reducer: { auth: authReducer, [reportsApi.reducerPath]: reportsApi.reducer },
    middleware: (gd) => gd().concat(reportsApi.middleware),
    preloadedState: { auth },
  });
  render(
    <Provider store={store}>
      <MonthlySummaryCard />
    </Provider>,
  );
}

describe("MonthlySummaryCard", () => {
  it("shows the three numbers per month, the reminder split and the other-currency note", async () => {
    server.use(http.get(URL, () => HttpResponse.json([NOVEMBER, { ...NOVEMBER, month: "2026-10", depositsKeptCount: 1, depositsOtherCurrencyCount: 0 }])));
    renderCard();

    const row = await screen.findByRole("row", { name: /November 2026/ });
    expect(within(row).getByText(/3 · €120/)).toBeInTheDocument();
    expect(within(row).getByText("+1 in another currency")).toBeInTheDocument();
    expect(within(row).getByText("7")).toBeInTheDocument();
    expect(within(row).getByText("42")).toBeInTheDocument();
    expect(within(row).getByText("12 text · 30 email")).toBeInTheDocument();
    const rows = screen.getAllByRole("row");
    expect(rows[1]).toHaveTextContent("November 2026");
    expect(rows[2]).toHaveTextContent("October 2026");
    expect(within(rows[2]).queryByText(/another currency/)).not.toBeInTheDocument();
  });

  it("shows lek whole", async () => {
    server.use(http.get(URL, () => HttpResponse.json([{ ...NOVEMBER, currency: "ALL", depositsKeptAmount: 4537.6, depositsOtherCurrencyCount: 0 }])));
    renderCard();

    const row = await screen.findByRole("row", { name: /November 2026/ });
    expect(within(row).getByText(/4,538/)).toBeInTheDocument();
    expect(within(row).queryByText(/4,537\.6/)).not.toBeInTheDocument();
  });

  it("says when the first summary arrives when there is none yet, and keeps the definitions", async () => {
    server.use(http.get(URL, () => HttpResponse.json([])));
    renderCard();

    expect(await screen.findByText("Your first summary arrives on the 1st of next month.")).toBeInTheDocument();
    expect(screen.getByText(/Recorded numbers only, no estimates/)).toBeInTheDocument();
    expect(screen.queryByRole("table")).not.toBeInTheDocument();
  });

  it("shows an error with a retry that loads the summaries", async () => {
    let calls = 0;
    server.use(http.get(URL, () => (++calls === 1 ? new HttpResponse(null, { status: 500 }) : HttpResponse.json([NOVEMBER]))));
    renderCard();

    await userEvent.click(await screen.findByRole("button", { name: "Try again" }));

    expect(await screen.findByRole("row", { name: /November 2026/ })).toBeInTheDocument();
    expect(screen.queryByText("Couldn't load your monthly summaries.")).not.toBeInTheDocument();
  });

  it("shows a placeholder while loading", () => {
    server.use(http.get(URL, () => new Promise<never>(() => {})));
    renderCard();

    expect(screen.getByTestId("monthly-summary-card").querySelector("[data-slot='skeleton'], .animate-pulse")).not.toBeNull();
  });

  it("reads the month as a calendar month", () => {
    expect(monthLabel("2026-01")).toBe("January 2026");
    expect(monthLabel("2026-12")).toBe("December 2026");
  });
});
