import { Check, X } from "lucide-react";
import type { PublicPlanResponse } from "../../publicApi";
import { includedRows } from "./pricingPlans";
import { INCLUDED_HEADING, INCLUDED_NO, INCLUDED_YES } from "../../pricingCopy";

export function IncludedList({ plan, headingId }: { plan: PublicPlanResponse; headingId: string }) {
  return (
    <div className="mt-6 border-t pt-4">
      <h3 id={headingId} className="text-sm font-semibold">
        {INCLUDED_HEADING}
      </h3>
      <ul aria-labelledby={headingId} className="mt-3 space-y-2 text-sm">
        {includedRows(plan).map((row) => (
          <li key={row.label} className="flex items-start gap-2">
            {row.included ? (
              <Check role="img" aria-label={INCLUDED_YES} className="mt-0.5 h-4 w-4 shrink-0 text-success-text" />
            ) : (
              <X role="img" aria-label={INCLUDED_NO} className="mt-0.5 h-4 w-4 shrink-0 text-muted-foreground" />
            )}
            <span className={row.included ? undefined : "text-muted-foreground"}>
              {row.label}
              {row.value !== undefined && <span className="text-muted-foreground">: {row.value}</span>}
            </span>
          </li>
        ))}
      </ul>
    </div>
  );
}
