import { useEffect, useRef } from "react";
import { REGISTER_COPY } from "./registerCopy";
import type { Summary } from "./registerErrors";

/**
 * What to fix, at the top of the form: one link per error that puts the focus on its field (the GOV.UK Design System's
 * error summary). It takes the focus when it appears. The messages under the fields stay.
 */
export function RegisterErrorSummary({ summary, onFix }: {
  summary: Summary | null;
  /** Default: focus the control. The studio form's server errors may first have to go back a step. */
  onFix?: (target: string) => void;
}) {
  const box = useRef<HTMLDivElement>(null);
  useEffect(() => {
    if (summary) box.current?.focus();
  }, [summary]);

  if (!summary) return null;

  const fix = onFix ?? ((target: string) => document.getElementById(target)?.focus());
  return (
    <div
      ref={box}
      role="alert"
      tabIndex={-1}
      className="space-y-2 rounded-md border-2 border-destructive-text p-4 text-sm focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2 ring-offset-background"
    >
      {"serverError" in summary ? (
        <p className="text-destructive-text">{summary.serverError}</p>
      ) : (
        <>
          <h2 className="font-semibold">{REGISTER_COPY.fixToContinue(summary.items.length)}</h2>
          <ul className="list-disc space-y-1 pl-5">
            {summary.items.map((item) => (
              <li key={item.target}>
                <a
                  href={`#${item.target}`}
                  onClick={(event) => {
                    event.preventDefault();
                    fix(item.target);
                  }}
                  className="rounded-sm text-destructive-text underline underline-offset-2 focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
                >
                  {item.message}
                </a>
              </li>
            ))}
          </ul>
        </>
      )}
    </div>
  );
}
