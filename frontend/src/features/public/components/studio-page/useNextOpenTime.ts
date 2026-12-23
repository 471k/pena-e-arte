import { DAY_TIME, wallDateKey } from "@/features/appointments/slotList";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import {
  useGetPublicAvailableSlotsQuery, useGetPublicDepositRuleQuery, useGetPublicServicesQuery,
} from "../../publicApi";
import { studioNow } from "../../studioOpenStatus";
import { depositCanApply } from "./servicePricing";
import { useMinuteNow } from "./useMinuteNow";

/** What the page can say about the first time someone could book. "unknown" says nothing: the Book button never waits for it. */
export type NextOpenTime = { kind: "loading" } | { kind: "none" } | { kind: "at"; text: string } | { kind: "unknown" };

/** Whether a time stands on the page, or its place does: what is said about times ("the studio's local time") shows with
 *  the place, so nothing below moves when the time arrives. */
export const hasPlaceForTime = (next: NextOpenTime): boolean => next.kind === "loading" || next.kind === "at";

const WITHOUT_SERVICES_MINUTES = 60;

interface NextOpenTimeArgs {
  studioSlug: string;
  /** Only this artist's times. Left out: the first time with anyone at the studio. */
  artistId?:  string;
  timeZone:   string | null | undefined;
  /** Whether anyone can be booked at all (`showBookingCta`). Without it nothing is asked. */
  bookable:   boolean;
}

/**
 * The first open time, from the same list the booking form shows (`booking/available-slots`; its `nextAvailable` looks
 * 60 days ahead). It is asked for the studio's shortest service, so it names the earliest time anything fits, and with
 * the 50-day limit when a deposit can apply. Asked for one day, because only `nextAvailable` is read.
 */
export function useNextOpenTime({ studioSlug, artistId, timeZone, bookable }: NextOpenTimeArgs): NextOpenTime {
  const now = useMinuteNow();
  const services = useGetPublicServicesQuery(studioSlug, { skip: !studioSlug || !bookable });
  const rule = useGetPublicDepositRuleQuery(studioSlug, { skip: !studioSlug || !bookable });

  const clock = studioNow(now, timeZone);
  const today = clock === null ? "" : wallDateKey(clock);
  const offered = services.data ?? [];
  const { currentData, isError } = useGetPublicAvailableSlotsQuery(
    {
      slug: studioSlug,
      ...(artistId ? { artistId } : {}),
      from: today,
      to: today,
      durationMinutes: offered.length > 0 ? Math.min(...offered.map((s) => s.durationMinutes)) : WITHOUT_SERVICES_MINUTES,
      cardDepositExpected: depositCanApply(offered, rule.data ?? null),
    },
    { skip: !bookable || clock === null || services.isLoading || rule.isLoading },
  );

  if (!bookable || clock === null || !timeZone || isError) return { kind: "unknown" };
  if (!currentData) return { kind: "loading" };
  const first = currentData.nextAvailable;
  if (!first) return { kind: "none" };
  // A page left open past the time it named: a time that has gone is no open time.
  if (Date.parse(first) <= now.getTime()) return { kind: "unknown" };
  return { kind: "at", text: formatStudioTime(first, DAY_TIME, { status: "ready", timeZone }) };
}
