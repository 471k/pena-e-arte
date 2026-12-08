import { describe, it, expect } from "vitest";
import { render, screen } from "@testing-library/react";
import { CardTitle } from "@/shared/components/ui/card";

// A11Y2 (8 Dec 2026): a card title can be the page's h1. The level changes, the look does not.
describe("CardTitle heading level", () => {
  it("is an h3 unless told otherwise, as every card title was before", () => {
    render(<CardTitle>Payments</CardTitle>);
    expect(screen.getByRole("heading", { level: 3, name: "Payments" })).toBeInTheDocument();
  });

  it("as=\"h1\" renders a first-level heading with the same classes as the default", () => {
    render(
      <>
        <CardTitle className="text-sm">Default</CardTitle>
        <CardTitle as="h1" className="text-sm">Sign in</CardTitle>
      </>,
    );
    const h1 = screen.getByRole("heading", { level: 1, name: "Sign in" });
    expect(h1.tagName).toBe("H1");
    expect(h1.className).toBe(screen.getByRole("heading", { level: 3, name: "Default" }).className);
    // `as` is consumed by the component, not passed to the DOM.
    expect(h1).not.toHaveAttribute("as");
  });
});
