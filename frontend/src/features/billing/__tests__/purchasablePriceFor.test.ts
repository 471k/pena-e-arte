import { describe, expect, it } from "vitest";
import { priceFor, purchasablePriceFor, type OwnerPlanPriceResponse, type OwnerPlanResponse } from "../billing.types";

// W7 (2 Dec 2026): the owner's plans carry no Stripe price id; the subscribe flow offers a price only when the
// server marks it purchasable (on sale, and free or linked to a Stripe price).
function plan(prices: OwnerPlanPriceResponse[]): OwnerPlanResponse {
  return {
    id: "plan-1", name: "Plan", yearlyDiscountPercent: 0, allowBrandingRemoval: false,
    maxArtists: null, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: null, maxStorageGb: null, maxLocations: null,
    allowApiAccess: false, prioritySupport: false, allowMarketingCampaigns: false,
    prices, yearlySavingAmount: null, yearlyMonthsFree: null, currency: "EUR",
  };
}

function monthly(price: number, isActive: boolean, isPurchasable: boolean): OwnerPlanPriceResponse {
  return { id: "price-m", interval: "Monthly", price, isActive, isPurchasable };
}

describe("purchasablePriceFor", () => {
  it.each([
    ["free", monthly(0, true, true), true],
    ["paid and linked", monthly(49, true, true), true],
    ["paid, not linked", monthly(49, true, false), false],
    ["switched off", monthly(49, false, false), false],
  ])("%s", (_case, price, offered) => {
    expect(purchasablePriceFor(plan([price]), "Monthly")).toBe(offered ? price : undefined);
  });

  it("priceFor still returns an active unlinked price, so Billing can show the current plan", () => {
    const unlinked = monthly(49, true, false);
    expect(priceFor(plan([unlinked]), "Monthly")).toBe(unlinked);
  });
});
