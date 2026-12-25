import { formatBillingDate } from "../utils/formatBillingDate";

/**
 * A POK card plan that is set to end (`pokSubscriptionState` "cancelling"): when, what happens then, and why it can't be
 * restarted before. One place for Billing and Subscribe; "here" is right on both, because both lead to the plans again
 * once the plan has ended.
 */
export function PokPlanEndingText({ endsAtIso }: { endsAtIso: string }) {
  return (
    <>
      Your plan ends on <span className="font-medium text-foreground">{formatBillingDate(endsAtIso)}</span>; then your
      studio moves to the Free plan. You keep everything until then. A card plan that's set to end can't be restarted
      before it ends: after that date, choose a plan again here.
    </>
  );
}
