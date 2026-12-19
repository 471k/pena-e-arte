import type { PublicPlanResponse } from "../../publicApi";
import { formatCurrency } from "@/shared/utils/formatCurrency";
import { breakableAtCurrency } from "./priceText";
import { monthlyEquivalent, offerLastDay, offerPriceFor, priceFor, type BillingPeriod } from "./pricingPlans";
import {
  FREE_PRICE_NOTE, MONTHLY_ONLY, PER_MONTH, PER_MONTH_BILLED_YEARLY, PRICE_NOW, PRICE_WAS, offerStandardPriceLine, yearlyTotal,
} from "../../pricingCopy";

interface PlanPriceProps {
  plan: PublicPlanResponse;
  period: BillingPeriod;
  /** The page's clock (ms), shared with the strip and the badge. */
  now: number;
}

// A paid plan's price for the selected period. Monthly: the monthly price. Annual: the yearly price as a monthly
// figure ("/mo, billed yearly") with the yearly total always on the line below. A plan with no yearly price
// shows its monthly price on Annual too, and says so.
//
// Launch offer (LP2 §4): only when the API sent an offer that has not ended and that has the interval shown. Then
// the standard amount is struck (<s>, with visually hidden "was" / "now" so it is not read out without context)
// and the shown amount is offer.prices' own, never derived from percentOff. Otherwise plain prices.
// RUN8 Phase 10: the struck amount is read out as "Standard price" (it was never charged, so never "was"), and a line
// under the price says until when the offer runs and what the standard price is after that. Both go with the offer.
function StandardPriceLine({ text }: { text: string }) {
  return <p className="mt-1 text-xs text-muted-foreground" data-testid="offer-standard-price">{text}</p>;
}

interface FreePlanPriceProps {
  plan: PublicPlanResponse;
}

// The Free plan's price, the same on Monthly and Annual: it has no yearly price, and PlanPrice would say "Billed
// monthly only" for that, which is wrong for a plan that is never billed.
export function FreePlanPrice({ plan }: FreePlanPriceProps) {
  return (
    <div className="mt-3">
      <p className="text-3xl font-semibold tracking-tight max-[359px]:text-2xl">
        {breakableAtCurrency(formatCurrency(0, plan.currency))}
        <span className="text-sm font-normal text-muted-foreground"> {PER_MONTH}</span>
      </p>
      <p className="mt-1 text-sm text-muted-foreground">{FREE_PRICE_NOTE}</p>
    </div>
  );
}

export function PlanPrice({ plan, period, now }: PlanPriceProps) {
  const monthly = priceFor(plan, "Monthly");
  const yearly = priceFor(plan, "Yearly");
  const money = (amount: number): string => formatCurrency(amount, plan.currency);

  if (period === "Yearly" && yearly) {
    const offerYearly = offerPriceFor(plan, "Yearly", now);
    const charged = offerYearly ?? yearly.price;
    return (
      <div className="mt-3">
        <p className="text-3xl font-semibold tracking-tight max-[359px]:text-2xl">
          {offerYearly !== null && <span className="sr-only">{PRICE_NOW} </span>}
          {breakableAtCurrency(money(monthlyEquivalent(charged)))}
          <span className="text-sm font-normal text-muted-foreground"> {PER_MONTH_BILLED_YEARLY}</span>
        </p>
        <p className="mt-1 text-sm text-muted-foreground">
          {offerYearly !== null && (
            <>
              <s>
                <span className="sr-only">{PRICE_WAS} </span>
                {yearlyTotal(money(yearly.price))}
              </s>{" "}
              <span className="sr-only">{PRICE_NOW} </span>
            </>
          )}
          {yearlyTotal(money(charged))}
        </p>
        {offerYearly !== null && plan.offer && (
          <StandardPriceLine text={offerStandardPriceLine(offerLastDay(plan.offer.endsAtUtc), money(yearly.price), true)} />
        )}
      </div>
    );
  }

  if (!monthly) return null;
  const offerMonthly = period === "Monthly" ? offerPriceFor(plan, "Monthly", now) : null;
  return (
    <div className="mt-3">
      {offerMonthly !== null && (
        <p className="text-sm text-muted-foreground">
          <s>
            <span className="sr-only">{PRICE_WAS} </span>
            {money(monthly.price)}
          </s>
        </p>
      )}
      <p className="text-3xl font-semibold tracking-tight max-[359px]:text-2xl">
        {offerMonthly !== null && <span className="sr-only">{PRICE_NOW} </span>}
        {breakableAtCurrency(money(offerMonthly ?? monthly.price))}
        <span className="text-sm font-normal text-muted-foreground"> {PER_MONTH}</span>
      </p>
      {offerMonthly !== null && plan.offer && (
        <StandardPriceLine text={offerStandardPriceLine(offerLastDay(plan.offer.endsAtUtc), money(monthly.price), false)} />
      )}
      {period === "Yearly" && <p className="mt-1 text-sm text-muted-foreground">{MONTHLY_ONLY}</p>}
    </div>
  );
}
