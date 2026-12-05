import type { ReactNode } from "react";
import { Link } from "react-router-dom";
import { buttonVariants } from "@/shared/components/ui/button";
import { TRIAL_CHIPS, TRIAL_CHIPS_LABEL, TRIAL_CTA, TRIAL_TEXT, trialTitle } from "../../pricingCopy";

interface TrialCardProps {
  /** The trial length, from the catalogue (trialDaysFrom). */
  days: number;
  /** The pop-up triggers (phase 2), rendered under the chips. */
  actions?: ReactNode;
  /** The launch-offer strip's text (phase 3), only while an offer from the API is live. */
  offer?: string | null;
  /** The countdown's text (phase 5), only alongside `offer`. Plain text, no aria-live: a minute ticker read out would be noise. */
  offerCountdown?: string | null;
}

// The top card: the free trial (D11: no card; D12: then Free, nothing charged). Its button registers the studio.
export function TrialCard({ days, actions, offer = null, offerCountdown = null }: TrialCardProps) {
  return (
    <section aria-labelledby="pricing-trial-title" className="rounded-lg border-2 border-primary bg-card p-6">
      {offer !== null && (
        <p className="-mt-1 mb-4 rounded-sm bg-accent px-3 py-2 text-sm font-medium text-accent-foreground">
          {offer}
          {offerCountdown !== null && <span>. {offerCountdown}</span>}
        </p>
      )}
      <h2 id="pricing-trial-title" className="text-xl font-semibold">
        {trialTitle(days)}
      </h2>
      <p className="mt-2 text-muted-foreground">{TRIAL_TEXT}</p>
      <ul aria-label={TRIAL_CHIPS_LABEL} className="mt-4 flex flex-wrap gap-2">
        {TRIAL_CHIPS.map((chip) => (
          <li key={chip} className="rounded-full bg-accent px-3 py-1 text-xs font-medium text-accent-foreground">
            {chip}
          </li>
        ))}
      </ul>
      <div className="mt-5 flex flex-wrap items-center gap-x-4 gap-y-3">
        <Link to="/register" className={buttonVariants({ variant: "default", size: "lg", wrapLabel: true })}>
          {TRIAL_CTA}
        </Link>
        {actions}
      </div>
    </section>
  );
}
