import type { ReactNode } from "react";
import { Link } from "react-router-dom";
import { buttonVariants } from "@/shared/components/ui/button";
import { TRIAL_CHIPS, TRIAL_CHIPS_LABEL, TRIAL_CTA, TRIAL_TEXT, TRIAL_TITLE } from "../../pricingCopy";

interface TrialCardProps {
  /** The pop-up triggers (phase 2), rendered under the chips. */
  actions?: ReactNode;
}

// The top card: the free trial (D11: no card; D12: then Free, nothing charged). Its button registers the studio.
export function TrialCard({ actions }: TrialCardProps) {
  return (
    <section aria-labelledby="pricing-trial-title" className="rounded-lg border-2 border-primary bg-card p-6">
      <h2 id="pricing-trial-title" className="text-xl font-semibold">
        {TRIAL_TITLE}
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
