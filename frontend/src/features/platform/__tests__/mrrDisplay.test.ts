import { describe, it, expect } from "vitest";
import {
  formatLek,
  formatPerCurrency,
  formatRateDate,
  revenueCards,
  MRR_BOTH_CURRENCIES_NOTE,
  MRR_NO_RATE_NOTE,
  RETENTION_NO_RATE_NOTE,
  retentionNote,
} from "../mrrDisplay";
import type { EuroTotalRevenue, LekRevenue, PlatformStatsResponse, RevenueRetentionResponse } from "../platform.types";

// Intl puts a no-break space between "ALL" and the number; the assertions read easier with a plain one.
const plain = (text: string | null | undefined): string => (text ?? "").replace(/\u00a0/g, " ");

const STATS: PlatformStatsResponse = {
  totalStudios: 12, activeSubscriptions: 8, trialStudios: 3, gracePeriodStudios: 1, pastDueStudios: 0,
  cancelledStudios: 0, suspendedStudios: 0, mrr: 392, mrrGrowthPercent: 12.5, trialConversionRate: 0.727,
  newStudiosThisMonth: 5, payingStudios: 8, atRiskMrr: 0, scheduledChurnMrr: 0, pausedMrr: 0,
  discountsThisMonth: 0, refundsThisMonth: 0,
};
const LEK: LekRevenue = { mrr: 4500, mrrGrowthPercent: 0, payingStudios: 2, atRiskMrr: 0, scheduledChurnMrr: 0, pausedMrr: 0 };
const TOTAL: EuroTotalRevenue = {
  mrr: 438.63, mrrGrowthPercent: 10, payingStudios: 10, rate: 96.5, rateDate: "2026-12-07", rateSource: "BoA-Fix", rateIsStale: false,
};

describe("formatLek", () => {
  it("shows whole lek, the fraction rounded once", () => {
    expect(plain(formatLek(2000))).toBe("ALL 2,000");
    expect(plain(formatLek(1666.67))).toBe("ALL 1,667");
    expect(plain(formatLek(2500.5))).toBe("ALL 2,501");
    expect(plain(formatLek(0))).toBe("ALL 0");
  });
});

describe("formatPerCurrency", () => {
  it("shows each currency as it is and leaves a zero part out", () => {
    expect(plain(formatPerCurrency(49, 4000))).toBe("€49 + ALL 4,000");
    expect(plain(formatPerCurrency(49, 0))).toBe("€49");
    expect(plain(formatPerCurrency(0, 4000))).toBe("ALL 4,000");
    expect(formatPerCurrency(0, 0)).toBeNull();
  });
});

describe("formatRateDate", () => {
  it("writes the day first with the year, whatever the time zone", () => {
    expect(formatRateDate("2026-12-07")).toBe("7 Dec 2026");
    expect(formatRateDate("2026-01-01")).toBe("1 Jan 2026");
  });

  it("returns the text it was given when it is not a date", () => {
    expect(formatRateDate("soon")).toBe("soon");
  });
});

