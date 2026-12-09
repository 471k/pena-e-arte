import { describe, expect, it } from "vitest";
import { priceFor, purchasablePriceFor, type OwnerPlanPriceResponse, type OwnerPlanResponse } from "../billing.types";

// W7 (2 Dec 2026): the subscribe flow offers a plan price only when the server marks it purchasable. W9 (9 Dec
// 2026): that is the active free price only; a paid plan is bought at its POK price.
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
    ["paid, marked purchasable (an API from before W9)", monthly(49, true, true), true],
    ["paid", monthly(49, true, false), false],
    ["switched off", monthly(49, false, false), false],
  ])("%s", (_case, price, offered) => {
    expect(purchasablePriceFor(plan([price]), "Monthly")).toBe(offered ? price : undefined);
  });

  it("priceFor still returns an active paid price, so Billing can show the current plan", () => {
    const paid = monthly(49, true, false);
    expect(priceFor(plan([paid]), "Monthly")).toBe(paid);
  });
});
