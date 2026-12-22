import { useState } from "react";
import { Link } from "react-router-dom";
import { STUDIO_H1 } from "../publicLayout";
import { StudioContentLayout } from "./StudioContentLayout";
import { MarketingCtaRow } from "./MarketingCtaRow";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { useGetPublicPlansQuery, type PublicPlanResponse } from "../publicApi";
import { ROUTE_META } from "@/shared/seo/siteRoutes";
import { cn } from "@/shared/utils/cn";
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
  showCancelExportLineFrom,
  trialDaysFrom,
  type BillingPeriod,
} from "./pricing/pricingPlans";
import {
  CANCEL_EXPORT_AFTER,
  CANCEL_EXPORT_BEFORE,
  CANCEL_EXPORT_HELP_HREF,
  CANCEL_EXPORT_LINK,
  OPENS_IN_NEW_TAB,
  PRICING_HEADLINE,
  PRICING_SUBLINE,
  SMALL_PRINT_REFUND_AFTER,
  SMALL_PRINT_REFUND_BEFORE,
  SMALL_PRINT_REFUND_LINK,
  smallPrintTrial,
  SMALL_PRINT_VAT,
  TRIAL_ENDS_TRIGGER,
  TRIAL_PRICE_LINE,
  TRIAL_INCLUDES_TRIGGER,
  offerAfterEnd,
  offerCountdown,
  offerStrip,
} from "../pricingCopy";

// The pricing page (LP2, 2026-12-04): a Monthly / Annual switch, the free-trial card on top, then the plan
// cards, Free first, each with the same included rows. Free was one line under the trial card (assumption A1) until
// Phi made it a card like the others (FC1, 19 Dec 2026). Every plan name, price and limit comes from GET /public/plans.

// Literal strings, so Tailwind generates them. Four cards: 2 x 2 from `md`, side by side from `xl`. Fewer: side by side
// from `lg`. Stacked below that.
const GRID_FOUR: string = "md:grid-cols-2 xl:grid-cols-4";
const GRID_THREE: string = "lg:grid-cols-3";

const TEXT_BUTTON: string =
  "min-h-11 rounded-sm text-sm text-link underline underline-offset-2 focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring";

export function PricingPage() {
  const { data: plans, isLoading, isError } = useGetPublicPlansQuery();
  const [period, setPeriod] = useState<BillingPeriod>("Monthly");

  const paid = (plans ?? []).filter(isPaidPlan);
  const free = (plans ?? []).find(isFreePlan);
  // Free first whatever order the API sends; the paid plans keep the API's order.
  const cards: PublicPlanResponse[] = [...(free ? [free] : []), ...paid];
  // W2: the trial length comes from the catalogue; 14 (TRIAL_DAYS) until plans arrive or if the API sends none.
  const trialDays = trialDaysFrom(plans ?? []);
  // D29 step 1: the cancel-and-export line follows a server setting (off unless set). Absent reads as off.
  const showCancelExportLine = showCancelExportLineFrom(plans ?? []);
  const saving = maxYearlySavingPercent(paid);
  // One clock for the whole page (phase 5): it ticks each minute while any offer's end is ahead, so the countdown
  // moves and, at the end, the strip, the struck prices and the badges drop together without a reload.
  const now = useMinuteClock(latestOfferEnd(paid));
  const offer = liveOfferSummary(paid, now);
  // The last day the offer is on (Tirane date of endsAtUtc - 1 ms); with mixed offers, of the earliest end.
  const lastDay = offer ? offerLastDay(offer.endsAtUtc) : null;
  const timeLeft = offer ? formatTimeLeft(offer.endsAtUtc, new Date(now)) : null;

  return (
    <StudioContentLayout
      title={ROUTE_META["/pricing"].title}
      description={ROUTE_META["/pricing"].description}
      canonicalPath="/pricing"
    >
      <h1 className={STUDIO_H1}>{PRICING_HEADLINE}</h1>
      <p className="mt-3 max-w-2xl text-muted-foreground">{PRICING_SUBLINE}</p>

      {isLoading && (
        <div className={cn("mt-8 grid gap-6", GRID_FOUR)} aria-label="Loading pricing" aria-busy="true">
          <Skeleton className="h-96 rounded-lg" />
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
              priceLine={TRIAL_PRICE_LINE}
              offer={offer && lastDay ? offerStrip(offer.percentOff, lastDay, offer.uniform) : null}
              offerCountdown={timeLeft !== null ? offerCountdown(timeLeft) : null}
              actions={
                <>
                  <TrialIncludesDialog days={trialDays} trigger={<button type="button" className={TEXT_BUTTON}>{TRIAL_INCLUDES_TRIGGER}</button>} />
                  <TrialEndsDialog days={trialDays} trigger={<button type="button" className={TEXT_BUTTON}>{TRIAL_ENDS_TRIGGER}</button>} />
                </>
              }
            />
          </div>

          {cards.length > 0 && (
            <div className={cn("mt-8 grid gap-6", cards.length >= 4 ? GRID_FOUR : GRID_THREE)}>
              {cards.map((plan) => (
                <PlanCard key={plan.name} plan={plan} period={period} now={now} />
              ))}
            </div>
          )}

          {/* D29 step 1. It renders with the plans (same response), so nothing moves after the page has painted.
              The link is a plain <a>: the manual is a static file outside the router, and has no way back to this
              page, so it opens in a new tab (the manual's own integration note). */}
          {showCancelExportLine && (
            <p className="mt-6 text-sm" data-testid="pricing-cancel-export-line">
              {CANCEL_EXPORT_BEFORE}
              <a
                href={CANCEL_EXPORT_HELP_HREF}
                target="_blank"
                rel="noopener noreferrer"
                className="rounded-sm text-link underline underline-offset-2 focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
              >
                {CANCEL_EXPORT_LINK}
                <span className="sr-only">{OPENS_IN_NEW_TAB}</span>
              </a>
              {CANCEL_EXPORT_AFTER}
            </p>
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
    </StudioContentLayout>
  );
}
