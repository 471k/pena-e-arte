import { AppointmentStatus, type AppointmentResponse } from "@/features/appointments/appointment.types";
import type { ArtistResponse } from "@/features/artists/artistsApi";
import { studioWallClock, studioWallDate, type WallDate } from "@/shared/utils/studioDay";

/**
 * The owner's day, laid out (REDESIGN-INK P3). Pure: no React, no clock of its own. Positions are the studio's wall
 * clock (S01): 14:20 in Tirana is minute 860 of the day wherever the owner is, and on a clock-change day a session
 * at 15:00 still sits at 15:00 rather than an hour off.
 */

export const DAY_MINUTES = 24 * 60;
/** D12: the scale always shows at least 10:00 to 20:00 and widens to the hour of the first start / after the last end. */
export const DEFAULT_START_HOUR = 10;
export const DEFAULT_END_HOUR = 20;
/** A booking with a broken or zero length still gets a block this long, so it can be seen and opened. */
const MIN_BLOCK_MINUTES = 15;

function wallKey(d: WallDate): number {
  return d.year * 10_000 + d.month * 100 + d.day;
}

/** Minutes after the studio's midnight of `day` at `instant`, held to the day: before it is 0, after it 1440. */
export function minutesIntoDay(instant: Date, day: WallDate, timeZone: string): number {
  const clock = studioWallClock(instant, timeZone);
  const cmp = wallKey(clock) - wallKey(day);
  if (cmp < 0) return 0;
  if (cmp > 0) return DAY_MINUTES;
  return clock.hour * 60 + clock.minute;
}

export interface Span {
  start: number;
  end:   number;
}

export function appointmentSpan(appt: AppointmentResponse, day: WallDate, timeZone: string): Span {
  const start = minutesIntoDay(new Date(appt.date), day, timeZone);
  const end = minutesIntoDay(new Date(appt.endDate), day, timeZone);
  return { start, end: Math.min(DAY_MINUTES, Math.max(end, start + MIN_BLOCK_MINUTES)) };
}

/** D12: from min(10:00, the first start's hour) to max(20:00, the hour after the last end; an end on the hour is that hour). */
export function timelineHours(spans: Span[]): { startHour: number; endHour: number } {
  let startHour = DEFAULT_START_HOUR;
  let endHour = DEFAULT_END_HOUR;
  for (const s of spans) {
    startHour = Math.min(startHour, Math.floor(s.start / 60));
    endHour = Math.max(endHour, Math.ceil(s.end / 60));
  }
  return { startHour, endHour: Math.min(24, endHour) };
}

export interface TimelineItem extends Span {
  appt: AppointmentResponse;
  /** Which row of its lane: bookings that overlap in one lane stack instead of covering each other. */
  row:  number;
}

export interface Lane {
  key:        string;
  name:       string;
  /** The "No artist yet" lane: requests nobody has been assigned to. */
  unassigned: boolean;
  items:      TimelineItem[];
  rows:       number;
}

export const NO_ARTIST_LANE = "No artist yet";

/** Greedy interval packing, in start order: each booking takes the first row that is free by its start. */
function pack(spans: { appt: AppointmentResponse; start: number; end: number }[]): { items: TimelineItem[]; rows: number } {
  const sorted = [...spans].sort((a, b) => a.start - b.start || a.end - b.end || a.appt.id.localeCompare(b.appt.id));
  const rowEnds: number[] = [];
  const items: TimelineItem[] = sorted.map((s) => {
    let row = rowEnds.findIndex((end) => end <= s.start);
    if (row === -1) { row = rowEnds.length; rowEnds.push(s.end); } else { rowEnds[row] = s.end; }
    return { ...s, row };
  });
  return { items, rows: Math.max(1, rowEnds.length) };
}

/**
 * One lane per artist with a booking today, in the artists list's order; an artist the list doesn't have (no longer
 * active, say) still gets a lane after them, named from the booking, so no booking is left off the day. Then "No
 * artist yet" when any booking has no artist.
 */