describe("revenueCards", () => {
  it("before the stats arrive: a zero, a dash, and no claim about lek", () => {
    const cards = revenueCards(undefined);
    expect(cards.mrr).toEqual({ value: "€0", note: MRR_BOTH_CURRENCIES_NOTE });
    expect(cards.arpa.value).toBe("—");
    expect(cards.atRiskSubtitle).toBeNull();
    expect(cards.pausedSubtitle).toBeNull();
  });

  it("nothing in lek: the euro figures, exactly as before lek was counted", () => {
    const cards = revenueCards({ ...STATS, lek: { ...LEK, mrr: 0, mrrGrowthPercent: null, payingStudios: 0 }, euroTotal: TOTAL });
    expect(cards.mrr.value).toBe("€392");
    expect(cards.mrr.secondaryValue).toBeUndefined();
    expect(cards.mrr.subtitle).toBe("+12.5% vs last month");
    expect(cards.mrr.note).toBe(`${MRR_BOTH_CURRENCIES_NOTE} None is billed in lek right now.`);
    expect(cards.arpa).toEqual({ value: "€49", subtitle: "MRR ÷ paying studios" });
    expect(cards.mrrGrowthPercent).toBe(12.5);
  });

  it("lek and a rate: the euro total leads, and the note carries both parts, the rate and its date", () => {
    const cards = revenueCards({ ...STATS, lek: LEK, euroTotal: TOTAL });
    expect(cards.mrr.value).toBe("€438.63");
    expect(cards.mrr.secondaryValue).toBeUndefined();
    expect(cards.mrr.subtitle).toBe("+10.0% vs last month");
    expect(plain(cards.mrr.note)).toBe(
      "€392 in euros + ALL 4,500 in lek. Lek converted at the Bank of Albania rate of 7 Dec 2026: 1 EUR = 96.5 ALL.",
    );
    expect(cards.arpa.value).toBe("€43.86"); // 438.63 / 10
    expect(cards.arpa.note).toBe("Euro total: lek converted at the 7 Dec 2026 rate.");
    expect(cards.mrrGrowthPercent).toBe(10);
  });

  it("RUN8 Phase 7: with the lek total, lek leads and the euro total sits underneath (Finance's example)", () => {
    // 2,000 ALL monthly + €22 monthly at 89.40: lek 2,000 + 1,966.80; euros 22 + 22.37.
    const cards = revenueCards({
      ...STATS, mrr: 22, payingStudios: 1,
      lek: { ...LEK, mrr: 2000, payingStudios: 1 },
      euroTotal: { ...TOTAL, mrr: 44.37, mrrGrowthPercent: 1, rate: 89.4, rateDate: "2026-12-10",
        lekTotalMrr: 3966.8, lekTotalMrrGrowthPercent: 101.69 },
    });
    expect(plain(cards.mrr.value)).toBe("ALL 3,966.80");
    expect(cards.mrr.secondaryValue).toBe("€44.37");
    expect(cards.mrr.subtitle).toBe("+101.7% vs last month"); // the headline's own growth, both months at one rate
    expect(cards.mrrGrowthPercent).toBe(101.69);
    expect(plain(cards.mrr.note)).toBe(
      "€22 in euros + ALL 2,000 in lek. Converted at the Bank of Albania rate of 10 Dec 2026: 1 EUR = 89.4 ALL.",
    );
  });

  it("RUN11: ARPA follows the headline: the lek total per paying studio, the euro total per studio underneath", () => {
    // Finance's example: 3,966.80 ALL and €44.37 over 2 studios.
    const cards = revenueCards({
      ...STATS, mrr: 22, payingStudios: 1,
      lek: { ...LEK, mrr: 2000, payingStudios: 1 },
      euroTotal: { ...TOTAL, mrr: 44.37, payingStudios: 2, rate: 89.4, rateDate: "2026-12-10", lekTotalMrr: 3966.8 },
    });
    expect(plain(cards.arpa.value)).toBe("ALL 1,983.40");
    expect(cards.arpa.secondaryValue).toBe("€22.19"); // 22.185, half away from zero like every total here
    expect(cards.arpa.subtitle).toBe("MRR ÷ paying studios");
    expect(cards.arpa.note).toBe("Lek total: euro converted at the 10 Dec 2026 rate.");
  });

  it("RUN11: a lek ARPA with no paying studio is a dash with no second figure", () => {
    const cards = revenueCards({
      ...STATS, mrr: 0, payingStudios: 0, lek: { ...LEK, mrr: 0, payingStudios: 0, atRiskMrr: 5000 },
      euroTotal: { ...TOTAL, mrr: 0, payingStudios: 0, lekTotalMrr: 0 },
    });
    expect(cards.arpa.value).toBe("—");
    expect(cards.arpa.secondaryValue).toBeUndefined();
  });

  it("RUN11: a lek total that is not a number leaves ARPA in euros, like the headline", () => {
    const cards = revenueCards({ ...STATS, lek: LEK, euroTotal: { ...TOTAL, lekTotalMrr: Number.NaN } });
    expect(cards.arpa.value).toBe("€43.86");
    expect(cards.arpa.secondaryValue).toBeUndefined();
    expect(cards.arpa.note).toBe("Euro total: lek converted at the 7 Dec 2026 rate.");
  });

  it("a stale rate is named as stale", () => {
    const cards = revenueCards({ ...STATS, lek: LEK, euroTotal: { ...TOTAL, rateIsStale: true, rateDate: "2026-11-20" } });
    expect(cards.mrr.note).toContain("rate of 20 Nov 2026");
    expect(cards.mrr.note).toMatch(/That rate is more than 7 days old\.$/);
  });

  it.each<[string, PlatformStatsResponse["euroTotal"]]>([
    ["null", null],
    ["missing", undefined],
    ["a zero rate", { ...TOTAL, rate: 0 }],
    ["a negative rate", { ...TOTAL, rate: -96.5 }],
    ["a rate that is not a number", { ...TOTAL, rate: Number.NaN }],
    ["no rate date", { ...TOTAL, rateDate: "" }],
  ])("lek and %s for the total: no total, both figures, and the reason", (_name, euroTotal) => {
    const cards = revenueCards({ ...STATS, lek: LEK, euroTotal });
    expect(cards.mrr.value).toBe("€392");
    expect(plain(cards.mrr.secondaryValue)).toBe("+ ALL 4,500");
    expect(cards.mrr.note).toBe(MRR_NO_RATE_NOTE);
    expect(cards.mrr.subtitle).toBe("Euro: +12.5% · Lek: +0.0%");
    expect(cards.arpa.value).toBe("€49");
    expect(plain(cards.arpa.secondaryValue)).toBe("ALL 2,250 in lek");
    expect(cards.arpa.subtitle).toBe("MRR ÷ paying studios, per currency");
    expect(cards.arpa.note).toBeUndefined();
  });

  it("no rate and no lek MRR last month: the growth line says so per currency", () => {
    const cards = revenueCards({ ...STATS, mrrGrowthPercent: null, lek: { ...LEK, mrrGrowthPercent: null }, euroTotal: null });
    expect(cards.mrr.subtitle).toBe("Euro: none last month · Lek: none last month");
  });

  it("the smaller figures are per currency and never added", () => {
    const cards = revenueCards({
      ...STATS, atRiskMrr: 79, pausedMrr: 0, scheduledChurnMrr: 49, discountsThisMonth: 15, refundsThisMonth: 22,
      lek: { ...LEK, atRiskMrr: 5000, pausedMrr: 9000, scheduledChurnMrr: 3500 },
      euroTotal: TOTAL,
    });
    expect(plain(cards.atRiskSubtitle)).toBe("€79 + ALL 5,000 MRR at risk");
    expect(plain(cards.pausedSubtitle)).toBe("ALL 9,000 MRR paused");
    expect(plain(cards.mrr.subtitle)).toBe(
      "+10.0% vs last month · €49 + ALL 3,500 cancelling at period end · €15 discounted this month · €22 refunded this month",
    );
  });

  it("lek only at risk still brings lek into play: the total is shown with its rate", () => {
    const cards = revenueCards({
      ...STATS, lek: { ...LEK, mrr: 0, mrrGrowthPercent: null, payingStudios: 0, atRiskMrr: 5000 },
      euroTotal: { ...TOTAL, mrr: 392, mrrGrowthPercent: 12.5, payingStudios: 8 },
    });
    expect(cards.mrr.value).toBe("€392");
    expect(plain(cards.mrr.note)).toMatch(/^€392 in euros \+ ALL 0 in lek\. Lek converted at the Bank of Albania rate of 7 Dec 2026/);
    expect(plain(cards.atRiskSubtitle)).toBe("ALL 5,000 MRR at risk");
  });

  it("counts one or several subscriptions in another currency, in words that agree", () => {
    expect(revenueCards({ ...STATS, uncountedCurrencySubscriptions: 1 }).mrr.note)
      .toMatch(/ 1 subscription billed in another currency is not counted\.$/);
    expect(revenueCards({ ...STATS, lek: LEK, euroTotal: TOTAL, uncountedCurrencySubscriptions: 3 }).mrr.note)
      .toMatch(/ 3 subscriptions billed in another currency are not counted\.$/);
    expect(revenueCards({ ...STATS, uncountedCurrencySubscriptions: 0 }).mrr.note).not.toContain("another currency");
  });

  it("no paying studio in either currency: ARPA is a dash, not a division by zero", () => {
    const cards = revenueCards({
      ...STATS, mrr: 0, payingStudios: 0,
      lek: { ...LEK, mrr: 0, payingStudios: 0, atRiskMrr: 5000 }, euroTotal: { ...TOTAL, mrr: 0, payingStudios: 0 },
    });
    expect(cards.arpa.value).toBe("—");
  });
});

