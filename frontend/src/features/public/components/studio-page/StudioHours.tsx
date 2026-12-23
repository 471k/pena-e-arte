import { ChevronDown } from "lucide-react";
import { cn } from "@/shared/utils/cn";
import type { StudioOpenStatus } from "../../studioOpenStatus";
import type { StudioHoursView } from "./studioHoursView";

// Monday first, although DayOfWeek counts from Sunday = 0.
const DISPLAY_DAYS: ReadonlyArray<{ day: number; label: string }> = [
  { day: 1, label: "Monday" }, { day: 2, label: "Tuesday" }, { day: 3, label: "Wednesday" }, { day: 4, label: "Thursday" },
  { day: 5, label: "Friday" }, { day: 6, label: "Saturday" }, { day: 0, label: "Sunday" },
];

function Status({ status }: { status: StudioOpenStatus }) {
  return (
    <span className={cn("inline-flex min-w-0 items-center gap-2 [overflow-wrap:anywhere]", status.open && "text-success-text")}>
      {status.open && <span aria-hidden="true" className="h-2 w-2 shrink-0 rounded-full bg-success-text" />}
      {status.text}
    </span>
  );
}

/** The hours in the side card, from page-lg up. */
export function StudioHoursPanel({ view }: { view: StudioHoursView }) {
  return (
    <section aria-labelledby="hours-heading">
      <div className="flex flex-wrap items-center justify-between gap-x-3">
        <h2 id="hours-heading" className="font-semibold">Hours</h2>
        {view.status && <p><Status status={view.status} /></p>}
      </div>
      <WeekAndClosures view={view} />
    </section>
  );
}

/** The same below page-lg, folded: the closed row already answers "are they open?". Only a closure: nothing to fold. */
export function StudioHoursDetails({ view }: { view: StudioHoursView }) {
  if (view.week === null) {
    return (
      <section aria-labelledby="hours-heading-phone" className="py-3">
        <h2 id="hours-heading-phone" className="font-semibold">Hours</h2>
        <WeekAndClosures view={view} />
      </section>
    );
  }
  return (
    <details className="group">
      <summary
        className="flex min-h-12 cursor-pointer list-none items-center gap-3 rounded-sm py-2
                   focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring [&::-webkit-details-marker]:hidden"
      >
        {view.status && <span className="min-w-0 flex-1"><Status status={view.status} /></span>}
        <span className={cn("inline-flex shrink-0 items-center gap-2 text-muted-foreground", !view.status && "flex-1 justify-between")}>
          Hours
          <ChevronDown className="h-[18px] w-[18px] shrink-0 transition-transform group-open:rotate-180" aria-hidden="true" />
        </span>
      </summary>
      <div className="pb-4"><WeekAndClosures view={view} /></div>
    </details>
  );
}

function WeekAndClosures({ view }: { view: StudioHoursView }) {
  const openByDay = new Map((view.week ?? []).filter((h) => h.isOpen).map((h) => [h.dayOfWeek, h]));

  return (
    <>
      {view.week && (
        <ul className="mt-2 space-y-1 text-muted-foreground">
          {DISPLAY_DAYS.map(({ day, label }) => {
            const row = openByDay.get(day);
            const isToday = day === view.weekday;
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
      )}
      {view.closures.map((line) => <p key={line} className="mt-2 font-medium">{line}</p>)}
    </>
  );
}
