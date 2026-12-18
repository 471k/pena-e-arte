import { useId } from "react";
import { Link } from "react-router-dom";
import { cn } from "@/shared/utils/cn";
import { formatStudioTime, type StudioZone } from "@/shared/utils/formatInStudioTimezone";
import type { WallDate } from "@/shared/utils/studioDay";
import type { AppointmentResponse } from "@/features/appointments/appointment.types";
import type { ArtistResponse } from "@/features/artists/artistsApi";
import { StatusShapeKey, StatusWord } from "@/features/appointments/components/AppointmentStatusBlock";
import { statusNameClass, statusShapeClass, statusTextClass } from "@/features/appointments/components/statusShape";
import { CartridgeNeedle } from "@/features/appointments/components/CartridgeNeedle";
import {
  appointmentSpan, buildLanes, isInProgress, minutesIntoDay, needleFraction, timelineHours,
  type Lane, type TimelineItem,
} from "../dayTimeline";

/**
 * "Today by artist" (REDESIGN-INK P3): one lane per artist, blocks by start and length, the five status shapes (D13)
 * and a needle at now. From 800px a 1000px-wide timeline in a sideways-scrolling box; below 800px (a phone, or 400 %
 * zoom) a list per artist instead, so nothing needs two-way scrolling (WCAG 1.4.10). Hours per D12.
 */

/** The width of the lane names, and the left edge of the hour scale. */
const LABEL_COLUMN = "8rem";
/** One row of a lane, and a block inside it (rem, so the blocks grow with the text size). */
const ROW_REM = 5.25;
const BLOCK_REM = 4.5;
const LANE_PAD_REM = 0.375;

interface DayTimelineProps {
  appointments: AppointmentResponse[];
  artists:      ArtistResponse[];
  /** The studio's today. */
  day:          WallDate;
  timeZone:     string;
  now:          Date;
}

function clientOf(appt: AppointmentResponse): string {
  return appt.clientName?.trim() || "Client";
}

/** What the booking is: the service, or the start of the brief when there's no service. */
function detailOf(appt: AppointmentResponse): string | null {
  const service = appt.serviceName?.trim();
  if (service) return service;
  const brief = appt.tattooDescription?.trim();
  if (!brief) return null;
  return brief.length > 60 ? `${brief.slice(0, 59).trimEnd()}…` : brief;
}

function time(iso: string | Date, zone: StudioZone): string {
  return formatStudioTime(iso, { hour: "2-digit", minute: "2-digit" }, zone);
}

/** A comma only a screen reader hears, at the end of a line that has another after it. */
const COMMA = <span className="sr-only">,</span>;

/**
 * The block's text. Its accessible name is its content: "Ana L., Blackwork sleeve, Confirmed", so what is seen is
 * always inside what is heard (WCAG 2.5.3). Each line is a flex item, which the browser treats as a block and
 * separates with a space; the commas sit inside the line before, and the `{" "}` between lines gives the same space
 * where there is no layout (jsdom).
 */
function BlockText({ appt, inProgress }: { appt: AppointmentResponse; inProgress: boolean }) {
  const detail = detailOf(appt);
  const text = statusTextClass(appt.status);
  return (
    <>
      <span className={cn("truncate font-semibold", text, statusNameClass(appt.status))}>{clientOf(appt)}{COMMA}</span>
      {" "}
      {detail && (
        <>
          <span className={cn("truncate", text)}>{detail}{COMMA}</span>
          {" "}
        </>
      )}
      <span className={cn("truncate", text)}>
        <StatusWord status={appt.status} />{inProgress && COMMA}
      </span>
      {inProgress && (
        <>
          {" "}
          {/* On the block's own colours (a confirmed block is a solid fill): bold, 15.87:1 like the rest of it. */}
          <span className="font-semibold underline underline-offset-2" data-testid="in-progress">In progress</span>
        </>
      )}
    </>
  );
}

const BLOCK = "relative flex flex-col overflow-hidden rounded-sm px-3 py-1.5 text-[13px] leading-tight";

