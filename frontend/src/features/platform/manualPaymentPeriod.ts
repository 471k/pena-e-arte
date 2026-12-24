import type { CurrentPlan } from "./components/subscriptionKnowledge";

/** The month a payment recorded by hand pays for. `renewal`: the next month of the plan the studio is on. */
export interface PaidMonth {
  renewal: boolean;
  start:   Date;
  end:     Date;
}

/** One month later in UTC, as .NET's AddMonths does it: 31 January gives the last day of February, not 3 March. */
function addMonth(date: Date): Date {
  const next = new Date(date.getTime());
  next.setUTCMonth(next.getUTCMonth() + 1);
  if (next.getUTCDate() !== date.getUTCDate()) next.setUTCDate(0);
  return next;
}

/**
 * What recording a payment now would do. The server decides (ManualPaymentPeriod.cs); the form shows this before
 * anything is saved, so both are tested against tests/Shared/manual-payment-periods.json. The next month of the same
 * plan starts where the last one ended, early or a few days late; when that month would be over already, and for
 * everything else (another plan, from Free, from a trial), it starts with the payment.
 */
export function manualPaymentPeriod(
  current: Pick<CurrentPlan, "status" | "billedBy" | "planId" | "periodEnd">,
  plan: { id: string; isPaid: boolean },
  paidAt: Date,
): PaidMonth {
  const renewal = current.status === "Active" && current.billedBy === "Cash" && plan.isPaid
    && current.planId === plan.id && current.periodEnd !== null;
  if (renewal && current.periodEnd !== null) {
    const start = new Date(current.periodEnd);
    const end = addMonth(start);
    if (end > paidAt) return { renewal, start, end };
  }
  return { renewal, start: paidAt, end: addMonth(paidAt) };
}
