import type { ReactNode } from "react";
import { Link } from "react-router-dom";
import { RotateCw } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { cn } from "@/shared/utils/cn";
import { formatCurrency } from "@/shared/utils/formatCurrency";
import { addWallDays, formatWallDate, type WallDate } from "@/shared/utils/studioDay";
import { useGetRevenueSummaryForPeriodQuery } from "@/features/reports/reportsApi";
import type { AppointmentResponse } from "@/features/appointments/appointment.types";
import { OwnerExceptionKind, type OwnerExceptionsResponse } from "../dashboard.types";
import { weekDays } from "../dayTimeline";

/**
 * The owner home's four numbers (OWNER-DASHBOARD D1, 2.2). Each is read from the same source as the page it links to,
 * so the two can't disagree: Reports' revenue summary (the studio's today), Needs you's own groups, This week's count.
 * Each tile loads and fails on its own; a number that couldn't be read is never shown as 0.
 */

type TileState =
  | { status: "loading" }
  | { status: "error"; retry: () => void }
  | { status: "ready"; value: string; line: string | null };

const TILE = "flex min-h-[7.5rem] flex-col rounded-lg border bg-card p-4 text-card-foreground";

function Tile({ label, href, state, testId }: { label: string; href: string; state: TileState; testId: string }) {
  if (state.status === "loading") {
    return (
      <div className={TILE} data-testid={testId} data-state="loading" aria-busy="true">
        <span className="text-sm text-muted-foreground">{label}</span>
        <Skeleton className="mt-2 h-9 w-24" />
        <Skeleton className="mt-2 h-4 w-20" />
      </div>
    );
  }
  if (state.status === "error") {
    return (
      <div className={TILE} data-testid={testId} data-state="error">
        <span className="text-sm text-muted-foreground">{label}</span>
        <p className="mt-2 text-sm text-destructive-text" role="alert">Couldn't load</p>
        <Button wrapLabel
          type="button" variant="outline" size="sm" className="mt-auto min-h-10 self-start gap-1.5"
          onClick={state.retry}
        >
          <RotateCw aria-hidden="true" className="size-3.5" />
          {/* The visible words start the name (WCAG 2.5.3); the rest says which tile. */}
          Try again<span className="sr-only">{`: ${label.toLowerCase()}`}</span>
        </Button>
      </div>
    );
  }
  const body: ReactNode = (
    <>
      <span className="text-sm text-muted-foreground">{label}</span>
      <span className="mt-1 text-3xl font-semibold tabular-nums [overflow-wrap:anywhere]" data-testid={`${testId}-value`}>
        {state.value}
      </span>
      {state.line && <span className="mt-1 text-sm text-muted-foreground">{state.line}</span>}
    </>
  );
  const className = cn(
    TILE,
    "transition-colors hover:border-foreground/40 focus-visible:outline-none focus-visible:ring-2 focus-visible:ring-ring",
  );
  // An in-page target (Needs you) is a plain anchor; a page is a router link.
  return href.startsWith("#")
    ? <a href={href} className={className} data-testid={testId} data-state="ready">{body}</a>
    : <Link to={href} className={className} data-testid={testId} data-state="ready">{body}</Link>;
}

function plural(n: number, one: string, many: string): string {
  return `${n} ${n === 1 ? one : many}`;
}

export interface NumbersRowProps {
  /** The studio's today and its bounds; null until the studio's zone is known. */
  range: { today: WallDate; todayStart: Date; tomorrow: Date; timeZone: string } | null;
  zoneFailed: boolean;
  exceptions: {
    data: OwnerExceptionsResponse | undefined;
    isLoading: boolean;
    isError: boolean;
    refetch: () => void;
  };
  week: {
    appointments: AppointmentResponse[] | undefined;
    isLoading: boolean;
    isError: boolean;
    refetch: () => void;
  };
}

