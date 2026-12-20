import { describe, it, expect } from "vitest";
import { render, screen } from "@testing-library/react";
import { Input } from "@/shared/components/ui/input";
import { Textarea } from "@/shared/components/ui/textarea";
import { Select, SelectTrigger, SelectValue } from "@/shared/components/ui/select";

// DISCOVER-LEFTOVERS (20 Dec 2026): `ring-destructive` is the colour of a filled button, too dark to see on a dark
// canvas, so a focused invalid field looked unfocused there. The ring takes the readable red. What the browser paints
// is checked in e2e/accessibility.spec.ts.
describe("the focus ring of an invalid field", () => {
  it.each([
    ["Input", "aria-invalid:focus-visible:ring", () => render(<Input aria-label="Field" aria-invalid="true" />)],
    ["Textarea", "aria-invalid:focus-visible:ring", () => render(<Textarea aria-label="Field" aria-invalid="true" />)],
    ["SelectTrigger", "aria-invalid:focus:ring", () => render(
      <Select><SelectTrigger aria-label="Field" aria-invalid="true"><SelectValue /></SelectTrigger></Select>)],
  ])("%s uses the destructive text colour, not the fill", (_name, ring, show) => {
    show();
    const classes: DOMTokenList = screen.getByLabelText("Field").classList;
    expect(classes).toContain(`${ring}-destructive-text`);
    expect(classes).not.toContain(`${ring}-destructive`);
  });
});
