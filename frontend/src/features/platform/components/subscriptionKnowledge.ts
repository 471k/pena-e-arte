/**
 * Statuses a payment in cash or by bank transfer can be recorded for: every one there is (CASH-PLANS, 23 Dec 2026). A
 * studio on Free is Active and one in its trial Trialing, so without those two no studio with a normal history could be
 * put on a cash plan, and the second month of one could never be recorded.
 */
const CASH_ACTIVATABLE: ReadonlySet<string> =
  new Set(["NoSubscription", "PastDue", "GracePeriod", "Cancelled", "Trialing", "Active"]);

/** A studio's plan as it is now, from either admin list. */
export interface CurrentPlan {
  /** "NoSubscription" when the studio has none. */
  status:    string;
  /** "Pok": by card. "Cash": in cash or by bank transfer. null: nothing billed (Free, a trial, ended). */
  billedBy:  "Pok" | "Cash" | null;
  planId:    string | null;
  planName:  string | null;
  /** As the server sent it: it goes back unchanged. null without a subscription. */
  periodEnd: string | null;
}

export const NO_PLAN: CurrentPlan =
  { status: "NoSubscription", billedBy: null, planId: null, planName: null, periodEnd: null };

/**
 * The button for a payment made outside the app, or null for none: a studio that pays by card is refused by the server,
 * because POK would go on charging the card. Shared by the studio list, studio detail and oversight.
 */
export function paymentAction(plan: CurrentPlan): "Record payment" | "Activate" | null {
  if (plan.billedBy === "Pok" || !CASH_ACTIVATABLE.has(plan.status)) return null;
  return plan.billedBy === "Cash" ? "Record payment" : "Activate";
}

/**
 * Statuses Extend trial is offered for. ExtendTrialHandler refuses Active (nothing to extend), PastDue (Phi, 19 Nov),
 * Cancelled (Phi, 20 Nov) and NoSubscription (24 Nov): a new trial date can't restore any of their access, so the
 * server refuses with a 422 naming what does. A payment can be recorded for NoSubscription on purpose: access reads only
 * the subscription row, and recording a cash payment is what creates it. Shared by all four entry points: studio
 * list, studio detail, oversight and the dashboard's at-risk row.
 */
export const TRIAL_EXTENDABLE: ReadonlySet<string> = new Set(["Trialing", "GracePeriod"]);

/**
 * What the page knows about a studio's subscription (D02). "unknown" covers both still-loading and failed:
 * neither is "No subscription", and no action that depends on the status may be offered from it.
 */
export type SubscriptionKnowledge =
  | { kind: "known"; status: string; plan: CurrentPlan }
  | { kind: "loading" }
  | { kind: "failed" };

export function knowSubscriptionStatus(
  query: { isLoading: boolean; isError: boolean; isSuccess: boolean },
  plan: CurrentPlan | undefined,
): SubscriptionKnowledge {
  if (query.isError) return { kind: "failed" };
  if (!query.isSuccess) return { kind: "loading" };
  return knownPlan(plan ?? NO_PLAN);
}

/** The knowledge for a subscription that has loaded. */
export function knownPlan(plan: CurrentPlan): Extract<SubscriptionKnowledge, { kind: "known" }> {
  return { kind: "known", status: plan.status, plan };
}

/** PlatformSubscriptionResponse as a CurrentPlan. */
export function planOf(sub: {
  status: string; billedBy?: "Pok" | "Cash" | null; planId?: string | null; planName: string | null; currentPeriodEnd: string | null;
}): CurrentPlan {
  // Without a subscription the Subscriptions list sends a period end of year 1: there is none.
  if (sub.status === NO_PLAN.status) return NO_PLAN;
  return {
    status: sub.status, billedBy: sub.billedBy ?? null, planId: sub.planId ?? null, planName: sub.planName,
    periodEnd: sub.currentPeriodEnd,
  };
}
