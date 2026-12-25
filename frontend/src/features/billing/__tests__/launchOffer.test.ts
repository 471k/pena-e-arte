import { describe, it, expect } from "vitest";
import { cardOffer, offerLastDayShort } from "@/features/billing/utils/launchOffer";
import type { OwnerPlanResponse } from "@/features/billing/billing.types";

// W1 S5a: which offer a plan card shows, and how its last day reads.

const END = "2027-02-15T23:00:00Z"; // 16 Feb 00:00 in Tirana
const BEFORE = Date.parse(END) - 60_000;

function plan(patch: Partial<OwnerPlanResponse> = {}): OwnerPlanResponse {
  return {
    id: "plan-solo", name: "Solo", yearlyDiscountPercent: 0, currency: "EUR", yearlySavingAmount: null, yearlyMonthsFree: null,
    allowBrandingRemoval: false, maxArtists: null, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: null,
    maxStorageGb: null, maxLocations: null, allowApiAccess: false, prioritySupport: false, allowMarketingCampaigns: false,
    prices: [],
    pokPrices: [{ interval: "Monthly", amount: 2000, currency: "ALL" }, { interval: "Yearly", amount: 20000, currency: "ALL" }],
    pokOffer: { percentOff: 80, endsAtUtc: END, prices: [{ interval: "Monthly", amount: 400, currency: "ALL" }] },
    ...patch,
  };
}

describe("cardOffer", () => {
  it("gives the offer amount and the standard price it replaces while the offer runs", () => {
    expect(cardOffer(plan(), "Monthly", BEFORE)).toEqual({ amount: 400, standardAmount: 2000, endsAtUtc: END });
  });

  it("hides an offer that has ended, even if the response still carries it", () => {
    expect(cardOffer(plan(), "Monthly", Date.parse(END))).toBeNull();
    expect(cardOffer(plan(), "Monthly", Date.parse(END) + 1)).toBeNull();
  });

  it("shows nothing for an interval the offer doesn't have, or with no standard price to strike through", () => {
    expect(cardOffer(plan(), "Yearly", BEFORE)).toBeNull();
    expect(cardOffer(plan({ pokPrices: [] }), "Monthly", BEFORE)).toBeNull();
    expect(cardOffer(plan({ pokOffer: null }), "Monthly", BEFORE)).toBeNull();
    expect(cardOffer(plan({ pokOffer: undefined }), "Monthly", BEFORE)).toBeNull();
  });

  it("takes the amount from the offer plan, never from percentOff", () => {
    const odd = plan({ pokOffer: { percentOff: 50, endsAtUtc: END, prices: [{ interval: "Monthly", amount: 400, currency: "ALL" }] } });
    expect(cardOffer(odd, "Monthly", BEFORE)?.amount).toBe(400);
  });
});

describe("offerLastDayShort", () => {
  it("names the Tirana day before the end instant", () => {
    expect(offerLastDayShort(END)).toBe("15 February");
  });

  it("names 25 January for production's end (LAUNCH-OFFER-END)", () => {
    expect(offerLastDayShort("2027-01-25T23:00:00Z")).toBe("25 January");
  });

  it("uses Tirana time in summer too (CEST)", () => {
    expect(offerLastDayShort("2027-04-29T22:00:00Z")).toBe("29 April"); // 30 Apr 00:00 CEST
  });
});
