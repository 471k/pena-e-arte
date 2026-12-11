import { describe, it, expect, beforeAll, afterEach, afterAll } from "vitest";
import { render, screen, cleanup, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { Provider } from "react-redux";
import { configureStore } from "@reduxjs/toolkit";
import { http, HttpResponse } from "msw";
import { setupServer } from "msw/node";

import authReducer from "@/features/auth/authSlice";
import { platformApi } from "@/features/platform/platformApi";
import { MrrMovementsChart } from "@/features/platform/components/MrrMovementsChart";
import type { MrrMovementAmounts, MrrMovementsDataPoint } from "@/features/platform/platform.types";

const server = setupServer();

beforeAll(() => server.listen({ onUnhandledRequest: "error" }));
afterEach(() => { server.resetHandlers(); cleanup(); });
afterAll(() => server.close());

const NONE: MrrMovementAmounts = { new: 0, expansion: 0, reactivation: 0, contraction: 0, churn: 0, currencyChange: 0, net: 0 };

function month(name: string, euro: Partial<MrrMovementAmounts>, lek?: Partial<MrrMovementAmounts>): MrrMovementsDataPoint {
  return { month: name, ...NONE, ...euro, lek: { ...NONE, ...lek } };
}

function renderChart(points: MrrMovementsDataPoint[]): void {
  server.use(http.get("http://localhost/api/v1/platform/mrr-movements", () => HttpResponse.json(points)));
  const store = configureStore({
    reducer: { auth: authReducer, [platformApi.reducerPath]: platformApi.reducer },
    middleware: (gd) => gd().concat(platformApi.middleware),
  });
  render(<Provider store={store}><MrrMovementsChart /></Provider>);
}

const GROUP = { name: "Currency shown in the MRR movements" };

// Intl puts a no-break space between "ALL" and the number.
const titlesOf = (chart: HTMLElement): string[] =>
  Array.from(chart.querySelectorAll("title")).map((t) => (t.textContent ?? "").replace(/\u00a0/g, " "));

describe("MrrMovementsChart currencies (MRR2)", () => {
  it("without lek it is the euro chart, with no switch and no note, also when an older API sends no lek at all", async () => {
    renderChart([{ month: "2026-12", new: 59, expansion: 0, reactivation: 0, contraction: 0, churn: 0, net: 59 }]);

    expect(await screen.findByRole("img", { name: "MRR movements by month" })).toBeInTheDocument();
    expect(screen.queryByRole("group", GROUP)).toBeNull();
    expect(screen.queryByText(/charted apart/)).toBeNull();
    expect(screen.queryByText("Currency change")).toBeNull();
  });

  it("opens on lek when lek is all that moved", async () => {
    renderChart([month("2026-11", {}), month("2026-12", {}, { new: 400, net: 400 })]);

    const chart = await screen.findByRole("img", { name: "MRR movements by month in lek" });
    expect(within(await screen.findByRole("group", GROUP)).getByRole("button", { name: "Lek" })).toHaveAttribute("aria-pressed", "true");
    expect(within(chart).getByText("ALL")).toBeInTheDocument();
    expect(chart.textContent).not.toContain("€");
    expect(titlesOf(chart)[1]).toContain("New ALL 400, ");
    expect(titlesOf(chart)[1]).toContain("Net ALL 400");
  });

  it("opens on euros when both moved, and the switch redraws it in lek", async () => {
    renderChart([month("2026-12", { new: 59, net: 59 }, { churn: -4000, net: -4000 })]);

    const euro = await screen.findByRole("img", { name: "MRR movements by month" });
    expect(titlesOf(euro)[0]).toContain("New €59.00");
    expect(titlesOf(euro)[0]).not.toContain("ALL");
    expect(screen.getByText("Euros and lek are charted apart. Nothing is converted.")).toBeInTheDocument();

    await userEvent.setup().click(screen.getByRole("button", { name: "Lek" }));
    const lek = screen.getByRole("img", { name: "MRR movements by month in lek" });
    expect(titlesOf(lek)[0]).toContain("Churn -ALL 4,000");
    expect(within(lek).getByText("-4.0k")).toBeInTheDocument();
  });

  it("leaves out the zero label when it would be drawn over the end of the scale", async () => {
    renderChart([month("2026-11", { new: 1000, net: 1000 }), month("2026-12", { churn: -10, net: -10 })]);

    const chart = await screen.findByRole("img", { name: "MRR movements by month" });
    expect(within(chart).getByText("-€10")).toBeInTheDocument();
    expect(within(chart).queryByText("€0")).toBeNull();
  });

  it("the currency with nothing in it says so, and the switch stays", async () => {
    renderChart([month("2026-12", {}, { new: 400, net: 400 })]);

    await userEvent.setup().click(await screen.findByRole("button", { name: "Euro" }));

    expect(screen.getByText("No movements in euros in these months.")).toBeInTheDocument();
    expect(screen.getByRole("group", GROUP)).toBeInTheDocument();
  });

  it("draws a studio's move from euros to lek down in one currency and up in the other, and names it", async () => {
    renderChart([month("2026-12", { currencyChange: -49, net: -49 }, { currencyChange: 4000, net: 4000 })]);

    const legend = await screen.findByRole("list", { name: /legend/i });
    expect(within(legend).getByText("Currency change")).toBeInTheDocument();
    const euro = screen.getByRole("img", { name: "MRR movements by month" });
    expect(titlesOf(euro)[0]).toContain("Currency change -€49.00, Net -€49.00");
    const barOf = (chart: HTMLElement) => {
      const bar = chart.querySelector("rect.fill-slate-500")!;
      return { top: Number(bar.getAttribute("y")), height: Number(bar.getAttribute("height")) };
    };
    const zeroLine = (chart: HTMLElement) => Number(chart.querySelector("line")!.getAttribute("y1"));
    expect(barOf(euro).height).toBeGreaterThan(0);
    expect(barOf(euro).top).toBeCloseTo(zeroLine(euro)); // hangs from the zero line

    await userEvent.setup().click(screen.getByRole("button", { name: "Lek" }));
    const lek = screen.getByRole("img", { name: "MRR movements by month in lek" });
    expect(barOf(lek).top + barOf(lek).height).toBeCloseTo(zeroLine(lek)); // stands on it
  });
});
