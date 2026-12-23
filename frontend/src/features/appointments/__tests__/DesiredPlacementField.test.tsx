import { describe, it, expect, vi, afterEach } from "vitest";
import { render, screen, cleanup } from "@testing-library/react";
import userEvent from "@testing-library/user-event";

import { BACK_ZONES } from "@/features/clients/components/BodyMap";
import { DesiredPlacementField } from "@/features/appointments/components/DesiredPlacementField";

afterEach(() => cleanup());

describe("DesiredPlacementField", () => {
  it("is a group named by its question (C10: the old label pointed at an id nothing carried)", () => {
    render(<DesiredPlacementField locations={[]} onChange={vi.fn()} />);
    expect(screen.getByRole("group", { name: "Where on your body?" }))
      .toHaveAccessibleDescription("Choose as many areas as you need, on the figure or in the list.");
  });

  it("tells the person that left and right are their own", () => {
    render(<DesiredPlacementField locations={[]} onChange={vi.fn()} />);
    expect(screen.getByText("Your left")).toBeInTheDocument();
    expect(screen.getByText("Your right")).toBeInTheDocument();
  });

  it("calls onChange when a placement is ticked", async () => {
    const onChange = vi.fn();
    const user = userEvent.setup();
    render(<DesiredPlacementField locations={[]} onChange={onChange} />);

    await user.click(screen.getByRole("checkbox", { name: "Chest, front" }));

    expect(onChange).toHaveBeenCalledWith(["chest"]);
  });

  it("lists one side at a time, and names what is chosen on both", async () => {
    const user = userEvent.setup();
    render(<DesiredPlacementField locations={["left_forearm", "neck_back"]} onChange={vi.fn()} />);
    expect(screen.getByRole("checkbox", { name: "Left forearm, front" })).toBeChecked();
    expect(screen.queryByRole("checkbox", { name: /, back$/ })).not.toBeInTheDocument();
    const chosen = screen.getByText(/^Chosen:/).parentElement;
    expect(chosen).toHaveTextContent("Chosen: Left forearm, front; Neck, back");

    await user.click(screen.getByRole("button", { name: "Back of the body" }));
    expect(screen.queryByRole("checkbox", { name: /, front$/ })).not.toBeInTheDocument();
    expect(screen.getAllByRole("checkbox")).toHaveLength(BACK_ZONES.length);
    expect(screen.getByRole("checkbox", { name: "Upper back" })).toBeInTheDocument();
    expect(chosen).toHaveTextContent("Chosen: Left forearm, front; Neck, back");
  });

  it("with the keyboard: Space ticks an area and the focus stays on it", async () => {
    const onChange = vi.fn();
    const user = userEvent.setup();
    const { rerender } = render(<DesiredPlacementField locations={[]} onChange={onChange} />);
    const chest = screen.getByRole("checkbox", { name: "Chest, front" });
    chest.focus();
    await user.keyboard(" ");
    expect(onChange).toHaveBeenCalledWith(["chest"]);
    rerender(<DesiredPlacementField locations={["chest"]} onChange={onChange} />);
    expect(chest).toBeChecked();
    expect(chest).toHaveFocus();
    await user.tab();
    expect(screen.getAllByRole("checkbox")).toContain(document.activeElement);
  });

  it("the figure has no text in it", () => {
    render(<DesiredPlacementField locations={[]} onChange={vi.fn()} />);
    expect(screen.getByTestId("body-map-figure").querySelector("text")).toBeNull();
  });
});