function TimelineBlock({ item, hours, nowMinute, zone }: {
  item: TimelineItem; hours: { startHour: number; endHour: number }; nowMinute: number | null; zone: StudioZone;
}) {
  const timeId = useId();
  const from = hours.startHour * 60;
  const length = (hours.endHour - hours.startHour) * 60;
  const left = ((item.start - from) / length) * 100;
  const width = ((item.end - item.start) / length) * 100;
  // A confirmed session that has started shows the time gone by as a dotwork strip along its bottom, up to now.
  const started = nowMinute !== null && item.appt.status === "Confirmed" && nowMinute > item.start;
  const gone = started ? Math.min(1, (nowMinute - item.start) / (item.end - item.start)) : 0;
  return (
    <li
      className="absolute px-px"
      style={{ left: `${left}%`, width: `${width}%`, top: `${LANE_PAD_REM + item.row * ROW_REM}rem`, height: `${BLOCK_REM}rem` }}
      data-testid="timeline-block"
      data-status={item.appt.status}
    >
      <Link
        to={`/appointments/${item.appt.id}`}
        aria-describedby={timeId}
        className={cn(BLOCK, "h-full min-w-6", started && "pb-4", statusShapeClass(item.appt.status))}
      >
        <BlockText appt={item.appt} inProgress={false} />
        {started && (
          <span
            aria-hidden="true"
            className="status-dotwork absolute bottom-0 left-0 h-3.5"
            style={{ width: `${gone * 100}%` }}
            data-testid="progress-strip"
          />
        )}
      </Link>
      <span id={timeId} hidden>{`${time(item.appt.date, zone)} to ${time(item.appt.endDate, zone)}`}</span>
    </li>
  );
}

function hourLabel(hour: number): string {
  return `${String(hour).padStart(2, "0")}:00`;
}

function Timeline({ lanes, hours, needle, nowLabel, nowMinute, zone }: {
  lanes: Lane[]; hours: { startHour: number; endHour: number }; needle: number | null; nowLabel: string;
  nowMinute: number | null; zone: StudioZone;
}) {
  const span = hours.endHour - hours.startHour;
  const at = (hour: number): string => `${((hour - hours.startHour) / span) * 100}%`;
  const labels: number[] = [];
  for (let h = hours.startHour; h <= hours.endHour; h += 2) labels.push(h);
  const rules: number[] = [];
  for (let h = hours.startHour + 1; h < hours.endHour; h += 1) rules.push(h);

  return (
    // Scrolls sideways inside itself between 800 and about 1200px; focusable so a keyboard can scroll it (axe
    // scrollable-region-focusable), and named so the stop is announced.
    <div className="overflow-x-auto pb-2" tabIndex={0} role="region" aria-label="Today by artist, timeline" data-testid="day-timeline">
      <div className="relative min-w-[1000px]">
        <div className="grid" style={{ gridTemplateColumns: `${LABEL_COLUMN} minmax(0,1fr)` }}>
          <div />
          {/* The hour scale; the needle's cartridge and time stand on it. */}
          <div className="relative h-20" aria-hidden="true">
            {labels.map((h, i) => (
              <span
                key={h}
                className={cn(
                  "absolute bottom-2 text-sm tabular-nums text-muted-foreground",
                  i === labels.length - 1 && h === hours.endHour ? "-translate-x-full" : "-translate-x-1/2",
                )}
                style={{ left: at(h) }}
              >
                {hourLabel(h)}
              </span>
            ))}
          </div>
        </div>

        {/* The list paints above the needle (REDESIGN-INK-RELAND R5): the now-line runs behind the blocks and shows
            between them; the lane rows have no ground, so it still crosses empty time. The needle's cartridge and time
            sit above the lanes, where nothing covers them. */}
        <ul className="relative z-[1] border-y border-rule">
          {lanes.map((lane) => (
            <li
              key={lane.key}
              className="grid border-b border-rule last:border-b-0"
              style={{ gridTemplateColumns: `${LABEL_COLUMN} minmax(0,1fr)` }}
              data-testid="timeline-lane"
            >
              <h3 className={cn("self-center pr-3 text-sm font-medium [overflow-wrap:anywhere]", lane.unassigned && "text-link")}>
                {lane.name}
              </h3>
              <div className="relative border-l border-rule" style={{ height: `${lane.rows * ROW_REM + LANE_PAD_REM}rem` }}>
                {rules.map((h) => (
                  <span key={h} aria-hidden="true" className="absolute inset-y-0 border-l border-rule" style={{ left: at(h) }} />
                ))}
                <ul aria-label={`${lane.name}: appointments`}>
                  {lane.items.map((item) => (
                    <TimelineBlock key={item.appt.id} item={item} hours={hours} nowMinute={nowMinute} zone={zone} />
                  ))}
                </ul>
              </div>
            </li>
          ))}
        </ul>

        {needle !== null && (
          <div
            className="pointer-events-none absolute top-0 bottom-0 transition-[left] duration-700 motion-reduce:transition-none"
            style={{ left: `calc(${LABEL_COLUMN} + (100% - ${LABEL_COLUMN}) * ${needle})` }}
            data-testid="timeline-needle"
          >
            <span aria-hidden="true" className="absolute top-[4.5rem] bottom-0 -ml-px w-0.5 bg-primary forced-colors:bg-[CanvasText]" />
            <CartridgeNeedle className="absolute top-3 h-[3.75rem] w-auto -translate-x-1/2" />
            <span className="absolute top-3 left-4 text-lg font-semibold tabular-nums">
              <span className="sr-only">Now </span>{nowLabel}
            </span>
          </div>
        )}
      </div>
    </div>
  );
}