export function NumbersRow({ range, zoneFailed, exceptions, week }: NumbersRowProps) {
  // The studio's day in UTC; the server's period is inclusive at both ends, so it ends one millisecond before tomorrow.
  const revenue = useGetRevenueSummaryForPeriodQuery(
    {
      from: range?.todayStart.toISOString() ?? "",
      to:   range ? new Date(range.tomorrow.getTime() - 1).toISOString() : "",
    },
    { skip: range === null, refetchOnMountOrArgChange: true },
  );

  const revenueState: TileState =
    zoneFailed
      // Without the studio's zone there is no day to ask about: retry the zone (the week's retry does that then).
      ? { status: "error", retry: week.refetch }
      : revenue.isError || (revenue.data && typeof revenue.data.periodTotal !== "number")
      ? { status: "error", retry: () => void revenue.refetch() }
      : !revenue.data || range === null
        ? { status: "loading" }
        : {
            status: "ready",
            value: formatCurrency(revenue.data.periodTotal ?? 0, revenue.data.currency),
            line: (revenue.data.periodPaymentCount ?? 0) > 0
              ? plural(revenue.data.periodPaymentCount ?? 0, "payment", "payments")
              : "No payments yet",
          };

  // A response without a groups list is a failed read (as Needs you treats it), never zeros.
  const groups = exceptions.data && Array.isArray(exceptions.data.groups) ? exceptions.data.groups : null;
  const groupTotal = (kind: OwnerExceptionKind): number => groups?.find((g) => g.kind === kind)?.total ?? 0;
  const exceptionsFailed = exceptions.isError || (exceptions.data !== undefined && groups === null);
  const windowDays = exceptions.data?.windowDays ?? 7;

  const depositsState: TileState = exceptionsFailed
    ? { status: "error", retry: exceptions.refetch }
    : exceptions.isLoading || groups === null
      ? { status: "loading" }
      : { status: "ready", value: String(groupTotal(OwnerExceptionKind.UnpaidDeposit)), line: `Next ${windowDays} days` };

  const requests = groupTotal(OwnerExceptionKind.Unassigned) + groupTotal(OwnerExceptionKind.AwaitingConfirmation);
  const requestsState: TileState = exceptionsFailed
    ? { status: "error", retry: exceptions.refetch }
    : exceptions.isLoading || groups === null
      ? { status: "loading" }
      : { status: "ready", value: String(requests), line: requests === 0 ? "New requests show here" : null };

  // This week's own rule (weekDays): booked and requested, never cancelled or no-shows.
  const days = week.appointments && range ? weekDays(week.appointments, range.today, range.timeZone) : null;
  const bookedState: TileState = zoneFailed || week.isError
    ? { status: "error", retry: week.refetch }
    : week.isLoading || days === null || range === null
      ? { status: "loading" }
      : {
          status: "ready",
          value: String(days.reduce((n, d) => n + d.booked + d.requested, 0)),
          line: `${formatWallDate(range.today, { weekday: "short", day: "numeric" })} – ${
            formatWallDate(addWallDays(range.today, 6), { weekday: "short", day: "numeric" })}`,
        };

  return (
    // A container query, not a viewport one: its rem follows the page's text size, so at 200% text the tiles stay one
    // or two to a row until each has room for its words (a media query's rem is always 16px).
    <section aria-label="Today's numbers" data-testid="numbers-row" className="@container">
      <ul className="grid grid-cols-1 gap-3 @min-[22rem]:grid-cols-2 @min-[44rem]:grid-cols-4">
        <li className="grid"><Tile label="Revenue today" href="/reports" state={revenueState} testId="tile-revenue" /></li>
        <li className="grid"><Tile label="Deposits due" href="/schedule" state={depositsState} testId="tile-deposits" /></li>
        <li className="grid"><Tile label="Requests waiting" href="#needs-you" state={requestsState} testId="tile-requests" /></li>
        <li className="grid"><Tile label="Booked this week" href="/schedule" state={bookedState} testId="tile-week" /></li>
      </ul>
    </section>
  );
}
