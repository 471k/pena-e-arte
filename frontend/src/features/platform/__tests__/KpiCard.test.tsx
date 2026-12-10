import { describe, it, expect } from "vitest";
import { render, screen } from "@testing-library/react";
import { MemoryRouter } from "react-router-dom";
import { KpiCard, type KpiAccent } from "../components/KpiCard";

// Accessibility cleanup (2026-11-04): the accent icon colours moved from hard-coded
// text-blue-500 / -amber-500 / -emerald-500 / -red-500 (2.19–3.38:1 on white, under even the
// 3:1 icon bar) to the semantic tokens. The label and value still render as text beside it.
describe("KpiCard note", () => {
  it("shows a note under the subtitle when given one, and nothing extra when not", () => {
    const { rerender } = render(
      <MemoryRouter>
        <KpiCard label="MRR" value="€0" subtitle="No MRR last month" note="Only EUR is counted." icon={<svg aria-hidden="true" />} />
      </MemoryRouter>,
    );
    expect(screen.getByText("Only EUR is counted.")).toBeInTheDocument();
    expect(screen.getByText("No MRR last month")).toBeInTheDocument();

    rerender(
      <MemoryRouter>
        <KpiCard label="MRR" value="€0" subtitle="No MRR last month" icon={<svg aria-hidden="true" />} />
      </MemoryRouter>,
    );
    expect(screen.queryByText("Only EUR is counted.")).toBeNull();
  });

  // B9: a second figure that cannot be added to the first (lek beside euros when no rate is stored).
  it("shows a second figure directly under the value, before the subtitle, and only when given one", () => {
    const { rerender } = render(
      <MemoryRouter>
        <KpiCard label="MRR" value="€392" secondaryValue="+ ALL 4,500" subtitle="No MRR last month" icon={<svg aria-hidden="true" />} />
      </MemoryRouter>,
    );
    const second = screen.getByText("+ ALL 4,500");
    expect(second.previousElementSibling).toHaveTextContent("€392");
    expect(second.nextElementSibling).toHaveTextContent("No MRR last month");
    // A figure, not a caption: it keeps the foreground colour.
    expect(second.className).not.toContain("text-muted-foreground");

    rerender(
      <MemoryRouter>
        <KpiCard label="MRR" value="€392" subtitle="No MRR last month" icon={<svg aria-hidden="true" />} />
      </MemoryRouter>,
    );
    expect(screen.queryByText("+ ALL 4,500")).toBeNull();
  });
});

describe("KpiCard accent colours", () => {
  it.each<[KpiAccent, string]>([
    ["default", "text-muted-foreground"],
    ["info", "text-info-text"],
    ["warning", "text-warning-text"],
    ["success", "text-success-text"],
    ["danger", "text-destructive-text"],
  ])("%s accent uses %s and keeps its label and value", (accent, cls) => {
    render(
      <MemoryRouter>
        <KpiCard label="Past due" value={3} accent={accent} icon={<svg data-testid="icon" aria-hidden="true" />} />
      </MemoryRouter>,
    );
    expect(screen.getByText("Past due")).toBeInTheDocument();
    expect(screen.getByText("3")).toBeInTheDocument();
    expect(screen.getByTestId("icon").parentElement).toHaveClass(cls);
  });
});
