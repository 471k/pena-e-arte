import type { StudioHoursEntry } from "@/features/studios/studiosApi";

/**
 * The setup checklist's hours line (OWNER-DASHBOARD 2.4): the hours registration set, in words, so the owner can say
 * "Keep these hours" without opening Settings. Days run Monday to Sunday; days in a row with the same times become one
 * range ("Mon–Fri, 09:00–18:00"). Returns null when there is nothing to show, so the caller keeps its generic note.
 */

const ORDER = [1, 2, 3, 4, 5, 6, 0] as const; // Monday first; dayOfWeek is .NET's DayOfWeek (0 = Sunday).
const SHORT: Record<number, string> = { 0: "Sun", 1: "Mon", 2: "Tue", 3: "Wed", 4: "Thu", 5: "Fri", 6: "Sat" };

function hhmm(time: string): string {
  return time.slice(0, 5);
}

function span(days: number[]): string {
  const first = SHORT[days[0]];
  if (days.length === 1) return first;
  return `${first}–${SHORT[days[days.length - 1]]}`;
}

export interface HoursSummary {
  /** "Mon–Fri, 09:00–18:00", or several separated by "; ". */
  open: string;
  /** "Weekends closed.", "Closed on Sun.", or null when every day is open. */
  closed: string | null;
}

export function summariseHours(entries: StudioHoursEntry[] | undefined): HoursSummary | null {
  if (!entries || entries.length === 0) return null;
  const byDay = new Map<number, StudioHoursEntry>();
  for (const e of entries) byDay.set(e.dayOfWeek, e);

  const runs: { days: number[]; times: string }[] = [];
  const closedDays: number[] = [];
  let previousOpen = false;
  for (const day of ORDER) {
    const entry = byDay.get(day);
    if (!entry || !entry.isOpen) {
      closedDays.push(day);
      previousOpen = false;
      continue;
    }
    const times = `${hhmm(entry.startTime)}–${hhmm(entry.endTime)}`;
    const last = runs[runs.length - 1];
    if (previousOpen && last && last.times === times) last.days.push(day);
    else runs.push({ days: [day], times });
    previousOpen = true;
  }
  if (runs.length === 0) return null;

  const open = runs.map((r) => `${span(r.days)}, ${r.times}`).join("; ");
  const closed =
    closedDays.length === 0 ? null
    : closedDays.length === 2 && closedDays.includes(6) && closedDays.includes(0) ? "Weekends closed."
    : `Closed on ${closedDays.map((d) => SHORT[d]).join(", ")}.`;
  return { open, closed };
}
