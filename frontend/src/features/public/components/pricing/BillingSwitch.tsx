import { useId } from "react";
import { cn } from "@/shared/utils/cn";
import type { BillingPeriod } from "./pricingPlans";
import { BILLING_ANNUAL, BILLING_MONTHLY, BILLING_SWITCH_LABEL, annualSavingChip } from "../../pricingCopy";

interface BillingSwitchProps {
  value: BillingPeriod;
  onChange: (value: BillingPeriod) => void;
  /** The best floored yearly saving across the paid plans; null shows no saving. */
  savingPercent: number | null;
}

// Monthly / Annual as two native radio buttons styled as a segmented switch: the browser gives the group its
// radiogroup semantics and the arrow keys, and each option is a 44px target. The Annual option's name carries
// the saving ("Annual, Save up to 16%"), so it states its effect.
export function BillingSwitch({ value, onChange, savingPercent }: BillingSwitchProps) {
  const name = useId();
  const options: ReadonlyArray<{ value: BillingPeriod; label: string; chip: string | null }> = [
    { value: "Monthly", label: BILLING_MONTHLY, chip: null },
    { value: "Yearly", label: BILLING_ANNUAL, chip: savingPercent !== null ? annualSavingChip(savingPercent) : null },
  ];

  return (
    <div
      role="radiogroup"
      aria-label={BILLING_SWITCH_LABEL}
      className="inline-flex max-w-full flex-wrap rounded-md border bg-background p-1"
    >
      {options.map((option) => {
        const checked = value === option.value;
        return (
          <label
            key={option.value}
            className={cn(
              // No colour transition: the selected state swaps at once, so there is never an in-between colour pair
              // on screen (axe caught a 3.35:1 mid-fade on CI, 4 Dec).
              "relative inline-flex min-h-11 cursor-pointer items-center gap-2 rounded-sm px-4 text-sm font-medium",
              "has-[:focus-visible]:ring-2 has-[:focus-visible]:ring-ring has-[:focus-visible]:ring-offset-2",
              checked ? "bg-primary text-primary-foreground forced-colors:border" : "text-foreground hover:bg-accent hover:text-accent-foreground",
            )}
          >
            <input
              type="radio"
              name={name}
              value={option.value}
              checked={checked}
              onChange={() => onChange(option.value)}
              className="sr-only"
            />
            {option.label}
            {option.chip && (
              <span
                className={cn(
                  "rounded-full px-2 py-0.5 text-xs font-semibold",
                  checked ? "bg-primary-foreground text-primary" : "bg-accent text-accent-foreground",
                )}
              >
                <span className="sr-only">, </span>
                {option.chip}
              </span>
            )}
          </label>
        );
      })}
    </div>
  );
}
