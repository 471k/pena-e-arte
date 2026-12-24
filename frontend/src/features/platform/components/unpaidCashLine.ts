import type { PlatformSubscriptionResponse } from "@/features/platform/platform.types";

type UnpaidFields = Pick<PlatformSubscriptionResponse, "cashUnpaidSince" | "cashMovesToFreeOn">;

function fmt(date: string): string {
  return new Date(date).toLocaleDateString("en-GB", { day: "numeric", month: "short", year: "numeric" });
}

/**
 * A plan paid in cash or by bank transfer whose month is over with no payment recorded (CASH-PLANS), as the Subscriptions
 * list and the studio's page say it. null when nothing is unpaid. An excluded plan never moves, so it has no second date.
 */
export function unpaidCashLine(sub: UnpaidFields): string | null {
  if (!sub.cashUnpaidSince) return null;
  const since = `Unpaid since ${fmt(sub.cashUnpaidSince)}`;
  return sub.cashMovesToFreeOn ? `${since} · Free on ${fmt(sub.cashMovesToFreeOn)}` : `${since} · excluded`;
}
