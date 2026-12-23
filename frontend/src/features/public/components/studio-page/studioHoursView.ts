import type { PublicStudioHoursResponse, PublicStudioResponse } from "../../publicApi";
import { closureLines, studioNow, studioOpenStatus, type StudioClosureDates, type StudioOpenStatus } from "../../studioOpenStatus";

export interface StudioHoursView {
  /** The week, or null while the owner hasn't confirmed any hours (the server sends none) or no day is open. */
  week:     PublicStudioHoursResponse[] | null;
  /** 0 = Sunday, as DayOfWeek; null when the studio's zone is unknown here. */
  weekday:  number | null;
  status:   StudioOpenStatus | null;
  closures: string[];
}

/** What there is to say about a studio's hours at `now`, or null when that is nothing: no hours and no closure ahead. */
export function studioHoursView(studio: PublicStudioResponse, now: Date): StudioHoursView | null {
  const closures: StudioClosureDates[] = studio.upcomingClosures ?? [];
  const today = studioNow(now, studio.timezone);
  // Without a zone there is no "today", so which closures are near can't be told: the days themselves still show.
  const lines = today === null ? [] : closureLines(closures, today);
  const week = studio.hours.some((h) => h.isOpen) ? studio.hours : null;
  if (week === null && lines.length === 0) return null;
  return {
    week,
    weekday:  today === null ? null : new Date(Date.UTC(today.year, today.month - 1, today.day)).getUTCDay(),
    status:   week === null ? null : studioOpenStatus(week, closures, studio.timezone, now),
    closures: lines,
  };
}
