import { formatPokRetryDate } from "@/shared/utils/pokRetryDate";
import type { SubscriptionResponse } from "./billing.types";

/** A month paid in cash or by bank transfer that is over, with no payment recorded for the next one (CASH-PLANS). */
export interface UnpaidCashMonth {
  endedOn: string;
  /** The last day a payment keeps the plan. That evening the studio moves to Free. */
  payBy:   string;
}

/**
 * The two dates for the owner's notices in Billing and on the dashboard, or null when nothing is unpaid. In the studio's
 * time zone, like the emails that name the same days (CashPlanEmails).
 */
export function unpaidCashMonth(
  sub: SubscriptionResponse, studioTimeZone: string | null | undefined,
): UnpaidCashMonth | null {
  if (!sub.cashUnpaidSince || !sub.cashMovesToFreeOn) return null;
  return {
    endedOn: formatPokRetryDate(sub.cashUnpaidSince, studioTimeZone),
    payBy:   formatPokRetryDate(sub.cashMovesToFreeOn, studioTimeZone),
  };
}
