import {
  addWallDays, formatWallDate, sameWallDate, studioWallClock, type WallDate,
} from "@/shared/utils/studioDay";
import type { PublicStudioHoursResponse } from "./publicApi";

/**
 * Whether a studio is open, in words, on the studio's own clock (STUDIO-PAGE, 22 Dec 2026). Pure: the caller passes
 * `now`, so a test pins it. Everything is compared as wall-clock dates and minutes in the studio's zone, never as
 * instants, so a day on which the clocks change needs no special case.
 */

/** Whole days on the studio's calendar, first and last included ("2026-12-24"), as the public API sends them. */
export interface StudioClosureDates { startDate: string; endDate: string }

export interface StudioOpenStatus {
  open: boolean;
  /** "Open now · closes 18:00", "Closed today · opens Mon 09:00", "Closed now". */
  text: string;
}

// How far ahead "opens …" looks. A studio with nothing in that time gets no "opens" at all.
const LOOK_AHEAD_DAYS = 14;
// Up to this many days ahead a weekday alone names one day; from the seventh on it would also name today.
const WEEKDAY_ALONE_DAYS = 6;
const CLOSURE_LINE_DAYS = 30;

const EN_DASH = "–";

/** The studio's row for `date`, or null when it doesn't open that weekday (no row, or a row marked closed). */
export function openRow(hours: PublicStudioHoursResponse[], date: WallDate): PublicStudioHoursResponse | null {
  const weekday = new Date(Date.UTC(date.year, date.month - 1, date.day)).getUTCDay(); // 0 = Sunday, as DayOfWeek
  return hours.find((h) => h.dayOfWeek === weekday && h.isOpen) ?? null;
}

/** The studio's date and time now, or null when its zone is missing or unknown to this browser. */
export function studioNow(now: Date, timeZone: string | null | undefined): (WallDate & { hour: number; minute: number }) | null {
  if (!timeZone) return null;
  try {
    return studioWallClock(now, timeZone);
  } catch {
    return null; // RangeError: not a zone name this browser knows
  }
}

function toWallDate(iso: string): WallDate {
  const [year, month, day] = iso.slice(0, 10).split("-").map(Number);
  return { year, month, day };
}

function isoOf(date: WallDate): string {
  return `${date.year}-${String(date.month).padStart(2, "0")}-${String(date.day).padStart(2, "0")}`;
}

function minutesOf(time: string): number {
  const [hour, minute] = time.split(":").map(Number);
  return hour * 60 + minute;
}

function isClosed(closures: StudioClosureDates[], date: WallDate): boolean {
  const day = isoOf(date);
  return closures.some((c) => c.startDate.slice(0, 10) <= day && day <= c.endDate.slice(0, 10));
}

export function studioOpenStatus(
  hours: PublicStudioHoursResponse[],
  closures: StudioClosureDates[],
  timeZone: string | null | undefined,
  now: Date,
): StudioOpenStatus | null {
  const clock = studioNow(now, timeZone);
  if (clock === null) return null;

  const minutes = clock.hour * 60 + clock.minute;
  const closedToday = isClosed(closures, clock);
  const today = closedToday ? null : openRow(hours, clock);
  if (today && minutes >= minutesOf(today.startTime) && minutes < minutesOf(today.endTime)) {
    return { open: true, text: `Open now · closes ${today.endTime.slice(0, 5)}` };
  }

  const next = nextOpening(hours, closures, clock, minutes);
  const lead = closedToday ? "Closed today" : "Closed now";
  return { open: false, text: next === null ? lead : `${lead} · opens ${next}` };
}

/** "09:00" later today, "Tue 09:00" within six days, "Mon 4 Jan, 09:00" beyond; null when nothing opens in 14 days. */
function nextOpening(
  hours: PublicStudioHoursResponse[], closures: StudioClosureDates[], today: WallDate, minutes: number,
): string | null {
  for (let ahead = 0; ahead <= LOOK_AHEAD_DAYS; ahead++) {
    const date = addWallDays(today, ahead);
    const row = isClosed(closures, date) ? null : openRow(hours, date);
    if (row === null || (ahead === 0 && minutes >= minutesOf(row.startTime))) continue;
    const time = row.startTime.slice(0, 5);
    if (ahead === 0) return time;
    // Built from two parts: en-GB puts a comma after the weekday ("Mon, 4 Jan") in some browsers and not in others.
    const weekday = formatWallDate(date, { weekday: "short" });
    return ahead <= WEEKDAY_ALONE_DAYS
      ? `${weekday} ${time}`
      : `${weekday} ${formatWallDate(date, { day: "numeric", month: "short" })}, ${time}`;
  }
  return null;
}

/** One line per closure that is running or starts within 30 days: "Closed 24 Dec", "Closed 24–26 Dec". */
export function closureLines(closures: StudioClosureDates[], today: WallDate): string[] {
  const from = isoOf(today);
  const until = isoOf(addWallDays(today, CLOSURE_LINE_DAYS));
  return closures
    .filter((c) => c.endDate.slice(0, 10) >= from && c.startDate.slice(0, 10) <= until)
    .map((c) => `Closed ${formatClosure(toWallDate(c.startDate), toWallDate(c.endDate))}`);
}

function formatClosure(start: WallDate, end: WallDate): string {
  const dayMonth = (date: WallDate): string => formatWallDate(date, { day: "numeric", month: "short" });
  if (sameWallDate(start, end)) return dayMonth(end);
  return start.month === end.month && start.year === end.year
    ? `${start.day}${EN_DASH}${dayMonth(end)}`
    : `${dayMonth(start)} ${EN_DASH} ${dayMonth(end)}`;
}

/** True when the visitor's clock shows another time than the studio's at `now`, so the hours need a word about it. */
export function visitorOnAnotherClock(now: Date, timeZone: string | null | undefined): boolean {
  const clock = studioNow(now, timeZone);
  if (clock === null) return false;
  return clock.hour !== now.getHours() || clock.minute !== now.getMinutes() || clock.day !== now.getDate();
}