export function buildLanes(
  appointments: AppointmentResponse[], artists: ArtistResponse[], day: WallDate, timeZone: string,
): Lane[] {
  const byArtist = new Map<string | null, AppointmentResponse[]>();
  for (const a of appointments) {
    const list = byArtist.get(a.artistId) ?? [];
    list.push(a);
    byArtist.set(a.artistId, list);
  }
  const lane = (key: string, name: string, unassigned: boolean, appts: AppointmentResponse[]): Lane => {
    const { items, rows } = pack(appts.map((appt) => ({ appt, ...appointmentSpan(appt, day, timeZone) })));
    return { key, name, unassigned, items, rows };
  };

  const lanes: Lane[] = [];
  const known = new Set<string>();
  for (const artist of artists) {
    known.add(artist.id);
    const appts = byArtist.get(artist.id);
    if (appts) lanes.push(lane(artist.id, `${artist.firstName} ${artist.lastName}`.trim(), false, appts));
  }
  const others: Lane[] = [];
  for (const [artistId, appts] of byArtist) {
    if (artistId === null || known.has(artistId)) continue;
    others.push(lane(artistId, appts.find((a) => a.artistName)?.artistName ?? "Artist", false, appts));
  }
  others.sort((a, b) => a.name.localeCompare(b.name));
  lanes.push(...others);
  const unassigned = byArtist.get(null);
  if (unassigned) lanes.push(lane("no-artist", NO_ARTIST_LANE, true, unassigned));
  return lanes;
}

/** Cancelled and No show bookings are on the timeline (struck through, marked) but not counted as the day's work. */
export function isCounted(status: AppointmentStatus): boolean {
  return status !== AppointmentStatus.Cancelled && status !== AppointmentStatus.NoShow;
}

/** The line under the date: "9 appointments today, 2 not confirmed yet". */
export function daySummaryLine(appointments: AppointmentResponse[]): string {
  const booked = appointments.filter((a) => isCounted(a.status)).length;
  const requested = appointments.filter((a) => a.status === AppointmentStatus.Pending).length;
  // OWNER-DASHBOARD 2.3: the header's line; the empty "Today by artist" box below says the rest.
  if (booked === 0) return "Nothing booked today.";
  const line = `${booked} ${booked === 1 ? "appointment" : "appointments"} today`;
  return requested > 0 ? `${line}, ${requested} not confirmed yet` : line;
}

/** A confirmed session that has started and not ended: the one "In progress". */
export function isInProgress(item: TimelineItem, nowMinute: number): boolean {
  return item.appt.status === AppointmentStatus.Confirmed && item.start <= nowMinute && nowMinute < item.end;
}

/** Where the needle stands, as a fraction of the scale, or null when now is off today's scale (it is hidden then). */
export function needleFraction(now: Date, day: WallDate, timeZone: string, hours: { startHour: number; endHour: number }): number | null {
  const clock = studioWallClock(now, timeZone);
  if (wallKey(clock) !== wallKey(day)) return null;
  const minute = clock.hour * 60 + clock.minute;
  const from = hours.startHour * 60;
  const to = hours.endHour * 60;
  if (minute < from || minute > to) return null;
  return (minute - from) / (to - from);
}

// ── This week ──────────────────────────────────────────────────────────────────────────────────────────────────────

export interface WeekDay {
  date:      WallDate;
  /** Confirmed and Completed: a filled dot each. */
  booked:    number;
  /** Requested (Pending): a dashed ring each. */
  requested: number;
}

/** Above this many in any one day, the week is drawn as bars with the number instead of dots. */
export const WEEK_DOTS_MAX = 12;

function dayIndex(from: WallDate, to: WallDate): number {
  return Math.round((Date.UTC(to.year, to.month - 1, to.day) - Date.UTC(from.year, from.month - 1, from.day)) / 86_400_000);
}

/** The studio's next seven days from today, with each day's count. Cancelled and No show aren't counted. */
export function weekDays(appointments: AppointmentResponse[], today: WallDate, timeZone: string): WeekDay[] {
  const days: WeekDay[] = Array.from({ length: 7 }, (_, i) => {
    const d = new Date(Date.UTC(today.year, today.month - 1, today.day + i));
    return { date: { year: d.getUTCFullYear(), month: d.getUTCMonth() + 1, day: d.getUTCDate() }, booked: 0, requested: 0 };
  });
  for (const a of appointments) {
    const i = dayIndex(today, studioWallDate(new Date(a.date), timeZone));
    if (i < 0 || i > 6) continue;
    if (a.status === AppointmentStatus.Confirmed || a.status === AppointmentStatus.Completed) days[i].booked += 1;
    else if (a.status === AppointmentStatus.Pending) days[i].requested += 1;
  }
  return days;
}

export function weekUsesBars(days: WeekDay[]): boolean {
  return days.some((d) => d.booked + d.requested > WEEK_DOTS_MAX);
}
