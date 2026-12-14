import { APP_LOCALE, formatCurrency } from "@/shared/utils/formatCurrency";
import type { EuroTotalRevenue, LekRevenue, PlatformStatsResponse, RevenueRetentionResponse } from "./platform.types";

/**
 * What the admin dashboard says about revenue once subscriptions are billed in two currencies (B9, 8 Dec 2026).
 * Studios in Albania pay their plan in lek (ALL) or in euros. The rules, in one place:
 *
 *  - A lek amount is never added to a euro amount as if it were euros.
 *  - The MRR card's headline is one figure in lek (RUN8 Phase 7, Finance 10 Dec 2026): lek MRR plus euro MRR
 *    converted at the newest stored Bank of Albania rate, with the euro total (lek converted at that same rate)
 *    underneath. The card always shows both parts, the rate and the rate's date beside it.
 *  - ARPA follows the headline (RUN11, 14 Dec 2026): the lek total divided by paying studios, the euro total divided
 *    the same way underneath. The totals are divided, never the parts converted again.
 *  - With no stored rate there is no total: the card shows the euro figure and the lek figure side by side and says
 *    why. It never shows a total worked out with 0 or with a guessed rate.
 *  - The smaller figures (at risk, paused, cancelling at period end) are shown per currency, not converted.
 *  - The two retention tiles are one percentage over euro and lek studios together, lek converted at that same rate
 *    (MRR2, 11 Dec 2026). With lek and no stored rate there is no percentage, and the tiles say why.
 *  - The charts (MRR trend, MRR movements) show one currency at a time and convert nothing.
 *
 * The same sentences are in Help ("admin-dashboard") and the manual; change all three together.
 */

/** On the MRR card when nothing is billed in lek, and on the retention tiles when no lek was converted. */
export const MRR_BOTH_CURRENCIES_NOTE = "Counts subscriptions billed in euros and in lek.";

/** On the MRR card when lek exists and no usable rate is stored. */
export const MRR_NO_RATE_NOTE =
  "No euro total: no Bank of Albania rate is stored. Lek is shown as billed, not converted.";

/** On the retention tiles when lek can't be converted. */
export const RETENTION_NO_RATE_NOTE = "No percentage: no Bank of Albania rate is stored to convert lek with.";

export function formatEuro(amount: number): string {
  return formatCurrency(amount, "EUR");
}

/** Whole lek, like every lek amount in the app ("ALL 2,000"): a twelfth of a yearly price is rounded once, here. */
export function formatLek(amount: number): string {
  return formatCurrency(Math.sign(amount) * Math.round(Math.abs(amount)), "ALL");
}

/** "€49", "ALL 4,000" or "€49 + ALL 4,000": each currency as it is, a zero part left out. Null when both are zero. */
export function formatPerCurrency(euro: number, lek: number): string | null {
  const parts: string[] = [];
  if (euro > 0) parts.push(formatEuro(euro));
  if (lek > 0) parts.push(formatLek(lek));
  return parts.length > 0 ? parts.join(" + ") : null;
}

/** "2026-12-07" -> "7 Dec 2026". A calendar date, formatted in UTC so no time zone can shift the day. */
export function formatRateDate(isoDate: string): string {
  const [year, month, day] = isoDate.split("-").map(Number);
  if (!year || !month || !day) return isoDate;
  return new Intl.DateTimeFormat("en-GB", { day: "numeric", month: "short", year: "numeric", timeZone: "UTC" })
    .format(new Date(Date.UTC(year, month - 1, day)));
}

/** The lek headline as worked out (to two places, Finance's rule), not rounded to whole lek: "ALL 3,966.80". Intl knows
 * lek with no decimals, so the two places are asked for here; a whole amount stays whole ("ALL 4,200"). */
export function formatLekTotal(amount: number): string {
  const digits = Number.isInteger(amount) ? 0 : 2;
  return new Intl.NumberFormat(APP_LOCALE, {
    style: "currency", currency: "ALL", minimumFractionDigits: digits, maximumFractionDigits: 2,
  }).format(amount);
}

function formatRate(rate: number): string {
  return new Intl.NumberFormat(APP_LOCALE, { maximumFractionDigits: 4 }).format(rate);
}

