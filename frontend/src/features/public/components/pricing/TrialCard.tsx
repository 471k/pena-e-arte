import type { ReactNode } from "react";
import { Link } from "react-router-dom";
import { buttonVariants } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";
import {
  TRIAL_CHIPS,
  TRIAL_CHIPS_LABEL,
  TRIAL_CTA,
  TRIAL_HIGHLIGHT,
  TRIAL_PRICE_LINE,
  TRIAL_TEXT,
  trialTitle,
} from "../../pricingCopy";

interface TrialCardProps {
  /** The trial length, from the catalogue (trialDaysFrom). */
  days: number;
  /** The pop-up triggers (phase 2), rendered under the chips. */
  actions?: ReactNode;
  /** The launch-offer strip's text (phase 3), only while an offer from the API is live. */
  offer?: string | null;
  /** The countdown's text (phase 5), only alongside `offer`. Plain text, no aria-live: a minute ticker read out would be noise. */
  offerCountdown?: string | null;
  /** The price line (P16), above the button. Defaults to marketing's line. */
  priceLine?: string;
}

// The top card: the free trial (D11: no card; D12: what happens when it ends). Its button registers the studio.
// Two halves from `md` up (marketing sheet P-C / P-D, 5 Dec): the left half says what the trial is (title, P8
// highlight, text, chips, pop-up links); the right half is the action (offer strip and countdown while an offer runs,
// the P16 price line, the button). Below `md` the halves stack in that order.
export function TrialCard({ days, actions, offer = null, offerCountdown = null, priceLine = TRIAL_PRICE_LINE }: TrialCardProps) {
  return (
    <section
      aria-labelledby="pricing-trial-title"
      className="grid gap-6 rounded-lg border-2 border-primary bg-card p-6 md:grid-cols-[3fr_2fr] md:gap-8"
    >
      <div className="min-w-0">
        <h2 id="pricing-trial-title" className="text-xl font-semibold">
          {trialTitle(days)}
        </h2>
        <p className="mt-1 font-medium text-link">{TRIAL_HIGHLIGHT}</p>
        <p className="mt-2 text-muted-foreground">{TRIAL_TEXT}</p>
        <ul aria-label={TRIAL_CHIPS_LABEL} className="mt-4 flex flex-wrap gap-2">
          {TRIAL_CHIPS.map((chip) => (
            <li key={chip} className="rounded-full bg-accent px-3 py-1 text-xs font-medium text-accent-foreground">
              {chip}
            </li>
          ))}
        </ul>
        {actions && <div className="mt-4 flex flex-wrap items-center gap-x-4 gap-y-1">{actions}</div>}
      </div>

      <div className="flex min-w-0 flex-col justify-center gap-4 md:border-l md:pl-8">
        {offer !== null && (
          <p className="rounded-sm bg-accent px-3 py-2 text-sm font-medium text-accent-foreground">
            {offer}
            {offerCountdown !== null && <span>. {offerCountdown}</span>}
          </p>
        )}
        <p className="text-sm">{priceLine}</p>
        <Link
          to="/register"
          className={cn(buttonVariants({ variant: "default", size: "lg", wrapLabel: true }), "self-start")}
        >
          {TRIAL_CTA}
        </Link>
      </div>
    </section>
  );
}
