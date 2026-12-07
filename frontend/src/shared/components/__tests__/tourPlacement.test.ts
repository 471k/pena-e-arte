import { describe, it, expect } from "vitest";
import { shiftIntoView } from "../tourPlacement";

// The tour popover is placed from an estimated height. At 200% text it is about three times taller than the
// estimate, and a popover under a nav row then ran off the bottom of the screen with its Next button out of reach
// (found by owner-phone-navigation.spec.ts at 768px when the quick-search row moved Dashboard one row down).
describe("shiftIntoView", () => {
  it("leaves a box that fits where it is", () => {
    expect(shiftIntoView(100, 340, 1024)).toBe(0);
  });

  it("moves a box that runs off the bottom up by exactly the overflow plus the margin", () => {
    // 408 to 1110 on a 1024px screen: 86px over, plus the 8px margin.
    expect(shiftIntoView(408, 1110, 1024)).toBe(-94);
  });

  it("a box that ends exactly at the margin doesn't move", () => {
    expect(shiftIntoView(700, 1016, 1024)).toBe(0);
  });

  it("a box taller than the screen keeps its top on screen: the rest scrolls", () => {
    expect(shiftIntoView(300, 1500, 1024)).toBe(-292);
  });

  it("moves a box that starts above the screen down to the margin", () => {
    expect(shiftIntoView(-40, 200, 1024)).toBe(48);
  });

  it("returns whole pixels", () => {
    expect(Number.isInteger(shiftIntoView(10.4, 1030.7, 1024))).toBe(true);
  });
});
