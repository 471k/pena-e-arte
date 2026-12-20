import type { ReactElement, ReactNode } from "react";
import { Info } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";
import { emptyLine, TRY_AGAIN } from "../discoverCopy";

// What both Discover tabs show around their results (DISCOVER-FIXES 5.6, 5.8, 5.9): the "you're seeing everywhere"
// notice, the count, the empty state and the error state.

/**
 * The notice of an automatic widening (D3). The status region is always there and only its content comes and goes:
 * a region added together with its text is often not announced.
 */
export function WidenedNotice({ text, action, onAction }: { text: string | null; action: string; onAction: () => void }): ReactElement {
  return (
    <div role="status">
      {text !== null && (
        <div
          data-testid="widened-notice"
          className="flex flex-wrap items-center gap-x-5 gap-y-1 rounded-md border border-rule bg-card px-[16px] py-2 text-card-foreground"
        >
          <p className="flex min-w-0 flex-1 basis-64 items-center gap-2.5 text-sm">
            <Info className="h-5 w-5 shrink-0 text-info-text" aria-hidden="true" />
            <span className="min-w-0">{text}</span>
          </p>
          <button
            type="button"
            onClick={onAction}
            className="inline-flex min-h-11 items-center rounded-sm text-left text-sm text-link underline underline-offset-4 hover:text-foreground
                       focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
          >
            {action}
          </button>
        </div>
      )}
    </div>
  );
}

/** "8 works in Tirana", read out when it changes, with the tab's own control (the sort menu) at the other end. */
export function ResultBar({ text, children }: { text: string; children?: ReactNode }): ReactElement {
  return (
    <div className="flex min-h-6 flex-wrap items-center justify-between gap-x-4 gap-y-2">
      <p className="text-sm font-semibold" aria-live="polite" aria-atomic="true" data-testid="result-count">{text}</p>
      {children}
    </div>
  );
}

export interface EmptyAction {
  label: string;
  run:   () => void;
}

/** Nothing found: what was looked for, and the ways on that fit it. The first is the likeliest one. */
export function DiscoverEmptyState({ heading, actions }: { heading: string; actions: ReadonlyArray<EmptyAction> }): ReactElement {
  return (
    <section className="max-w-2xl py-8" data-testid="discover-empty">
      <h2 className="text-2xl font-semibold leading-tight [overflow-wrap:anywhere]">{heading}</h2>
      <p className="mt-3 text-base text-muted-foreground">{emptyLine(actions.length)}</p>
      <div className="mt-6 flex flex-wrap gap-3">
        {actions.map((action, index) => (
          <button
            key={action.label}
            type="button"
            onClick={action.run}
            className={cn(
              "inline-flex min-h-12 max-w-full items-center justify-center rounded-md border px-[20px] py-2 text-center text-sm transition-colors",
              "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 focus-visible:ring-offset-background",
              index === 0
                ? "border-foreground bg-foreground font-semibold text-background hover:bg-foreground/90"
                : "border-border text-foreground hover:bg-accent hover:text-accent-foreground",
            )}
          >
            {action.label}
          </button>
        ))}
      </div>
    </section>
  );
}

export function DiscoverErrorState({ message, onRetry }: { message: string; onRetry: () => void }): ReactElement {
  return (
    <div role="alert" className="max-w-2xl py-8">
      <p className="text-base">{message}</p>
      <Button variant="outline" wrapLabel onClick={onRetry} className="mt-4 min-h-11">{TRY_AGAIN}</Button>
    </div>
  );
}