/** The lek figures when at least one of them is above zero (or lek MRR existed last month); otherwise null. */
function lekInPlay(stats: PlatformStatsResponse): LekRevenue | null {
  const lek = stats.lek;
  if (!lek) return null;
  const any =
    lek.mrr > 0 || lek.atRiskMrr > 0 || lek.scheduledChurnMrr > 0 || lek.pausedMrr > 0 || lek.mrrGrowthPercent !== null;
  return any ? lek : null;
}

/**
 * The euro total only when it can be trusted: the answer comes over the network, so a missing, zero or non-numeric
 * rate means "no total", the same as the server saying null.
 */
function usableTotal(stats: PlatformStatsResponse): EuroTotalRevenue | null {
  const total = stats.euroTotal;
  if (!total) return null;
  const ok =
    typeof total.rate === "number" && Number.isFinite(total.rate) && total.rate > 0 &&
    typeof total.mrr === "number" && Number.isFinite(total.mrr) &&
    typeof total.rateDate === "string" && total.rateDate.length > 0;
  return ok ? total : null;
}

/** The note under both retention tiles: what the percentage counts. */
export function retentionNote(retention: RevenueRetentionResponse | undefined): string {
  if (retention?.rateMissing) return RETENTION_NO_RATE_NOTE;
  if (!retention?.lekRateDate) return MRR_BOTH_CURRENCIES_NOTE;
  const stale = retention.lekRateIsStale ? " That rate is more than 7 days old." : "";
  return `Lek converted at the Bank of Albania rate of ${formatRateDate(retention.lekRateDate)}.${stale}`;
}

function growthText(percent: number | null): string {
  return percent === null
    ? "No MRR last month"
    : `${percent >= 0 ? "+" : ""}${percent.toFixed(1)}% vs last month`;
}

function growthShort(percent: number | null): string {
  return percent === null ? "none last month" : `${percent >= 0 ? "+" : ""}${percent.toFixed(1)}%`;
}

function uncountedSentence(stats: PlatformStatsResponse): string {
  const n = stats.uncountedCurrencySubscriptions ?? 0;
  if (n <= 0) return "";
  return n === 1
    ? " 1 subscription billed in another currency is not counted."
    : ` ${n} subscriptions billed in another currency are not counted.`;
}

export interface KpiText {
  value:           string;
  /** A second figure of equal standing, shown under the value: only when two currencies cannot be totalled. */
  secondaryValue?: string;
  subtitle?:       string;
  note?:           string;
}

export interface RevenueCards {
  mrr:            KpiText;
  arpa:           KpiText;
  /** Null when no MRR is at risk in either currency. */
  atRiskSubtitle: string | null;
  /** Null when no MRR is paused in either currency. */
  pausedSubtitle: string | null;
  /** The growth figure the MRR card's accent follows: the total's when there is one, otherwise the euro one. */
  mrrGrowthPercent: number | null;
}

/** ARPA when lek and a stored rate exist: in lek with the euro figure underneath, or in euros from a server without
 * the lek total. A dash, and no second figure, with no paying studio. */
function arpaFromTotal(total: EuroTotalRevenue, rateDate: string, lekHeadline: boolean): KpiText {
  const subtitle = "MRR ÷ paying studios";
  const note = lekHeadline
    ? `Lek total: euro converted at the ${rateDate} rate.`
    : `Euro total: lek converted at the ${rateDate} rate.`;
  if (total.payingStudios <= 0) return { value: "—", subtitle, note };
  const euro = formatEuro(total.mrr / total.payingStudios);
  return lekHeadline
    ? { value: formatLekTotal(total.lekTotalMrr! / total.payingStudios), secondaryValue: euro, subtitle, note }
    : { value: euro, subtitle, note };
}

