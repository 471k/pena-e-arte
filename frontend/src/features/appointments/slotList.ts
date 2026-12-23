import type { AvailableSlotsResponse } from "./appointment.types";
import { addWallDays, studioWallDate, type WallDate } from "@/shared/utils/studioDay";
import { formatStudioTime, type StudioZone } from "@/shared/utils/formatInStudioTimezone";

/**
 * Helpers for the slot list (C03). The list is a preview, not a reservation: nothing here decides whether a time can
 * be booked. The server's create and reschedule commands do, and a taken slot comes back as SLOT_ALREADY_BOOKED.
 */

/** Days one slot-list request covers; the server allows at most 14. */
export const SLOT_RANGE_DAYS = 7;

const pad2 = (n: number) => String(n).padStart(2, "0");

/** A wall date as the API's "YYYY-MM-DD". */
export function wallDateKey(date: WallDate): string {
  return `${date.year}-${pad2(date.month)}-${pad2(date.day)}`;
}

/** Parses "YYYY-MM-DD" back into a wall date. */
export function parseWallDateKey(key: string): WallDate {
  const [year, month, day] = key.split("-").map(Number);
  return { year, month, day };
}

/** The request range starting on `start`: SLOT_RANGE_DAYS studio days. */
export function slotRange(start: WallDate): { from: string; to: string } {
  return { from: wallDateKey(start), to: wallDateKey(addWallDays(start, SLOT_RANGE_DAYS - 1)) };
}

/** The range start whose window contains `instant`, counted in whole windows from `today` (never before today). */
export function rangeStartContaining(instant: Date, today: WallDate, timeZone: string): WallDate {
  const target = studioWallDate(instant, timeZone);
  const days = Math.round(
    (Date.UTC(target.year, target.month - 1, target.day) - Date.UTC(today.year, today.month - 1, today.day)) / 86_400_000,
  );
  return addWallDays(today, Math.max(0, Math.floor(days / SLOT_RANGE_DAYS) * SLOT_RANGE_DAYS));
}

/**
 * Up to `count` offered starts nearest to `lostIso` (the time that was just taken), soonest first among equals.
 * Never chooses one: the person picks.
 */
export function nearestStarts(data: AvailableSlotsResponse | undefined, lostIso: string, count = 3): string[] {
  if (!data) return [];
  const lost = new Date(lostIso).getTime();
  return data.days
    .flatMap((d) => d.starts)
    .filter((s) => new Date(s).getTime() !== lost)
    .sort((a, b) => {
      const da = Math.abs(new Date(a).getTime() - lost);
      const db = Math.abs(new Date(b).getTime() - lost);
      return da - db || new Date(a).getTime() - new Date(b).getTime();
    })
    .slice(0, count)
    .sort((a, b) => new Date(a).getTime() - new Date(b).getTime());
}

/** True when a create or reschedule failed because someone else booked the time first (409 SLOT_ALREADY_BOOKED). */
export function isSlotTaken(error: unknown): boolean {
  if (typeof error !== "object" || error === null) return false;
  const { status, data } = error as { status?: unknown; data?: unknown };
  return status === 409
    && typeof data === "object" && data !== null
    && (data as { code?: unknown }).code === "SLOT_ALREADY_BOOKED";
}

/**
 * The 50-day card-deposit limit (2 Dec 2026): the save refuses a start after the latest one with 422
 * CARD_DEPOSIT_DATE_LIMIT, carrying its message and that latest start. Null for any other error.
 */
export function cardDepositDateLimit(error: unknown): { message: string; latestStart: string } | null {
  if (typeof error !== "object" || error === null) return null;
  const { status, data } = error as { status?: unknown; data?: unknown };
  if (status !== 422 || typeof data !== "object" || data === null) return null;
  const { code, message, latestStart } = data as { code?: unknown; message?: unknown; latestStart?: unknown };
  return code === "CARD_DEPOSIT_DATE_LIMIT" && typeof message === "string" && typeof latestStart === "string"
    ? { message, latestStart }
    : null;
}

/** True when a typed start falls after the latest one the server said it accepts (the save would refuse it). */
export function isAfterLatestStart(instant: Date, latestIso: string | null | undefined): boolean {
  return !!latestIso && instant.getTime() > new Date(latestIso).getTime();
}

/** An open time in words: "Thu 24 Dec, 09:00". */
export const DAY_TIME: Intl.DateTimeFormatOptions = { weekday: "short", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit", hourCycle: "h23" };

/** What the 50-day card-deposit limit means for this list, in the studio's time. */
export function slotLimitNote(latestIso: string, kind: "booking" | "move", zone: StudioZone): string {
  const when = formatStudioTime(latestIso, DAY_TIME, zone);
  return kind === "move"
    ? `Because its deposit was paid by card, this booking can move to a time up to ${when}. For a later date, contact the studio.`
    : `Bookings with a deposit can start up to ${when}, because a card deposit can only be refunded for a limited time. For a later date, contact the studio.`;
}
