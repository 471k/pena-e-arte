import { describe, it, expect } from "vitest";
import { breakableAtCurrency } from "../components/pricing/priceText";

// FU11: the big price may wrap between the currency and the amount, and nowhere else. Whether it then fits a 320px
// card is real layout (e2e/public-pages-reflow.spec.ts); here: where the one break opportunity is.
describe("breakableAtCurrency", () => {
  it("turns the no-break space after a leading currency code into an ordinary space", () => {
    expect(breakableAtCurrency("ALL\u00a02,000")).toBe("ALL 2,000");
  });

  it("does the same before a trailing currency", () => {
    expect(breakableAtCurrency("2.000\u00a0ALL")).toBe("2.000 ALL");
  });

  it("never opens a break inside the number, even when its thousands separator is a no-break space", () => {
    expect(breakableAtCurrency("ALL\u00a012\u00a0000,50")).toBe("ALL 12\u00a0000,50");
    expect(breakableAtCurrency("12\u00a0000,50\u00a0ALL")).toBe("12\u00a0000,50 ALL");
  });

  it.each(["\u20ac22", "\u20ac1,234.50", "Free", ""])("leaves %j as it is", (text) => {
    expect(breakableAtCurrency(text)).toBe(text);
  });
});