/** Everything the dashboard's revenue cards say, from one stats answer. Pure: no hooks, no network. */
export function revenueCards(stats: PlatformStatsResponse | undefined): RevenueCards {
  if (!stats) {
    return {
      mrr:  { value: formatEuro(0), note: MRR_BOTH_CURRENCIES_NOTE },
      arpa: { value: "—", subtitle: "MRR ÷ paying studios" },
      atRiskSubtitle: null,
      pausedSubtitle: null,
      mrrGrowthPercent: null,
    };
  }

  const lek = lekInPlay(stats);
  const total = lek ? usableTotal(stats) : null;

  const cancelling = formatPerCurrency(stats.scheduledChurnMrr, lek?.scheduledChurnMrr ?? 0);
  let extras = "";
  if (cancelling) extras += ` · ${cancelling} cancelling at period end`;
  // Euro amounts, as before: a discount exists only on euro invoices, and lek refunds are listed in the Refunds card.
  if (stats.discountsThisMonth > 0) extras += ` · ${formatEuro(stats.discountsThisMonth)} discounted this month`;
  if (stats.refundsThisMonth > 0) extras += ` · ${formatEuro(stats.refundsThisMonth)} refunded this month`;

  const atRisk = formatPerCurrency(stats.atRiskMrr, lek?.atRiskMrr ?? 0);
  const paused = formatPerCurrency(stats.pausedMrr, lek?.pausedMrr ?? 0);
  const shared = {
    atRiskSubtitle: atRisk ? `${atRisk} MRR at risk` : null,
    pausedSubtitle: paused ? `${paused} MRR paused` : null,
  };

  // Nothing is billed in lek: every figure is the euro figure, exactly as before lek was counted.
  if (!lek) {
    return {
      ...shared,
      mrr: {
        value:    formatEuro(stats.mrr),
        subtitle: growthText(stats.mrrGrowthPercent) + extras,
        note:     `${MRR_BOTH_CURRENCIES_NOTE} None is billed in lek right now.${uncountedSentence(stats)}`,
      },
      arpa: {
        value:    stats.payingStudios > 0 ? formatEuro(stats.mrr / stats.payingStudios) : "—",
        subtitle: "MRR ÷ paying studios",
      },
      mrrGrowthPercent: stats.mrrGrowthPercent,
    };
  }

  // Lek and a stored rate: one lek total as the headline (RUN8 Phase 7), the euro total underneath, with the parts,
  // the rate and the rate's date. A server without the lek total keeps the euro total as the headline.
  if (total) {
    const rateDate = formatRateDate(total.rateDate);
    const stale = total.rateIsStale ? " That rate is more than 7 days old." : "";
    const lekHeadline = typeof total.lekTotalMrr === "number" && Number.isFinite(total.lekTotalMrr);
    const headlineGrowth = lekHeadline ? (total.lekTotalMrrGrowthPercent ?? null) : total.mrrGrowthPercent;
    return {
      ...shared,
      mrr: {
        value:          lekHeadline ? formatLekTotal(total.lekTotalMrr!) : formatEuro(total.mrr),
        secondaryValue: lekHeadline ? formatEuro(total.mrr) : undefined,
        subtitle:       growthText(headlineGrowth) + extras,
        note:
          `${formatEuro(stats.mrr)} in euros + ${formatLek(lek.mrr)} in lek. ` +
          `${lekHeadline ? "Converted" : "Lek converted"} at the Bank of Albania rate of ${rateDate}: ` +
          `1 EUR = ${formatRate(total.rate)} ALL.` +
          stale + uncountedSentence(stats),
      },
      arpa: arpaFromTotal(total, rateDate, lekHeadline),
      mrrGrowthPercent: headlineGrowth,
    };
  }

  // Lek and no usable rate: two figures side by side, nothing converted, and the card says why.
  return {
    ...shared,
    mrr: {
      value:          formatEuro(stats.mrr),
      secondaryValue: `+ ${formatLek(lek.mrr)}`,
      subtitle:       `Euro: ${growthShort(stats.mrrGrowthPercent)} · Lek: ${growthShort(lek.mrrGrowthPercent)}` + extras,
      note:           MRR_NO_RATE_NOTE + uncountedSentence(stats),
    },
    arpa: {
      value:          stats.payingStudios > 0 ? formatEuro(stats.mrr / stats.payingStudios) : "—",
      secondaryValue: lek.payingStudios > 0 ? `${formatLek(lek.mrr / lek.payingStudios)} in lek` : undefined,
      subtitle:       "MRR ÷ paying studios, per currency",
    },
    mrrGrowthPercent: stats.mrrGrowthPercent,
  };
}
