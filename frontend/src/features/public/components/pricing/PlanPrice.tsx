import type { PublicPlanResponse } from "../../publicApi";
import { formatCurrency } from "@/shared/utils/formatCurrency";
import { monthlyEquivalent, priceFor, type BillingPeriod } from "./pricingPlans";
import { MONTHLY_ONLY, PER_MONTH, PER_MONTH_BILLED_YEARLY, yearlyTotal } from "../../pricingCopy";

interface PlanPriceProps {
  plan: PublicPlanResponse;
  period: BillingPeriod;
}

// A paid plan's price for the selected period. Monthly: the monthly price. Annual: the yearly price as a monthly
// figure ("/mo, billed yearly") with the yearly total always on the line below. A plan with no yearly price
// shows its monthly price on Annual too, and says so.
export function PlanPrice({ plan, period }: PlanPriceProps) {
  const monthly = priceFor(plan, "Monthly");
  const yearly = priceFor(plan, "Yearly");
  const money = (amount: number): string => formatCurrency(amount, plan.currency);

  if (period === "Yearly" && yearly) {
    return (
      <div className="mt-3">
        <p className="text-3xl font-semibold tracking-tight">
          {money(monthlyEquivalent(yearly.price))}
          <span className="text-sm font-normal text-muted-foreground"> {PER_MONTH_BILLED_YEARLY}</span>
        </p>
        <p className="mt-1 text-sm text-muted-foreground">{yearlyTotal(money(yearly.price))}</p>
      </div>
    );
  }

  if (!monthly) return null;
  return (
    <div className="mt-3">
      <p className="text-3xl font-semibold tracking-tight">
        {money(monthly.price)}
        <span className="text-sm font-normal text-muted-foreground"> {PER_MONTH}</span>
      </p>
      {period === "Yearly" && <p className="mt-1 text-sm text-muted-foreground">{MONTHLY_ONLY}</p>}
    </div>
  );
}
