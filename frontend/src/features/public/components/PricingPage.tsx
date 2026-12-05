import { useState } from "react";
import { Link } from "react-router-dom";
import { PublicContentLayout } from "./PublicContentLayout";
import { MarketingCtaRow } from "./MarketingCtaRow";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { useGetPublicPlansQuery } from "../publicApi";
import { ROUTE_META } from "@/shared/seo/siteRoutes";
import { BillingSwitch } from "./pricing/BillingSwitch";
import { TrialCard } from "./pricing/TrialCard";
import { PlanCard } from "./pricing/PlanCard";
import { TrialEndsDialog } from "./pricing/TrialEndsDialog";
import { TrialIncludesDialog } from "./pricing/TrialIncludesDialog";
import { useMinuteClock } from "./pricing/useMinuteClock";
import {
  formatTimeLeft,
  isFreePlan,
  latestOfferEnd,
  offerLastDay,
  isPaidPlan,
  liveOfferSummary,
  maxYearlySavingPercent,
  trialDaysFrom,
  trialEndsOnFreeFrom,
  type BillingPeriod,
} from "./pricing/pricingPlans";
import {
  PRICING_HEADLINE,
  PRICING_SUBLINE,
  SMALL_PRINT_REFUND_AFTER,
  SMALL_PRINT_REFUND_BEFORE,
  SMALL_PRINT_REFUND_LINK,
  smallPrintTrial,
  SMALL_PRINT_VAT,
  TRIAL_ENDS_TRIGGER,
  TRIAL_INCLUDES_TRIGGER,
  appointmentsLine,
  artistsLine,
  freeLine,
  offerAfterEnd,
  offerCountdown,
  offerStrip,
  trialPriceLine,
} from "../pricingCopy";

// The pricing page (LP2, 2026-12-04): a Monthly / Annual switch, the free-trial card on top with the Free plan
// as one line under it (assumption A1), then the paid plans side by side from `lg` (stacked below), each with the
// same included rows. Every plan name, price and limit comes from GET /public/plans.

const TEXT_BUTTON: string =
  "min-h-11 rounded-sm text-sm text-link underline underline-offset-2 focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";

export function PricingPage() {
  const { data: plans, isLoading, isError } = useGetPublicPlansQuery();
  const [period, setPeriod] = useState<BillingPeriod>("Monthly");

  const paid = (plans ?? []).filter(isPaidPlan);
  const free = (plans ?? []).find(isFreePlan);
  // W2: the trial length comes from the catalogue; 14 (TRIAL_DAYS) until plans arrive or if the API sends none.
  const trialDays = trialDaysFrom(plans ?? []);
  // LP2 (5 Dec): the trial's outcome follows the server's billing provider (POK: Free; Stripe: read-only grace
  // period). Absent reads as Stripe. Flips at W1 step 4 with no release.
  const endsOnFree = trialEndsOnFreeFrom(plans ?? []);
  const saving = maxYearlySavingPercent(paid);
  // One clock for the whole page (phase 5): it ticks each minute while any offer's end is ahead, so the countdown
  // moves and, at the end, the strip, the struck prices and the badges drop together without a reload.
  const now = useMinuteClock(latestOfferEnd(paid));
  const offer = liveOfferSummary(paid, now);
  // The last day the offer is on (Tirane date of endsAtUtc - 1 ms); with mixed offers, of the earliest end.
  const lastDay = offer ? offerLastDay(offer.endsAtUtc) : null;
  const timeLeft = offer ? formatTimeLeft(offer.endsAtUtc, new Date(now)) : null;

  return (
    <PublicContentLayout
      title={ROUTE_META["/pricing"].title}
      description={ROUTE_META["/pricing"].description}
      canonicalPath="/pricing"
      wide
    >
      <h1 className="text-3xl font-semibold tracking-tight">{PRICING_HEADLINE}</h1>
      <p className="mt-3 max-w-2xl text-muted-foreground">{PRICING_SUBLINE}</p>

      {isLoading && (
        <div className="mt-8 grid gap-6 lg:grid-cols-3" aria-label="Loading pricing" aria-busy="true">
          <Skeleton className="h-96 rounded-lg" />
          <Skeleton className="h-96 rounded-lg" />
          <Skeleton className="h-96 rounded-lg" />
        </div>
      )}

      {isError && (
        <p className="mt-8 text-sm text-muted-foreground">
          Pricing is temporarily unavailable. Please try again shortly, or{" "}
          <Link to="/contact" className="text-link underline underline-offset-2">
            contact us
          </Link>
          .
        </p>
      )}

      {!isLoading && !isError && plans && plans.length === 0 && (
        <p className="mt-8 text-sm text-muted-foreground">
          Pricing is being finalized.{" "}
          <Link to="/contact" className="text-link underline underline-offset-2">
            Get in touch
          </Link>{" "}
          for current rates.
        </p>
      )}

      {!isLoading && !isError && plans && plans.length > 0 && (
        <>
          <div className="mt-8">
            <BillingSwitch value={period} onChange={setPeriod} savingPercent={saving} />
          </div>

          <div className="mt-6">
            <TrialCard
              days={trialDays}
              priceLine={trialPriceLine(endsOnFree)}
              offer={offer && lastDay ? offerStrip(offer.percentOff, lastDay, offer.uniform) : null}
              offerCountdown={timeLeft !== null ? offerCountdown(timeLeft) : null}
              actions={
                <>
                  <TrialIncludesDialog days={trialDays} trigger={<button type="button" className={TEXT_BUTTON}>{TRIAL_INCLUDES_TRIGGER}</button>} />
                  <TrialEndsDialog days={trialDays} endsOnFree={endsOnFree} trigger={<button type="button" className={TEXT_BUTTON}>{TRIAL_ENDS_TRIGGER}</button>} />
                </>
              }
            />
            {free && (
              <p className="mt-3 text-sm text-muted-foreground">
                {freeLine(artistsLine(free.maxArtists), appointmentsLine(free.maxAppointmentsPerMonth))}
              </p>
            )}
          </div>

          {paid.length > 0 && (
            <div className="mt-8 grid gap-6 lg:grid-cols-3">
              {paid.map((plan) => (
                <PlanCard key={plan.name} plan={plan} period={period} now={now} />
              ))}
            </div>
          )}

          <div className="mt-8 space-y-1 text-xs text-muted-foreground">
            <p>{smallPrintTrial(trialDays)}</p>
            {lastDay !== null && <p>{offerAfterEnd(lastDay)}</p>}
            <p>
              {SMALL_PRINT_REFUND_BEFORE}
              <Link to="/terms" className="text-link underline underline-offset-2">
                {SMALL_PRINT_REFUND_LINK}
              </Link>
              {SMALL_PRINT_REFUND_AFTER}
            </p>
            {SMALL_PRINT_VAT !== null && <p>{SMALL_PRINT_VAT}</p>}
            <p>
              <TrialEndsDialog
                days={trialDays}
                endsOnFree={endsOnFree}
                trigger={
                  <button type="button" className="rounded-sm text-link underline underline-offset-2 focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring">
                    {TRIAL_ENDS_TRIGGER}
                  </button>
                }
              />
            </p>
          </div>
        </>
      )}

      <MarketingCtaRow showPricing={false} />
    </PublicContentLayout>
  );
}
