import { parseWallDateKey, wallDateKey } from "./slotList";
import type { WallDate } from "@/shared/utils/studioDay";

/** The page where an owner or an artist books for a client (STAFF-BOOKING). */
export const STAFF_BOOKING_PATH = "/appointments/new";

/** What a way in already knows. Ids and a day only, never a name: an address ends up in histories and logs. */
export interface StaffBookingLink {
  clientId?: string;
  artistId?: string;
  /** The studio's day the open times start on. */
  date?:     WallDate;
}

const ID = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;
const DAY = /^\d{4}-\d{2}-\d{2}$/;

export function staffBookingPath({ clientId, artistId, date }: StaffBookingLink = {}): string {
  const params = new URLSearchParams();
  if (clientId) params.set("client", clientId);
  if (artistId) params.set("artist", artistId);
  if (date) params.set("date", wallDateKey(date));
  const query = params.toString();
  return query ? `${STAFF_BOOKING_PATH}?${query}` : STAFF_BOOKING_PATH;
}

/** Reads the address back. Anything that isn't an id or a day that exists is left out, so the form just asks for it. */
export function readStaffBookingLink(params: URLSearchParams): StaffBookingLink {
  const client = params.get("client") ?? "";
  const artist = params.get("artist") ?? "";
  const day    = params.get("date") ?? "";
  return {
    ...(ID.test(client) ? { clientId: client } : {}),
    ...(ID.test(artist) ? { artistId: artist } : {}),
    ...(isRealDay(day) ? { date: parseWallDateKey(day) } : {}),
  };
}

function isRealDay(value: string): boolean {
  if (!DAY.test(value)) return false;
  const { year, month, day } = parseWallDateKey(value);
  const at = new Date(Date.UTC(year, month - 1, day));
  return at.getUTCFullYear() === year && at.getUTCMonth() === month - 1 && at.getUTCDate() === day;
}
