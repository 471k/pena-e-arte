import { ChevronDown, Clock } from "lucide-react";
import { cn } from "@/shared/utils/cn";
import type { PublicStudioHoursResponse } from "../../publicApi";
import {
  closureLines, studioNow, studioOpenStatus, visitorOnAnotherClock, type StudioClosureDates,
} from "../../studioOpenStatus";
import { useMinuteNow } from "./useMinuteNow";

// Monday first, although DayOfWeek counts from Sunday = 0.
const DISPLAY_DAYS: ReadonlyArray<{ day: number; label: string }> = [
  { day: 1, label: "Monday" }, { day: 2, label: "Tuesday" }, { day: 3, label: "Wednesday" }, { day: 4, label: "Thursday" },
  { day: 5, label: "Friday" }, { day: 6, label: "Saturday" }, { day: 0, label: "Sunday" },
];

export interface StudioHoursProps {
  hours:    PublicStudioHoursResponse[];
  closures: StudioClosureDates[];
  timeZone: string | null | undefined;
}

/** The side panel's hours, from page-lg up. A studio with no open day at all shows nothing: it hasn't set its hours. */
export function StudioHoursPanel({ className, ...props }: StudioHoursProps & { className?: string }) {
  const now = useMinuteNow();
  if (!props.hours.some((h) => h.isOpen)) return null;
  const status = studioOpenStatus(props.hours, props.closures, props.timeZone, now);

  return (
    <section aria-labelledby="hours-heading" className={cn("space-y-2", className)}>
      <h2 id="hours-heading" className="text-sm font-semibold">Hours</h2>
      {status && <p className="text-sm font-medium">{status.text}</p>}
      <WeekHours {...props} now={now} />
    </section>
  );
}

/** The same hours below page-lg, folded: the closed row already answers "are they open?". */
export function StudioHoursDetails({ className, ...props }: StudioHoursProps & { className?: string }) {
  const now = useMinuteNow();
  if (!props.hours.some((h) => h.isOpen)) return null;
  const status = studioOpenStatus(props.hours, props.closures, props.timeZone, now);

  return (
    <details className={cn("group rounded-lg border", className)}>
      <summary
        className="flex min-h-11 cursor-pointer list-none items-center gap-2 rounded-lg px-3 py-2 text-sm font-medium
                   focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring
                   [&::-webkit-details-marker]:hidden"
      >
        <Clock className="h-4 w-4 shrink-0 text-muted-foreground" aria-hidden="true" />
        <span className="min-w-0 flex-1 [overflow-wrap:anywhere]">{status?.text ?? "Hours"}</span>
        <ChevronDown className="h-4 w-4 shrink-0 text-muted-foreground transition-transform group-open:rotate-180" aria-hidden="true" />
      </summary>
      <div className="space-y-2 px-3 pb-3">
        <WeekHours {...props} now={now} />
      </div>
    </details>
  );
}

function WeekHours({ hours, closures, timeZone, now }: StudioHoursProps & { now: Date }) {
  const today = studioNow(now, timeZone);
  const weekday = today === null ? null : new Date(Date.UTC(today.year, today.month - 1, today.day)).getUTCDay();
  const openByDay = new Map(hours.filter((h) => h.isOpen).map((h) => [h.dayOfWeek, h]));
  // Without a zone there is no "today", so which closures are near can't be told: the days themselves still show.
  const lines = today === null ? [] : closureLines(closures, today);

  return (
    <>
      <ul className="space-y-1 text-sm text-muted-foreground">
        {DISPLAY_DAYS.map(({ day, label }) => {
          const row = openByDay.get(day);
          const isToday = day === weekday;
          return (
            <li
              key={day}
              aria-current={isToday ? "date" : undefined}
              className={cn("flex flex-wrap justify-between gap-x-3", isToday && "font-semibold text-foreground")}
            >
              <span>{label}</span>
              <span className="tabular-nums">{row ? `${row.startTime.slice(0, 5)}–${row.endTime.slice(0, 5)}` : "Closed"}</span>
            </li>
          );
        })}
      </ul>
      {lines.map((line) => <p key={line} className="text-sm font-medium">{line}</p>)}
      {visitorOnAnotherClock(now, timeZone) && (
        <p className="text-xs text-muted-foreground">Times are the studio’s local time.</p>
      )}
    </>
  );
}
