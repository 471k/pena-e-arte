import type { MouseEvent, ReactElement } from "react";
import { Link } from "react-router-dom";
import { cn } from "@/shared/utils/cn";
import { EMPTY_PARTS, type SearchParts } from "./parseSearchQuery";
import { searchEverywherePath, searchPath } from "./searchPath";
import {
  NO_RESULTS_BROWSE_ALL,
  NO_RESULTS_LINE,
  noResultsEveryCity,
  noResultsEveryStudioIn,
  noResultsHeading,
} from "./searchCopy";

// REDESIGN-INK P2.6 (NoResults screen): shown when the active tab is empty after loading and the search has a style
// and/or a city. Up to three ways out; no "closest city with studios" (no data for it yet) and no email capture
// (Legal's open question).

interface Way {
  label: string;
  parts: SearchParts;
}

/** A plain click stays on the page (the search changes in place); a modified click opens the link as links do. */
function inPlace(event: MouseEvent<HTMLAnchorElement>, run: () => void): void {
  if (event.button !== 0 || event.metaKey || event.ctrlKey || event.shiftKey || event.altKey) return;
  event.preventDefault();
  run();
}

export function NoSearchResults({ parts, onSearch }: { parts: SearchParts; onSearch: (parts: SearchParts) => void }): ReactElement {
  const ways: Way[] = [];
  if (parts.style && parts.city) {
    ways.push({ label: noResultsEveryCity(parts.style), parts: { ...parts, city: null } });
    ways.push({ label: noResultsEveryStudioIn(parts.city), parts: { ...parts, style: null } });
  }
  ways.push({ label: NO_RESULTS_BROWSE_ALL, parts: EMPTY_PARTS });

  return (
    <section
      aria-labelledby="no-results-heading"
      data-testid="no-search-results"
      className="mx-auto my-6 flex max-w-3xl flex-col items-center gap-6 rounded-lg bg-paper px-6 py-10 text-center text-paper-foreground
                 page-md:flex-row page-md:items-center page-md:text-left"
    >
      <img
        src="/images/home/flash/japanese-480.webp"
        width={480}
        height={480}
        alt=""
        loading="lazy"
        decoding="async"
        className="h-auto w-40 shrink-0 page-md:w-48"
      />
      <div className="min-w-0 space-y-3">
        <h2 id="no-results-heading" className="text-[clamp(1.5rem,3vw,2rem)] font-semibold leading-tight tracking-[-0.03em] [overflow-wrap:anywhere]">
          {noResultsHeading(parts)}
        </h2>
        <p className="text-base">{NO_RESULTS_LINE}</p>
        <ul className="flex flex-wrap justify-center gap-3 pt-2 page-md:justify-start">
          {ways.map((way, index) => (
            <li key={way.label}>
              <Link
                to={parts.city && !way.parts.city ? searchEverywherePath(way.parts) : searchPath(way.parts)}
                onClick={(event) => inPlace(event, () => onSearch(way.parts))}
                // The empty state's buttons (DiscoverStates.tsx) in this block's own colours: the first filled, the rest outlined.
                className={cn(
                  "inline-flex min-h-12 max-w-full items-center justify-center rounded-md border border-paper-foreground px-[20px] py-2 text-center text-sm",
                  "[overflow-wrap:anywhere] focus-visible:outline-hidden focus-visible:ring-[3px] focus-visible:ring-paper-link focus-visible:ring-offset-2 focus-visible:ring-offset-paper",
                  index === 0
                    ? "bg-paper-foreground font-semibold text-paper hover:bg-paper-foreground/90"
                    : "text-paper-foreground hover:underline hover:underline-offset-4",
                )}
              >
                {way.label}
              </Link>
            </li>
          ))}
        </ul>
      </div>
    </section>
  );
}
