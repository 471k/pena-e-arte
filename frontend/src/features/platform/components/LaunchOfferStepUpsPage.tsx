import { Link, useSearchParams } from "react-router-dom";
import { TrendingUp } from "lucide-react";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Button } from "@/shared/components/ui/button";
import { Label } from "@/shared/components/ui/label";
import { formatCurrency } from "@/shared/utils/formatCurrency";
import { useGetLaunchOfferStepUpsQuery } from "@/features/platform/platformApi";
import type { LaunchOfferStepUpListItem, LaunchOfferStepUpState } from "@/features/platform/platform.types";

export const STEP_UP_PAGE_SIZE = 50;

export const STEP_UP_EMPTY = "No studio is on the launch offer step-up yet.";

const STATES: { value: LaunchOfferStepUpState; label: string }[] = [
  { value: "Pending",   label: "Notice not sent yet" },
  { value: "Notified",  label: "Notice sent" },
  { value: "Scheduled", label: "Move scheduled" },
  { value: "Moved",     label: "Moved" },
  { value: "FellBack",  label: "Not paid, on Free" },
  { value: "Skipped",   label: "Not moved" },
];

function stateLabel(state: LaunchOfferStepUpState): string {
  return STATES.find((s) => s.value === state)?.label ?? state;
}

function isState(value: string | null): value is LaunchOfferStepUpState {
  return STATES.some((s) => s.value === value);
}

// The offer's dates (the notice month, the earliest move) are computed in Europe/Tirane, so they are shown there.
function formatTiraneDay(iso: string | null): string {
  if (!iso) return "Not yet";
  return new Date(iso).toLocaleDateString("en-GB", {
    day: "numeric", month: "short", year: "numeric", timeZone: "Europe/Tirane",
  });
}

