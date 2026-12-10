import { formatCurrency } from "@/shared/utils/formatCurrency";
import type { AdminCancellationQuoteResponse, CancelRefundChoice } from "@/features/platform/platform.types";

// Pure rules behind the admin consequence reviews (slice 8 phase 3, D03 and D07), kept apart from the components so
// each can be tested on its own and the component files only export components.

export const DAY_MS = 24 * 60 * 60 * 1000;

/** Instants on admin consequence reviews are shown in UTC and say so: an admin may be in any zone. */
export function formatUtc(iso: string | Date): string {
  const date = typeof iso === "string" ? new Date(iso) : iso;
  return `${date.toLocaleString("en-GB", {
    day: "numeric", month: "short", year: "numeric", hour: "2-digit", minute: "2-digit", timeZone: "UTC",
  })} UTC`;
}

/** What the chosen rule refunds. With no refund applicable every rule refunds nothing (the server's own rule). */
export function refundFor(quote: AdminCancellationQuoteResponse, choice: CancelRefundChoice): number {
  if (!quote.refundApplies) return 0;
  if (choice === "AdminFull") return quote.fullRefund;
  if (choice === "AdminNone") return 0;
  return quote.formulaRefund;
}

/** ExtendTrialHandler's rule: from the current end while the trial is running, from now once it has ended. */
export function extendedTrialEnd(currentEnd: string | null, days: number, now: Date): Date {
  const current = currentEnd ? new Date(currentEnd) : null;
  const base = current && current > now ? current : now;
  return new Date(base.getTime() + days * DAY_MS);
}

/** A refund's amount in its own currency (evidence §0.3: it used to be a hardcoded euro). */
/** W1 S4b: "3 to pay, oldest 5 days." from the dashboard stats: the figure next to the failed refunds. */
export function refundsToPaySummary(count: number | undefined, oldestDays: number | null | undefined): string {
  if (!count) return "Nothing to pay.";
  const age = oldestDays == null ? "" : `, oldest ${oldestDays} day${oldestDays === 1 ? "" : "s"}`;
  return `${count} to pay${age}.`;
}

export function refundAmount(amount: number, currency: string): string {
  return formatCurrency(amount, currency.toUpperCase());
}

/**
 * What to do about a failed refund (D07, HLP2 in RUN6). Every Failed row is history from when TattooOS billed through
 * Stripe (no new one since W9), and the API no longer sends an invoice reference or whether the request reached Stripe
 * (both were always "" and false since W9-COL), so the next action is one fixed sentence that interpolates nothing.
 * The row doesn't change afterwards: there is no retry or "resolved" action.
 */
export const FAILED_REFUND_NEXT_ACTION =
  "This refund didn't go through when TattooOS billed through Stripe. Check whether the studio was paid back; if not, pay them by bank transfer. This entry stays as it is afterwards.";

/** Shown when a failed refund has no stored reason. */
export const FAILED_REFUND_NO_REASON = "No reason was recorded.";
