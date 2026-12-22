import type { ReactNode } from "react";
import { AlertTriangle, CheckCircle2, ExternalLink, HeartPulse, RefreshCw, XCircle } from "lucide-react";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { Button } from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { cn } from "@/shared/utils/cn";
import { useGetLiveVersionQuery } from "@/features/app-version";
import { useGetPlatformHealthQuery } from "@/features/platform/platformApi";
import { describeLoadError } from "./describeLoadError";
import { formatClock } from "@/features/platform/healthFormat";
import type {
  HealthFigure,
  HealthJobFailure,
  HealthRecurringJob,
  HealthSection,
  HealthState,
} from "@/features/platform/platform.types";

/** How often the page asks again. The server caches the answer 30 s, so a faster poll would only see the same one. */
export const HEALTH_POLL_MS = 60_000;

/** Grafana is not on the internet (port-forward only, k8s/observability/grafana-service.yaml); it has its own login. */
export const GRAFANA_URL = "http://localhost:3000";

export const HEALTH_EMPTY = "No health data came back. Try again in a minute.";

// The state is always written in words next to the colour, never shown by colour alone.
const STATE_WORD: Record<HealthState, string> = { ok: "OK", warn: "Needs a look", fail: "Failing" };

const STATE_STYLE: Record<HealthState, string> = {
  ok: "border-success-text/40",
  warn: "border-warning-text/60",
  fail: "border-destructive/60",
};

const STATE_TEXT: Record<HealthState, string> = {
  ok: "text-success-text",
  warn: "text-warning-text",
  fail: "text-destructive-text",
};

function StateIcon({ state }: { state: HealthState }) {
  const className = cn("h-4 w-4 shrink-0", STATE_TEXT[state]);
  if (state === "ok") return <CheckCircle2 className={className} aria-hidden="true" />;
  if (state === "warn") return <AlertTriangle className={className} aria-hidden="true" />;
  return <XCircle className={className} aria-hidden="true" />;
}

function formatWhen(iso: string | null): string {
  if (!iso) return "Never";
  return new Date(iso).toLocaleString("en-GB", { day: "numeric", month: "short", hour: "2-digit", minute: "2-digit" });
}

function figureValue(figure: HealthFigure): string {
  if (figure.count !== null) return figure.count.toLocaleString("en-GB");
  if (figure.atUtc !== null) return figure.text ? `${formatWhen(figure.atUtc)} (${figure.text})` : formatWhen(figure.atUtc);
  return figure.text ?? "—";
}

function JobFailures({ failures }: { failures: HealthJobFailure[] }) {
  if (failures.length === 0) return <p className="text-xs text-muted-foreground">No failed jobs on record.</p>;
  return (
    <ul className="space-y-1" aria-label="Latest job failures">
      {failures.map((f, i) => (
        <li key={`${f.jobType}-${f.failedAtUtc ?? i}`} className="text-xs flex flex-wrap gap-x-2">
          <span className="font-mono break-all">{f.jobType}</span>
          <span className="text-muted-foreground">{formatWhen(f.failedAtUtc)}</span>
          <span className="text-destructive-text">{f.exceptionType}</span>
        </li>
      ))}
    </ul>
  );
}

function Tile({ section, extra }: { section: HealthSection; extra?: ReactNode }) {
  return (
    <section
      aria-labelledby={`health-${section.key}`}
      data-state={section.state}
      className={cn("rounded-lg border-2 bg-card p-4 space-y-3 min-w-0", STATE_STYLE[section.state])}
    >
      <div className="flex items-start justify-between gap-2">
        <h2 id={`health-${section.key}`} className="text-sm font-semibold">{section.title}</h2>
        <span className={cn("inline-flex items-center gap-1 text-xs font-medium", STATE_TEXT[section.state])}>
          <StateIcon state={section.state} />
          {STATE_WORD[section.state]}
        </span>
      </div>
      <p className="text-sm">{section.reason}</p>
      {section.figures.length > 0 && (
        <dl className="grid grid-cols-[1fr_auto] gap-x-3 gap-y-1 text-xs">
          {section.figures.map((f) => (
            <div key={f.label} className="contents">
              <dt className="text-muted-foreground">{f.label}</dt>
              <dd className="text-right font-medium tabular-nums">{figureValue(f)}</dd>
            </div>
          ))}
        </dl>
      )}
      {extra}
    </section>
  );
}

