import { formatTiraneDay as fmt } from "@/features/platform/invoicesToIssue";
import type { PlatformSubscriptionResponse } from "@/features/platform/platform.types";

type UnpaidFields = Pick<PlatformSubscriptionResponse, "cashUnpaidSince" | "cashMovesToFreeOn">;

/**
 * A plan paid in cash or by bank transfer whose month is over with no payment recorded (CASH-PLANS), as the Subscriptions
 * list and the studio's page say it. null when nothing is unpaid. An excluded plan never moves, so it has no second date.
 * The days are Tirana's, as the server counts them (UnpaidCashPlan) and the admin's alert names them.
 */
export function unpaidCashLine(sub: UnpaidFields): string | null {
  if (!sub.cashUnpaidSince) return null;
  const since = `Unpaid since ${fmt(sub.cashUnpaidSince)}`;
  return sub.cashMovesToFreeOn ? `${since} · Free on ${fmt(sub.cashMovesToFreeOn)}` : `${since} · excluded`;
}
