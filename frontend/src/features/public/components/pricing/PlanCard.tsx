import { useId } from "react";
import { Link } from "react-router-dom";
import type { PublicPlanResponse } from "../../publicApi";
import { buttonVariants } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";
import { FreePlanPrice, PlanPrice } from "./PlanPrice";
import { IncludedList } from "./IncludedList";
import { isFreePlan, offerPriceFor, yearlySavingPercent, type BillingPeriod } from "./pricingPlans";
import {
  FREE_MESSAGES_LINE,
  PLAN_TAGLINES,
  RECOMMENDED_CHIP,
  RECOMMENDED_PLAN_NAME,
  appointmentsLine,
  artistsLine,
  choosePlan,
  messagesLine,
  offerBadge,
  planSavingBadge,
} from "../../pricingCopy";

interface PlanCardProps {
  plan: PublicPlanResponse;
  period: BillingPeriod;
  /** The page's clock (ms): the same instant for the strip, the badge and the prices, so they drop together. */
  now: number;
}

// One plan, Free or paid (FC1). Its button goes to /register: a studio registers first, then picks and pays for a plan from
// Billing inside the app (registration reads no plan parameter, LP2 phase 0). Free has no offer and no yearly price, so
// it never carries a badge, a struck price or the recommended chip.
export function PlanCard({ plan, period, now }: PlanCardProps) {
  const headingId = useId();
  const includedId = useId();
  const free: boolean = isFreePlan(plan);
  const recommended = !free && plan.name === RECOMMENDED_PLAN_NAME;
  // P25: matched by the live name; own keys only, so a plan called e.g. "constructor" gets no tagline.
  const tagline = Object.hasOwn(PLAN_TAGLINES, plan.name) ? PLAN_TAGLINES[plan.name] : null;
  // The offer badge wins over the yearly-saving badge: one badge per button.
  const offerShown = !free && plan.offer && offerPriceFor(plan, period, now) !== null ? plan.offer.percentOff : null;
  const saving = !free && period === "Yearly" ? yearlySavingPercent(plan) : null;
  const badge = offerShown !== null ? offerBadge(offerShown) : saving !== null ? planSavingBadge(saving) : null;
  // W3 adds maxSmsPerMonth; until the API sends it the line falls back to the notifications allowance.
  const hasSms = plan.maxSmsPerMonth !== undefined;
  const messages = hasSms ? (plan.maxSmsPerMonth ?? null) : plan.maxNotificationsPerMonth;
  // "0 SMS reminders a month" would read as no reminders at all; Free's go by email.
  const messagesText: string = free && plan.maxSmsPerMonth === 0 ? FREE_MESSAGES_LINE : messagesLine(messages, hasSms);

  return (
    <section
      aria-labelledby={headingId}
      // min-w-0 (FU11): a grid item is as wide as its widest word by default; this lets the card fit the column.
      className={cn("flex min-w-0 flex-col rounded-lg border bg-card p-6 max-[359px]:p-4", recommended && "border-2 border-primary")}
    >
      <div className="flex flex-wrap items-center gap-2">
        <h2 id={headingId} className="text-lg font-semibold">
          {plan.name}
        </h2>
        {recommended && (
          <span className="rounded-full bg-accent px-2.5 py-0.5 text-xs font-semibold text-accent-foreground">
            {RECOMMENDED_CHIP}
          </span>
        )}
      </div>
      {tagline && <p className="mt-1 text-sm text-muted-foreground">{tagline}</p>}

      {free ? <FreePlanPrice plan={plan} /> : <PlanPrice plan={plan} period={period} now={now} />}

      <ul className="mt-4 space-y-1 text-sm" aria-label={`${plan.name} allowances`}>
        <li className="font-medium">{artistsLine(plan.maxArtists)}</li>
        <li>{messagesText}</li>
        <li>{appointmentsLine(plan.maxAppointmentsPerMonth)}</li>
      </ul>

      <Link
        to="/register"
        className={cn(buttonVariants({ variant: recommended ? "default" : "outline", wrapLabel: true }), "mt-6 min-h-11")}
      >
        {choosePlan(plan.name)}
        {badge !== null && (
          <span
            className={cn(
              "rounded-full px-2 py-0.5 text-xs font-semibold",
              recommended ? "bg-primary-foreground text-primary" : "bg-accent text-accent-foreground",
            )}
          >
            <span className="sr-only">, </span>
            {badge}
          </span>
        )}
      </Link>

      <IncludedList plan={plan} headingId={includedId} />
    </section>
  );
}