describe("retentionNote", () => {
  const RATES: RevenueRetentionResponse = {
    grossRevenueRetention: 0.9, netRevenueRetention: 1, startMrr: 200, periodStart: "2026-11-01T00:00:00Z",
  };

  it("with no lek converted (or before the answer, or from an older API) says both currencies count", () => {
    expect(retentionNote(undefined)).toBe(MRR_BOTH_CURRENCIES_NOTE);
    expect(retentionNote(RATES)).toBe(MRR_BOTH_CURRENCIES_NOTE);
    expect(retentionNote({ ...RATES, lekRate: null, lekRateDate: null, rateMissing: false })).toBe(MRR_BOTH_CURRENCIES_NOTE);
  });

  it("names the date of the rate lek was converted at, and says when it is old", () => {
    const withLek = { ...RATES, lekRate: 96.37, lekRateDate: "2026-12-07" };
    expect(retentionNote(withLek)).toBe("Lek converted at the Bank of Albania rate of 7 Dec 2026.");
    expect(retentionNote({ ...withLek, lekRateIsStale: true }))
      .toBe("Lek converted at the Bank of Albania rate of 7 Dec 2026. That rate is more than 7 days old.");
  });

  it("says why there is no percentage when no rate is stored", () => {
    expect(retentionNote({ ...RATES, grossRevenueRetention: null, netRevenueRetention: null, rateMissing: true }))
      .toBe(RETENTION_NO_RATE_NOTE);
  });
});
