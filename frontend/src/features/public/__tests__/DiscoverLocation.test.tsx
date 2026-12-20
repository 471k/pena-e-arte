import { afterEach, describe, expect, it, vi } from "vitest";
import { cleanup, render, screen, within } from "@testing-library/react";
import userEvent from "@testing-library/user-event";
import { DiscoverLocation } from "@/features/public/components/DiscoverLocation";
import type { RadiusChoice } from "@/features/public/discoverLocation";

function renderButton(props: Partial<React.ComponentProps<typeof DiscoverLocation>> = {}) {
  const handlers = { onPlace: vi.fn(), onRadius: vi.fn(), onNoCity: vi.fn(), onUseMyLocation: vi.fn() };
  render(<DiscoverLocation city="Tirana" radius={50} locating={false} hasGeo {...handlers} {...props} />);
  return handlers;
}

afterEach(cleanup);

describe("DiscoverLocation", () => {
  it.each<[string, RadiusChoice, boolean, string]>([
    ["Tirana", 50,         false, "Near Tirana · 50 km"],
    ["Tirana", "anywhere", false, "Tirana · Anywhere"],
    ["",       25,         false, "Near you · 25 km"],
    ["",       "anywhere", false, "Anywhere"],
    ["",       50,         true,  "Finding your location…"],
  ])("city '%s', %s, locating %s: the visible text is the accessible name (WCAG 2.5.3)", (city, radius, locating, text) => {
    renderButton({ city, radius, locating });
    const button = screen.getByRole("button", { name: text });
    expect(button).toHaveTextContent(text);
    expect(button).not.toHaveAttribute("aria-label");
    expect(button).toHaveAttribute("aria-haspopup", "dialog");
  });

  it("the arrow keys move between the distances: they are real radio buttons in one group", async () => {
    const user = userEvent.setup();
    const { onRadius } = renderButton();
    await user.click(screen.getByRole("button", { name: /Near Tirana/ }));
    const group = screen.getByRole("radiogroup", { name: "How far" });
    within(group).getByRole("radio", { name: "50 km" }).focus();
    await user.keyboard("{ArrowRight}");
    expect(within(group).getByRole("radio", { name: "100 km" })).toBeChecked();
    await user.click(screen.getByRole("button", { name: "Show results" }));
    expect(onRadius).toHaveBeenCalledExactlyOnceWith(100);
  });

  it("'Use my location' passes the distance on screen and closes", async () => {
    const user = userEvent.setup();
    const { onUseMyLocation } = renderButton();
    await user.click(screen.getByRole("button", { name: /Near Tirana/ }));
    await user.click(screen.getByRole("radio", { name: "10 km" }));
    await user.click(screen.getByRole("button", { name: "Use my location" }));
    expect(onUseMyLocation).toHaveBeenCalledExactlyOnceWith(10);
    expect(screen.queryByRole("dialog")).not.toBeInTheDocument();
  });

  it("Cancel changes nothing, and the picker opens again on what the page shows", async () => {
    const user = userEvent.setup();
    const handlers = renderButton();
    await user.click(screen.getByRole("button", { name: /Near Tirana/ }));
    await user.type(screen.getByLabelText("City or town"), "xyz");
    await user.click(screen.getByRole("radio", { name: "10 km" }));
    await user.click(screen.getByRole("button", { name: "Cancel" }));
    for (const handler of Object.values(handlers)) expect(handler).not.toHaveBeenCalled();
    await user.click(screen.getByRole("button", { name: /Near Tirana/ }));
    expect(screen.getByLabelText("City or town")).toHaveValue("Tirana");
    expect(screen.getByRole("radio", { name: "50 km" })).toBeChecked();
  });
});