function StepUpTable({ rows }: { rows: LaunchOfferStepUpListItem[] }) {
  if (rows.length === 0) {
    return <p className="text-center text-xs text-muted-foreground py-12">{STEP_UP_EMPTY}</p>;
  }

  return (
    <div className="overflow-x-auto rounded-md border">
      <table className="w-full text-xs">
        <thead>
          <tr className="border-b bg-muted/40 text-left text-muted-foreground">
            <th className="px-3 py-2 font-medium">Studio</th>
            <th className="px-3 py-2 font-medium">Plan</th>
            <th className="px-3 py-2 font-medium">Notice sent</th>
            <th className="px-3 py-2 font-medium">Earliest move</th>
            <th className="px-3 py-2 font-medium">State</th>
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={row.id} className="border-b last:border-b-0">
              <td className="px-3 py-2">
                <Link to={`/platform/studios/${row.studioId}`} className="font-medium underline-offset-4 hover:underline">
                  {row.studioName || <span className="font-mono text-[10px]">{row.studioId.slice(0, 8)}</span>}
                </Link>
              </td>
              <td className="px-3 py-2 text-muted-foreground">
                {row.planName || "Unknown plan"}{row.interval ? ` (${row.interval.toLowerCase()})` : ""}
                <span className="block text-[11px]">Standard price {formatCurrency(row.standardAmount, row.currency)}</span>
              </td>
              <td className="px-3 py-2 whitespace-nowrap">{formatTiraneDay(row.noticeSentAt)}</td>
              <td className="px-3 py-2 whitespace-nowrap">{formatTiraneDay(row.earliestMove)}</td>
              <td className="px-3 py-2">
                {stateLabel(row.state)}
                {row.dueAt && row.state === "Scheduled" && (
                  <span className="block text-[11px] text-muted-foreground">On {formatTiraneDay(row.dueAt)}</span>
                )}
                {row.outcome && row.state !== "Scheduled" && row.state !== "Notified" && (
                  <span className="block font-mono text-[10px] text-muted-foreground">{row.outcome}</span>
                )}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}

/** #596 (d): the platform admin's read-only list of launch-offer subscribers in the step-up to the standard price. */
export function LaunchOfferStepUpsPage() {
  useDocumentMeta({ title: "Offer step-ups — Platform Admin", canonical: "/platform/launch-offer-step-ups" });

  // The state filter and the page live in the URL, like the audit log: a reload or a shared link keeps them.
  const [params, setParams] = useSearchParams();
  const rawState = params.get("state");
  const state = isState(rawState) ? rawState : undefined;
  const page = Math.max(1, Number.parseInt(params.get("page") ?? "1", 10) || 1);

  function setState(value: string) {
    setParams((prev) => {
      const next = new URLSearchParams(prev);
      if (value) next.set("state", value); else next.delete("state");
      next.delete("page");
      return next;
    }, { replace: true });
  }

  function setPage(nextPage: number) {
    setParams((prev) => {
      const next = new URLSearchParams(prev);
      if (nextPage > 1) next.set("page", String(nextPage)); else next.delete("page");
      return next;
    });
  }

  const { data, isLoading, isFetching, isError, refetch } = useGetLaunchOfferStepUpsQuery({
    ...(state ? { state } : {}),
    page,
    pageSize: STEP_UP_PAGE_SIZE,
  });
  const pageCount = data ? Math.max(1, Math.ceil(data.totalCount / STEP_UP_PAGE_SIZE)) : 1;

  return (
    <div className="min-h-page bg-background">
      <header className="flex items-center gap-2 px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <TrendingUp className="h-5 w-5" aria-hidden="true" />
        <h1 className="font-semibold tracking-tight text-base">Offer step-ups</h1>
        {data && (
          <span className="ml-1 text-xs px-1.5 py-0.5 rounded-full bg-muted text-muted-foreground font-medium">
            {data.totalCount}
          </span>
        )}
      </header>

      <main className="max-w-4xl mx-auto px-4 py-4 space-y-4">
        <p className="text-xs text-muted-foreground">
          Studios on a launch offer price that move to the standard price after the offer ends. Each gets a notice, and
          no move happens before the first renewal at least 30 days after it. This page only shows the list. Dates
          are in Europe/Tirane, the offer's time zone.
        </p>

        <div className="grid grid-cols-2 page-md:grid-cols-3 gap-3">
          <div className="space-y-1">
            <Label htmlFor="filter-step-up-state" className="text-xs">State</Label>
            <select id="filter-step-up-state" value={state ?? ""} onChange={(e) => setState(e.target.value)}
              className="h-8 w-full rounded-md border border-input bg-background px-2 text-xs">
              <option value="">All states</option>
              {STATES.map((s) => <option key={s.value} value={s.value}>{s.label}</option>)}
            </select>
          </div>
        </div>

        {isLoading && (
          <div className="space-y-2">
            {[1, 2, 3].map((i) => <Skeleton key={i} className="h-8 w-full" />)}
          </div>
        )}

        {isError && (
          <p className="text-center text-sm text-destructive-text py-16" role="alert">
            Failed to load the step-up list.{" "}
            <button type="button" className="underline" onClick={() => refetch()}>
              Try again
            </button>
          </p>
        )}

        {!isLoading && !isError && data && (
          <>
            <StepUpTable rows={data.items} />
            {data.totalCount > STEP_UP_PAGE_SIZE && (
              <nav aria-label="Step-up pages" className="flex items-center justify-between gap-2 text-xs">
                <Button type="button" variant="outline" size="sm" className="h-8 text-xs"
                  disabled={page <= 1 || isFetching} onClick={() => setPage(page - 1)}>
                  Previous
                </Button>
                <span aria-live="polite">Page {page} of {pageCount}</span>
                <Button type="button" variant="outline" size="sm" className="h-8 text-xs"
                  disabled={page >= pageCount || isFetching} onClick={() => setPage(page + 1)}>
                  Next
                </Button>
              </nav>
            )}
          </>
        )}
      </main>
    </div>
  );
}
