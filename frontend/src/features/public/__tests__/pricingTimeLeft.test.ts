import { describe, it, expect } from "vitest";
import { formatTimeLeft, latestOfferEnd, offerLastDay } from "@/features/public/components/pricing/pricingPlans";
import type { PublicPlanResponse } from "@/features/public/publicApi";

// LP2 phase 5: the launch-offer countdown's time maths (UTC instants only), and phase 5b: the offer's last day.

const NOW = new Date("2027-01-10T12:00:00Z");
const after = (ms: number): string => new Date(NOW.getTime() + ms).toISOString();
const MIN = 60_000;
const H = 60 * MIN;
const D = 24 * H;

describe("formatTimeLeft", () => {
  it("over 48 hours: days and hours", () => {
    expect(formatTimeLeft(after(3 * D + 4 * H), NOW)).toBe("3 days 4 h");
    expect(formatTimeLeft(after(12 * D + 4 * H + 30 * MIN), NOW)).toBe("12 days 4 h");
    expect(formatTimeLeft(after(2 * D), NOW)).toBe("2 days");
  });

  it("more than a month: still days and hours (production's end, LAUNCH-OFFER-END)", () => {
    expect(formatTimeLeft("2027-01-25T23:00:00Z", new Date("2026-12-24T19:00:00Z"))).toBe("32 days 4 h");
  });

  it("under 48 hours: hours and minutes", () => {
    expect(formatTimeLeft(after(47 * H + 59 * MIN), NOW)).toBe("47 h 59 min");
    expect(formatTimeLeft(after(5 * H), NOW)).toBe("5 h");
    expect(formatTimeLeft(after(60 * MIN), NOW)).toBe("1 h");
  });

  it("under an hour: minutes, never seconds", () => {
    expect(formatTimeLeft(after(59 * MIN), NOW)).toBe("59 min");
    expect(formatTimeLeft(after(59 * MIN + 1), NOW)).toBe("1 h");
  });

  it("rounds up, so a live offer never reads 0 min", () => {
    expect(formatTimeLeft(after(30_000), NOW)).toBe("1 min");
    expect(formatTimeLeft(after(1), NOW)).toBe("1 min");
  });

  it("at or past the end: null", () => {
    expect(formatTimeLeft(after(0), NOW)).toBeNull();
    expect(formatTimeLeft(after(-MIN), NOW)).toBeNull();
    expect(formatTimeLeft("not a date", NOW)).toBeNull();
  });

  it("a daylight-saving change in Europe/Tirane in between doesn't skew it (UTC maths)", () => {
    // Tirane moves to summer time on 28 Mar 2027 at 01:00 UTC; local wall-clock arithmetic would gain or lose an hour.
    const before = new Date("2027-03-27T12:00:00Z");
    expect(formatTimeLeft("2027-03-30T16:00:00Z", before)).toBe("3 days 4 h");
    // and across the autumn change (31 Oct 2027, 01:00 UTC)
    expect(formatTimeLeft("2027-10-31T03:00:00Z", new Date("2027-10-30T23:00:00Z"))).toBe("4 h");
  });
});

describe("latestOfferEnd", () => {
  const plan = (endsAtUtc?: string): PublicPlanResponse => ({
    name: "P", currency: "ALL", prices: [], yearlyMonthsFree: null, allowBrandingRemoval: false, allowMarketingCampaigns: false,
    allowApiAccess: false, maxArtists: 1, maxAppointmentsPerMonth: null, maxNotificationsPerMonth: 1, maxStorageGb: 1, maxLocations: null,
    offer: endsAtUtc === undefined ? undefined : { percentOff: 80, endsAtUtc, prices: [] },
  });

  it("is null with no offers, and the latest end otherwise", () => {
    expect(latestOfferEnd([plan(), plan()])).toBeNull();
    expect(latestOfferEnd([plan("2027-02-14T23:00:00Z"), plan(), plan("2027-02-15T23:00:00Z")])).toBe("2027-02-15T23:00:00Z");
  });
});

describe("offerLastDay (phase 5b: the last day the offer is on, in Europe/Tirane)", () => {
  it("an end at 00:00 Tirane names the day before (winter, CET)", () => {
    expect(offerLastDay("2027-02-15T23:00:00Z")).toBe("15 February 2027"); // 16 Feb 00:00 Tirane
  });

  it("names 25 January 2027 for production's end (LAUNCH-OFFER-END)", () => {
    expect(offerLastDay("2027-01-25T23:00:00Z")).toBe("25 January 2027"); // 26 Jan 00:00 Tirane
  });

  it("an end during the day keeps that day", () => {
    expect(offerLastDay("2027-02-16T11:00:00Z")).toBe("16 February 2027"); // 16 Feb 12:00 Tirane
  });

  it("an end at 00:00 Tirane in summer (CEST, UTC+2) names the day before", () => {
    expect(offerLastDay("2027-07-14T22:00:00Z")).toBe("14 July 2027"); // 15 Jul 00:00 Tirane
  });

  it("crosses a month boundary", () => {
    expect(offerLastDay("2027-03-01T00:00:00+01:00")).toBe("28 February 2027");
  });
});
