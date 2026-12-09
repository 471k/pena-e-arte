import { describe, it, expect } from "vitest";
import { showCancelExportLineFrom, trialDaysFrom, trialEndsOnFreeFrom } from "@/features/public/components/pricing/pricingPlans";
import { TRIAL_DAYS } from "@/features/public/pricingCopy";
import type { PublicPlanResponse } from "@/features/public/publicApi";

// W2: PublicPlanResponse.TrialDays (14 on paid plans, null on Free). The page reads the first paid plan's value.

const plan = (name: string, monthly: number, trialDays?: number | null): PublicPlanResponse => ({
  name, currency: "EUR", prices: [{ interval: "Monthly", price: monthly }], yearlyMonthsFree: null,
  allowBrandingRemoval: false, allowMarketingCampaigns: false, allowApiAccess: false,
  maxArtists: 1, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: null, maxStorageGb: 1, maxLocations: null,
  ...(trialDays === undefined ? {} : { trialDays }),
});

describe("trialDaysFrom", () => {
  it("keeps 14 as the fallback", () => {
    expect(TRIAL_DAYS).toBe(14);
  });

  it("takes the first paid plan's trialDays, ignoring Free", () => {
    expect(trialDaysFrom([plan("Free", 0, 99), plan("Solo", 19, 21), plan("Studio", 39, 30)])).toBe(21);
  });

  it.each([
    ["no plans (still loading)", []],
    ["the field absent", [plan("Free", 0), plan("Solo", 19)]],
    ["only Free carries it", [plan("Free", 0, 14), plan("Solo", 19, null)]],
    ["a fraction", [plan("Solo", 19, 7.5)]],
    ["zero", [plan("Solo", 19, 0)]],
    ["a negative", [plan("Solo", 19, -1)]],
    ["no paid plan at all", [plan("Free", 0, 21)]],
  ])("falls back to 14 with %s", (_label, plans) => {
    expect(trialDaysFrom(plans)).toBe(14);
  });
});

// LP2 (5 Dec): PublicPlanResponse.TrialEndsOnFree, set by the server from the billing provider.
describe("trialEndsOnFreeFrom", () => {
  const withFlag = (flag?: boolean): PublicPlanResponse => ({ ...plan("Solo", 22), ...(flag === undefined ? {} : { trialEndsOnFree: flag }) });

  it("is true when any plan says true (POK mode)", () => {
    expect(trialEndsOnFreeFrom([withFlag(true), withFlag(true)])).toBe(true);
    expect(trialEndsOnFreeFrom([withFlag(false), withFlag(true)])).toBe(true);
  });

  it("is false when every plan says false (Stripe mode)", () => {
    expect(trialEndsOnFreeFrom([withFlag(false), withFlag(false)])).toBe(false);
  });

  it("is false when the field is absent, and with no plans: the safe default (today's Stripe facts)", () => {
    expect(trialEndsOnFreeFrom([withFlag(), withFlag()])).toBe(false);
    expect(trialEndsOnFreeFrom([])).toBe(false);
  });
});

// D29 step 1: PublicPlanResponse.ShowCancelExportLine, set by the server from Pricing:ShowCancelExportLine.
describe("showCancelExportLineFrom", () => {
  const withFlag = (flag?: boolean): PublicPlanResponse => ({ ...plan("Solo", 22), ...(flag === undefined ? {} : { showCancelExportLine: flag }) });

  it("is true when any plan says true (the setting is on)", () => {
    expect(showCancelExportLineFrom([withFlag(true), withFlag(true)])).toBe(true);
    expect(showCancelExportLineFrom([withFlag(false), withFlag(true)])).toBe(true);
  });

  it("is false when every plan says false (the setting is off)", () => {
    expect(showCancelExportLineFrom([withFlag(false), withFlag(false)])).toBe(false);
  });

  it("is false when the field is absent, and with no plans: the safe default (no line)", () => {
    expect(showCancelExportLineFrom([withFlag(), withFlag()])).toBe(false);
    expect(showCancelExportLineFrom([])).toBe(false);
  });
});
