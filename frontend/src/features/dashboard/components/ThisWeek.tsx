import { useId } from "react";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { cn } from "@/shared/utils/cn";
import { formatWallDate, sameWallDate, type WallDate } from "@/shared/utils/studioDay";
import type { AppointmentResponse } from "@/features/appointments/appointment.types";
import { weekDays, weekUsesBars, WEEK_DOTS_MAX, type WeekDay } from "../dayTimeline";

/**
 * "This week" (REDESIGN-INK P3): the studio's next seven days, one dot per appointment: filled for Confirmed and
 * Completed (--color-foreground, 15.87:1 on the canvas), a dashed ring for a request (--color-link, 7.36 / 9.82).
 * Cancelled and No show aren't counted. A week with any day over 12 is drawn as bars with the number instead. Today's
 * column is underlined in the primary colour (5.49 / 3.48). Each day is also said in words for a screen reader, and the
 * drawing is hidden from it. Under it, the unpaid-deposits number the old third stat card showed (same source, the
 * server's count from /dashboard/exceptions).
 */

interface ThisWeekProps {
  appointments:       AppointmentResponse[] | undefined;
  today:              WallDate | null;
  timeZone:           string | null;
  isLoading:          boolean;
  isError:            boolean;
  depositsDue:        number;
  depositWindowDays:  number;
  depositsLoading:    boolean;
}

function plural(n: number, one: string, many: string): string {
  return `${n} ${n === 1 ? one : many}`;
}

function DayColumn({ day, isToday, bars, max }: { day: WeekDay; isToday: boolean; bars: boolean; max: number }) {
  const total = day.booked + day.requested;
  const long = formatWallDate(day.date, { weekday: "long", day: "numeric", month: "long" });
  return (
    <li className="flex min-w-0 flex-col items-center" data-testid="week-day" data-today={isToday}>
      <span className="sr-only">
        {`${long}: ${plural(total, "appointment", "appointments")}, ${day.requested} waiting`}
      </span>
      <div aria-hidden="true" className="flex w-full flex-1 flex-col items-center justify-end gap-1.5 pb-2">
        <span className="text-base font-semibold tabular-nums">{total}</span>
        {bars ? (
          total > 0 && (
            <span
              className="w-3/5 max-w-6 rounded-t-sm bg-foreground forced-colors:bg-[CanvasText]"
              style={{ height: `${(total / max) * 12}rem` }}
              data-testid="week-bar"
            />
          )
        ) : (
          <>
            {Array.from({ length: day.requested }, (_, i) => (
              <span key={`r${i}`} className="size-3.5 shrink-0 rounded-full border-2 border-dashed border-link" data-testid="week-ring" />
            ))}
            {Array.from({ length: day.booked }, (_, i) => (
              <span key={`b${i}`} className="size-3.5 shrink-0 rounded-full bg-foreground forced-colors:bg-[CanvasText]" data-testid="week-dot" />
            ))}
          </>
        )}
      </div>
      <span aria-hidden="true" className={cn("h-[3px] w-full", isToday ? "bg-primary forced-colors:bg-[Highlight]" : "bg-rule")} />
      <span aria-hidden="true" className={cn("pt-2 text-sm", isToday ? "font-semibold" : "text-muted-foreground")}>
        {formatWallDate(day.date, { weekday: "short" })}
      </span>
    </li>
  );
}

export function ThisWeek({
  appointments, today, timeZone, isLoading, isError, depositsDue, depositWindowDays, depositsLoading,
}: ThisWeekProps) {
  const headingId = useId();
  const days = appointments && today && timeZone ? weekDays(appointments, today, timeZone) : null;
  const bars = days ? weekUsesBars(days) : false;
  const total = days ? days.reduce((n, d) => n + d.booked + d.requested, 0) : 0;
  const max = days ? Math.max(1, ...days.map((d) => d.booked + d.requested)) : 1;

  return (
    <section aria-labelledby={headingId} className="min-w-0" data-testid="this-week">
      <h2 id={headingId} className="text-2xl font-semibold tracking-tight">This week</h2>
      {isLoading && (
        <div className="mt-4 space-y-2" aria-label="Loading this week" data-testid="week-loading">
          <Skeleton className="h-4 w-1/2" />
          <Skeleton className="h-40 w-full" />
        </div>
      )}
      {!isLoading && isError && (
        // Never a row of zeros for a week that couldn't be read.
        <p className="mt-2 text-sm text-destructive-text" role="alert">This week couldn't be loaded.</p>
      )}
      {!isLoading && !isError && days && today && (
        <>
          <p className="mt-1 text-muted-foreground" data-testid="week-total">
            {bars ? `${plural(total, "appointment", "appointments")}.` : `${plural(total, "appointment", "appointments")}. One dot each.`}
          </p>
          <ol className="mt-6 grid min-h-40 grid-cols-7 gap-1" aria-label="Appointments per day">
            {days.map((d) => (
              <DayColumn key={`${d.date.month}-${d.date.day}`} day={d} isToday={sameWallDate(d.date, today)} bars={bars} max={max} />
            ))}
          </ol>
          {bars && <p className="mt-2 text-xs text-muted-foreground">{`Busy week: more than ${WEEK_DOTS_MAX} on one day, so it's shown as bars.`}</p>}
        </>
      )}
      <div className="mt-8 flex items-baseline justify-between gap-4 border-t border-rule pt-4" data-testid="stat-deposits">
        <span>{`Unpaid deposits, next ${depositWindowDays} days`}</span>
        {depositsLoading
          ? <Skeleton className="h-8 w-10" />
          : <span className="text-3xl font-semibold tabular-nums">{depositsDue}</span>}
      </div>
    </section>
  );
}
