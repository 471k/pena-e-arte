import { useId, type ReactElement } from "react";
import { Check } from "lucide-react";
import { cn } from "@/shared/utils/cn";

interface FilterChipsProps {
  /** The row's visible label, which also names the group. */
  label:      string;
  options:    ReadonlyArray<{ value: string; label: string }>;
  value:      string;
  onChange:   (value: string) => void;
  className?: string;
}

/**
 * One labelled row of filter buttons, one of them on (DISCOVER-FIXES 5.8). The one that is on has a check mark as
 * well as the filled look, so it isn't told by colour alone. The row wraps at every width, never scrolls sideways
 * (D10); the padding is in px, so at 200% text a chip still fits a 320px screen.
 */
export function FilterChips({ label, options, value, onChange, className }: FilterChipsProps): ReactElement {
  const labelId: string = useId();
  return (
    <div className={cn("flex flex-col gap-1.5 page-md:flex-row page-md:gap-3", className)}>
      <span id={labelId} className="shrink-0 text-sm text-muted-foreground page-md:w-12 page-md:pt-3">{label}</span>
      <div role="group" aria-labelledby={labelId} className="flex min-w-0 flex-wrap gap-2">
        {options.map((option) => {
          const on: boolean = option.value === value;
          return (
            <button
              key={option.value}
              type="button"
              aria-pressed={on}
              onClick={() => onChange(option.value)}
              className={cn(
                "inline-flex min-h-11 max-w-full items-center gap-1.5 rounded-full border px-[16px] py-1.5 text-left text-sm transition-colors",
                "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 focus-visible:ring-offset-background",
                on
                  ? "border-foreground bg-foreground font-semibold text-background"
                  : "border-border text-foreground hover:bg-accent hover:text-accent-foreground",
              )}
            >
              {on && <Check className="h-3.5 w-3.5 shrink-0" strokeWidth={2.5} aria-hidden="true" />}
              {option.label}
            </button>
          );
        })}
      </div>
    </div>
  );
}
