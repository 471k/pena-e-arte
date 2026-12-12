import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { platformApi } from "@/features/platform/platformApi";
import { MrrChart } from "@/features/platform/components/MrrChart";
import type { MrrDataPoint } from "@/features/platform/platform.types";

const server = setupServer();

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

function serveHistory(points: MrrDataPoint[]): void {
  server.use(http.get("http://localhost/api/v1/platform/mrr-history", () => HttpResponse.json(points)));
}

function renderChart(): void {
  const store = configureStore({
    reducer: {
      auth:                      authReducer,
      [platformApi.reducerPath]: platformApi.reducer,
    },
    middleware: (gd) => gd().concat(platformApi.middleware),
  });
  render(
    <Provider store={store}>
      <MrrChart />
    </Provider>,
  );
}

describe("MrrChart y-axis", () => {
  it("shows only a €0 baseline when every month is zero", async () => {
    serveHistory([
      { month: "2026-08", mrr: 0, isEstimated: true },
      { month: "2026-09", mrr: 0, isEstimated: true },
      { month: "2026-10", mrr: 0, isEstimated: true },
    ]);
    renderChart();

    expect(await screen.findByText("€0")).toBeInTheDocument();
    // The scale is floored at 1, which used to produce two identical "€1" labels.
    expect(screen.queryByText("€1")).not.toBeInTheDocument();
  });

  it("shows baseline, midpoint and top labels when there is revenue", async () => {
    serveHistory([
      { month: "2026-08", mrr: 100, isEstimated: false },
      { month: "2026-09", mrr: 200, isEstimated: false },
      { month: "2026-10", mrr: 400, isEstimated: false },
    ]);
    renderChart();

    expect(await screen.findByText("€0")).toBeInTheDocument();
    expect(screen.getByText("€200")).toBeInTheDocument();
    expect(screen.getByText("€400")).toBeInTheDocument();
  });
});

// B9 (8 Dec 2026): plans are billed in euros or in lek. The chart shows one currency at a time.
describe("MrrChart currencies", () => {
  const MIXED: MrrDataPoint[] = [
    { month: "2026-10", mrr: 100, isEstimated: false, mrrLek: 0 },
    { month: "2026-11", mrr: 200, isEstimated: false, mrrLek: 2000 },
    { month: "2026-12", mrr: 400, isEstimated: false, mrrLek: 4000 },
  ];

  it("offers no currency switch when no month has lek, with or without the lek field", async () => {
    serveHistory([
      { month: "2026-11", mrr: 200, isEstimated: false },
      { month: "2026-12", mrr: 400, isEstimated: false, mrrLek: 0 },
    ]);
    renderChart();

    expect(await screen.findByRole("img", { name: "MRR trend" })).toBeInTheDocument();
    expect(screen.queryByRole("group", { name: "Currency shown in the MRR trend" })).toBeNull();
    expect(screen.getByText("All figures recorded.")).toBeInTheDocument();
  });

  it("opens on euros when there is euro revenue, and the switch says which currency is shown", async () => {
    serveHistory(MIXED);
    renderChart();

    const group = await screen.findByRole("group", { name: "Currency shown in the MRR trend" });
    expect(within(group).getByRole("button", { name: "Euro" })).toHaveAttribute("aria-pressed", "true");
    expect(within(group).getByRole("button", { name: "Lek" })).toHaveAttribute("aria-pressed", "false");
    expect(screen.getByRole("img", { name: "MRR trend" })).toBeInTheDocument();
    expect(screen.getByText("€400")).toBeInTheDocument();
    expect(screen.getByText("EUR")).toBeInTheDocument(); // the axis label
    // The euro scale holds the euro series only: 4,000 lek did not stretch it.
    expect(screen.queryByText("€4.0k")).toBeNull();
    expect(screen.getByText(/Euros and lek are charted apart\. The MRR card's lek and euro totals are not charted\./)).toBeInTheDocument();
  });

  it("switching to lek redraws the chart in lek, every point an estimate, with no euro label left", async () => {
    serveHistory(MIXED);
    renderChart();

    await userEvent.setup().click(await screen.findByRole("button", { name: "Lek" }));

    const chart = screen.getByRole("img", { name: "MRR trend in lek" });
    expect(screen.getByRole("button", { name: "Lek" })).toHaveAttribute("aria-pressed", "true");
    expect(within(chart).getByText("ALL")).toBeInTheDocument(); // the axis label
    expect(within(chart).getByText("4.0k")).toBeInTheDocument();
    expect(within(chart).getByText("2.0k")).toBeInTheDocument();
    expect(within(chart).queryByText(/€/)).toBeNull();
    // These points don't say whether lek was recorded (an older API), so all three are estimates, whatever the euro
    // ones are.
    expect(chart.querySelectorAll('circle[data-estimated="true"]')).toHaveLength(3);
    expect(screen.getByText(/^Hollow points and dashed lines are estimated from current subscriptions/)).toBeInTheDocument();
  });

  it("lek points recorded in the ledger are solid, each currency by its own history", async () => {
    serveHistory([
      { month: "2026-11", mrr: 200, isEstimated: false, mrrLek: 2000, isLekEstimated: true },
      { month: "2026-12", mrr: 400, isEstimated: false, mrrLek: 4000, isLekEstimated: false },
    ]);
    renderChart();

    expect(await screen.findByText(/^All figures recorded\./)).toBeInTheDocument(); // euros
    await userEvent.setup().click(screen.getByRole("button", { name: "Lek" }));

    const chart = screen.getByRole("img", { name: "MRR trend in lek" });
    expect(chart.querySelectorAll('circle[data-estimated="true"]')).toHaveLength(1);
    expect(screen.getByText(/^Hollow points and dashed lines are estimated/)).toBeInTheDocument();
  });

  it("opens on lek when lek is all there is, instead of an empty euro chart", async () => {
    serveHistory([
      { month: "2026-11", mrr: 0, isEstimated: true, mrrLek: 0 },
      { month: "2026-12", mrr: 0, isEstimated: true, mrrLek: 4500 },
    ]);
    renderChart();

    expect(await screen.findByRole("img", { name: "MRR trend in lek" })).toBeInTheDocument();
    expect(screen.getByRole("button", { name: "Lek" })).toHaveAttribute("aria-pressed", "true");
    expect(screen.getByText("4.5k")).toBeInTheDocument();
  });
});