function RecurringJobs({ jobs }: { jobs: HealthRecurringJob[] }) {
  if (jobs.length === 0) return null;
  // Late or failed first, then by id.
  const sorted = [...jobs].sort((a, b) => (a.state === b.state ? a.id.localeCompare(b.id) : a.state === "warn" ? -1 : 1));
  const late = jobs.filter((j) => j.state === "warn").length;
  return (
    <details className="rounded-lg border bg-card p-4" open={late > 0}>
      <summary className="cursor-pointer text-sm font-semibold">
        Recurring jobs ({jobs.length}{late > 0 ? `, ${late} late or failed` : ", all on time"})
      </summary>
      <ul className="mt-3 divide-y">
        {sorted.map((job) => (
          <li key={job.id} className="py-2 text-xs space-y-0.5">
            <div className="flex items-center justify-between gap-2">
              <span className="font-mono break-all">{job.id}</span>
              <span className={cn("inline-flex items-center gap-1 font-medium", STATE_TEXT[job.state])}>
                <StateIcon state={job.state} />
                {job.state === "ok" ? "On time" : "Late or failed"}
              </span>
            </div>
            <p className="text-muted-foreground">
              Last run {formatWhen(job.lastRunAtUtc)}{job.lastRunState ? ` (${job.lastRunState})` : ""} · next {formatWhen(job.nextRunAtUtc)}
            </p>
            {job.reason && <p className={STATE_TEXT[job.state]}>{job.reason}</p>}
          </li>
        ))}
      </ul>
    </details>
  );
}

function BuildLine() {
  const { data } = useGetLiveVersionQuery();
  if (!data?.commit) return <p className="text-xs text-muted-foreground">Build: unknown (no version file).</p>;
  return (
    <p className="text-xs text-muted-foreground">
      Build: commit <span className="font-mono">{data.commit.slice(0, 8)}</span>
      {data.build ? <> · build <span className="font-mono">{data.build}</span></> : null}
    </p>
  );
}

/** PB5: one screen that says whether production is healthy and what's failing, readable on a phone. */
export function PlatformHealthPage() {
  useDocumentMeta({ title: "Health — Platform Admin", canonical: "/platform/health" });
  const { data, error, isLoading, isError, isFetching, refetch } = useGetPlatformHealthQuery(undefined, {
    pollingInterval: HEALTH_POLL_MS,
    refetchOnFocus: true,
    refetchOnReconnect: true,
  });

  return (
    <div className="min-h-page bg-background">
      <header className="flex flex-wrap items-center gap-2 px-4 page-md:px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <HeartPulse className="h-5 w-5" aria-hidden="true" />
        <h1 className="font-semibold tracking-tight text-base">Health</h1>
        {data && (
          <span className="text-xs text-muted-foreground" aria-live="polite">
            Updated {formatClock(data.generatedAtUtc)}
          </span>
        )}
        <div className="ml-auto flex items-center gap-2">
          <Button variant="outline" size="sm" onClick={() => void refetch()} disabled={isFetching} className="h-8 text-xs">
            <RefreshCw className={cn("h-3.5 w-3.5", isFetching && "animate-spin")} aria-hidden="true" />
            Refresh
          </Button>
        </div>
      </header>

      <main className="max-w-5xl mx-auto px-4 py-4 space-y-4">
        <p className="text-xs text-muted-foreground">
          Production at a glance: green is fine, amber needs a look, red needs action now. Counts cover the last 24 hours
          unless a line says otherwise. The page refreshes every minute.
        </p>

        {isLoading && (
          <div className="grid grid-cols-1 page-md:grid-cols-2 page-lg:grid-cols-3 gap-3" aria-label="Loading health">
            {Array.from({ length: 6 }, (_, i) => <Skeleton key={i} className="h-40 rounded-lg" />)}
          </div>
        )}

        {isError && !data && (
          <div role="alert" className="rounded-lg border border-destructive/40 p-4 space-y-2">
            <p className="text-sm">{describeLoadError(error, "health summary").message}</p>
            <p className="text-xs text-muted-foreground">
              If this keeps failing, the API itself may be down: check the uptime alert issue on GitHub.
            </p>
            <Button variant="outline" size="sm" onClick={() => void refetch()} className="h-8 text-xs">Try again</Button>
          </div>
        )}

        {data && data.sections.length === 0 && <p className="text-sm text-muted-foreground">{HEALTH_EMPTY}</p>}

        {data && data.sections.length > 0 && (
          <>
            {isError && (
              <p role="status" className="text-xs text-warning-text">
                The last refresh failed; showing the answer from {formatClock(data.generatedAtUtc)}.
              </p>
            )}
            <div className="grid grid-cols-1 page-md:grid-cols-2 page-lg:grid-cols-3 gap-3">
              {data.sections.map((section) => (
                <Tile
                  key={section.key}
                  section={section}
                  extra={
                    section.key === "core" ? <BuildLine />
                    : section.key === "jobs" ? (
                      <div className="space-y-1 border-t pt-2">
                        <h3 className="text-xs font-semibold">Latest failures</h3>
                        <JobFailures failures={data.recentJobFailures} />
                      </div>
                    )
                    : undefined
                  }
                />
              ))}
            </div>
            <RecurringJobs jobs={data.recurringJobs} />
          </>
        )}

        <p className="text-xs text-muted-foreground">
          Error rates, latency and logs are in Grafana, which has its own login and opens only on a computer with the
          cluster port-forward running.{" "}
          <a href={GRAFANA_URL} target="_blank" rel="noreferrer" className="inline-flex items-center gap-1 underline underline-offset-4">
            Open Grafana <ExternalLink className="h-3 w-3" aria-hidden="true" />
          </a>
        </p>
      </main>
    </div>
  );
}