/** Below 800px: the time now, then each artist's day as rows (span on the left, the shaped block on the right). */
function DayList({ lanes, needle, nowLabel, nowMinute, zone }: {
  lanes: Lane[]; needle: number | null; nowLabel: string; nowMinute: number | null; zone: StudioZone;
}) {
  return (
    <div className="space-y-6" data-testid="day-list">
      {needle !== null && (
        <div className="flex items-center gap-3" data-testid="day-list-now">
          <span className="text-xl font-semibold tabular-nums"><span className="sr-only">Now </span>{nowLabel}</span>
          <span aria-hidden="true" className="h-0.5 flex-1 bg-primary forced-colors:bg-[CanvasText]" />
        </div>
      )}
      {lanes.map((lane) => (
        <section key={lane.key} aria-labelledby={`day-list-${lane.key}`}>
          <h3 id={`day-list-${lane.key}`} className={cn("mb-2 text-base font-semibold [overflow-wrap:anywhere]", lane.unassigned && "text-link")}>
            {lane.name}
          </h3>
          <ul className="space-y-2">
            {lane.items.map((item) => {
              const now = nowMinute !== null && isInProgress(item, nowMinute);
              return (
                <li key={item.appt.id} className="grid grid-cols-[minmax(3.25rem,auto)_minmax(0,1fr)] items-start gap-3">
                  <span className="pt-1.5 text-sm tabular-nums text-muted-foreground">
                    <span className="block">{time(item.appt.date, zone)}</span>
                    <span className="sr-only"> to </span>
                    <span className="block">{time(item.appt.endDate, zone)}</span>
                  </span>
                  <Link
                    to={`/appointments/${item.appt.id}`}
                    className={cn(BLOCK, "min-h-14 text-sm", statusShapeClass(item.appt.status))}
                    data-testid="day-list-block"
                  >
                    <BlockText appt={item.appt} inProgress={now} />
                  </Link>
                </li>
              );
            })}
          </ul>
        </section>
      ))}
    </div>
  );
}

export function DayTimeline({ appointments, artists, day, timeZone, now }: DayTimelineProps) {
  const zone: StudioZone = { status: "ready", timeZone };
  const lanes = buildLanes(appointments, artists, day, timeZone);
  const hours = timelineHours(appointments.map((a) => appointmentSpan(a, day, timeZone)));
  const needle = needleFraction(now, day, timeZone, hours);
  const nowMinute = needle === null ? null : minutesIntoDay(now, day, timeZone);
  const nowLabel = time(now, zone);
  return (
    <div className="space-y-4">
      <div className="hidden page-md:block">
        <Timeline lanes={lanes} hours={hours} needle={needle} nowLabel={nowLabel} nowMinute={nowMinute} zone={zone} />
      </div>
      <div className="page-md:hidden">
        <DayList lanes={lanes} needle={needle} nowLabel={nowLabel} nowMinute={nowMinute} zone={zone} />
      </div>
      <StatusShapeKey />
    </div>
  );
}
