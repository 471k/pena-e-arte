import { useState } from "react";
import { AlertCircle, ChevronLeft, ChevronRight, Loader2, RotateCw } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";
import { formatStudioTime, type StudioZone } from "@/shared/utils/formatInStudioTimezone";
import { addWallDays, formatWallDate, sameWallDate, studioWallDate, type WallDate } from "@/shared/utils/studioDay";
import type { AvailableSlotsResponse } from "../appointment.types";
import {
  DAY_TIME, SLOT_RANGE_DAYS, nearestStarts, parseWallDateKey, rangeStartContaining, slotLimitNote, wallDateKey,
} from "../slotList";

export interface SlotListQuery {
  data?:      AvailableSlotsResponse;
  isFetching: boolean;
  isError:    boolean;
  refetch:    () => unknown;
}

interface SlotPickerProps {
  id:          string;
  zone:        StudioZone;
  /** The studio's today; the range never starts before it. */
  today:       WallDate | null;
  rangeStart:  WallDate | null;
  onRangeStart: (start: WallDate) => void;
  /** The parent's RTK Query result for the current range, or null when the list can't be asked yet. */
  query:       SlotListQuery | null;
  /** Why there is no list yet (e.g. no artist chosen), shown instead of it. */
  waitingFor?: string;
  /** The instant currently in the time field, if it's a valid one. */
  selectedIso: string | null;
  onPick:      (iso: string) => void;
  /** The time the person chose and someone else booked first; the picker offers the nearest open times. */
  takenIso?:   string | null;
  /**
   * Why the list may stop at `latestStart` (the 50-day card-deposit rule): a new booking with a deposit, or a move of
   * a booking whose deposit was paid by card. Only worded here; the server decides whether there is a limit.
   */
  limitKind?:  "booking" | "move";
  /** What to say when nothing is open for 60 days. A client can still ask for a time; staff can't book one. */
  nothingOpen?: string;
}

const DAY_LABEL: Intl.DateTimeFormatOptions = { weekday: "short", day: "numeric" };
const MONTH: Intl.DateTimeFormatOptions = { month: "long" };
const DAY_LONG: Intl.DateTimeFormatOptions = { weekday: "long", day: "numeric", month: "long" };
// `in-data-client-page:` (ClientPageLayout): bigger text and 44px targets on the signed-out booking page, nothing else.
const NOTE = "text-xs text-muted-foreground in-data-client-page:text-base";
const TOUCH = "in-data-client-page:h-auto in-data-client-page:min-h-11 in-data-client-page:whitespace-normal in-data-client-page:text-base";
// Under 20rem of page (large text on a phone) the dates stand above the two arrows, which share the row.
const ARROW = "h-7 w-7 p-0 in-data-client-page:h-11 in-data-client-page:w-11 in-data-client-page:@max-[20rem]:w-full";
const ARROW_ICON = "h-4 w-4 in-data-client-page:h-5 in-data-client-page:w-5";
const openCount = (count: number): string => (count === 0 ? "None" : `${count} open`);
const TIME: Intl.DateTimeFormatOptions = { hour: "2-digit", minute: "2-digit", hourCycle: "h23" };

/**
 * Open times to choose from (C03). A preview, not a reservation: choosing one only fills the time field, and the
 * booking itself decides. The time field below stays as the manual alternative, and is what to use when this
 * list is empty or can't load.
 */
export function SlotPicker({
  id, zone, today, rangeStart, onRangeStart, query, waitingFor, selectedIso, onPick, takenIso = null, limitKind = "booking",
  nothingOpen = "No open times in the next 60 days. You can still type a time below to ask.",
}: SlotPickerProps) {
  // Which day's times are shown. Kept per range, so moving to another week starts on its first open day.
  const [shownDay, setShownDay] = useState<{ range: string; day: string } | null>(null);

  const data = query?.data;
  const rangeKey = data ? `${data.from}/${data.to}` : "";
  const days = data?.days ?? [];
  const firstOpen = days.find((d) => d.starts.length > 0)?.date ?? days[0]?.date ?? null;
  const dayKey = shownDay?.range === rangeKey ? shownDay.day : firstOpen;
  const day = days.find((d) => d.date === dayKey) ?? null;
  const anyInRange = days.some((d) => d.starts.length > 0);
  const timeZone = zone.status === "ready" ? zone.timeZone : null;
  // The 50-day card-deposit limit, when the server applied one: no later range holds a start, so "Later dates" stops.
  const latestIso = data?.latestStart ?? null;
  const latestDay = latestIso && timeZone ? studioWallDate(new Date(latestIso), timeZone) : null;
  const followingRange = rangeStart ? addWallDays(rangeStart, SLOT_RANGE_DAYS) : null;
  const atLimit = latestDay !== null && followingRange !== null
    && Date.UTC(followingRange.year, followingRange.month - 1, followingRange.day) > Date.UTC(latestDay.year, latestDay.month - 1, latestDay.day);

  function jumpTo(iso: string) {
    if (!today || !timeZone) return;
    const start = rangeStartContaining(new Date(iso), today, timeZone);
    const nextRange = `${wallDateKey(start)}/${wallDateKey(addWallDays(start, SLOT_RANGE_DAYS - 1))}`;
    setShownDay({ range: nextRange, day: wallDateKey(studioWallDate(new Date(iso), timeZone)) });
    onRangeStart(start);
  }

  const alternatives = takenIso ? nearestStarts(data, takenIso) : [];

  return (
    <section
      aria-labelledby={`${id}-title`}
      className="space-y-2 rounded-md border border-border/40 p-3 in-data-client-page:border-rule in-data-client-page:bg-card in-data-client-page:p-4 page-md:in-data-client-page:px-5"
    >
      <div className="flex flex-wrap items-center justify-between gap-x-2">
        <h3 id={`${id}-title`} className="text-xs font-medium in-data-client-page:text-base in-data-client-page:font-semibold">Open times</h3>
        {rangeStart && today && (
          <div className="flex items-center gap-1 in-data-client-page:@max-[20rem]:grid in-data-client-page:@max-[20rem]:w-full in-data-client-page:@max-[20rem]:grid-cols-2">
            <Button
              type="button" variant="ghost" size="sm" className={ARROW}
              aria-label="Earlier dates"
              disabled={sameWallDate(rangeStart, today)}
              onClick={() => {
                const back = addWallDays(rangeStart, -SLOT_RANGE_DAYS);
                const earliest = Date.UTC(today.year, today.month - 1, today.day);
                onRangeStart(Date.UTC(back.year, back.month - 1, back.day) < earliest ? today : back);
              }}
            >
              <ChevronLeft className={ARROW_ICON} aria-hidden="true" />
            </Button>
            <span className={cn(NOTE, "tabular-nums in-data-client-page:@max-[20rem]:order-first in-data-client-page:@max-[20rem]:col-span-2")}>
              {formatWallDate(rangeStart, { day: "numeric", month: "short" })}
              {" – "}
              {formatWallDate(addWallDays(rangeStart, SLOT_RANGE_DAYS - 1), { day: "numeric", month: "short" })}
            </span>
            <Button
              type="button" variant="ghost" size="sm" className={ARROW}
              aria-label="Later dates"
              disabled={atLimit}
              onClick={() => onRangeStart(addWallDays(rangeStart, SLOT_RANGE_DAYS))}
            >
              <ChevronRight className={ARROW_ICON} aria-hidden="true" />
            </Button>
          </div>
        )}
      </div>

      {latestIso && (
        <p className={NOTE}>{slotLimitNote(latestIso, limitKind, zone)}</p>
      )}

      {takenIso && (
        <div role="alert" className="space-y-2 rounded-md border border-destructive/30 bg-destructive/5 p-2 text-xs in-data-client-page:p-3 in-data-client-page:text-base">
          <p className="flex items-start gap-1.5 font-medium text-destructive-text">
            <AlertCircle className="mt-0.5 h-3.5 w-3.5 shrink-0" aria-hidden="true" />
            {formatStudioTime(takenIso, DAY_TIME, zone)} was just booked by someone else. Everything else you
            entered is kept.
          </p>
          {query?.isFetching ? (
            <p className="text-muted-foreground">Finding the nearest open times…</p>
          ) : alternatives.length > 0 ? (
            <div className="space-y-1">
              <p>The nearest open times — choose one, or pick another below:</p>
              <div className="flex flex-wrap gap-1.5">
                {alternatives.map((s) => (
                  <Button key={s} type="button" variant="outline" size="sm" className={cn("h-8 text-xs", TOUCH)} onClick={() => onPick(s)}>
                    {formatStudioTime(s, DAY_TIME, zone)}
                  </Button>
                ))}
              </div>
            </div>
          ) : (
            <p>No other open times nearby. Try later dates, or type a time below.</p>
          )}
        </div>
      )}

      {query === null ? (
        <p className={NOTE}>{waitingFor ?? "Choose the details above to see open times."}</p>
      ) : query.isError && !query.isFetching ? (
        <div role="alert" className="flex flex-wrap items-center gap-2 text-xs in-data-client-page:text-base">
          <p className="text-destructive-text">Couldn&apos;t load open times. You can still type a time below.</p>
          <Button type="button" variant="outline" size="sm" className={cn("h-7 gap-1.5 text-xs", TOUCH)} onClick={() => void query.refetch()}>
            <RotateCw className="h-3.5 w-3.5" aria-hidden="true" />
            Try again
          </Button>
        </div>
      ) : !data || (query.isFetching && data.from !== (rangeStart ? wallDateKey(rangeStart) : data.from)) ? (
        <p role="status" className={cn("flex items-center gap-1.5", NOTE)}>
          <Loader2 className="h-3 w-3 animate-spin" aria-hidden="true" />
          Finding open times…
        </p>
      ) : (
        <>
          {/* On a page a client books on the days wrap instead of scrolling sideways: seven in a row, or four and three. */}
          <div
            role="group"
            aria-label="Day"
            className="flex gap-1 overflow-x-auto pb-1 in-data-client-page:grid in-data-client-page:grid-cols-[repeat(auto-fit,minmax(4.25rem,1fr))]
                       in-data-client-page:gap-2 in-data-client-page:overflow-visible in-data-client-page:pb-2"
          >
            {days.map((d) => {
              const wall = parseWallDateKey(d.date);
              const selected = d.date === dayKey;
              return (
                <button
                  key={d.date}
                  type="button"
                  aria-pressed={selected}
                  onClick={() => setShownDay({ range: rangeKey, day: d.date })}
                  className={cn(
                    "relative flex min-h-11 min-w-12 shrink-0 flex-col items-center justify-center rounded-md border px-2 text-xs",
                    "in-data-client-page:min-h-15 in-data-client-page:px-0.5 in-data-client-page:text-base in-data-client-page:leading-[1.35]",
                    "focus-visible:in-data-client-page:outline-hidden focus-visible:in-data-client-page:ring-2 focus-visible:in-data-client-page:ring-ring",
                    selected
                      ? "border-primary bg-primary/10 font-medium in-data-client-page:border-link in-data-client-page:bg-accent in-data-client-page:font-semibold in-data-client-page:ring-1 in-data-client-page:ring-link"
                      : cn("border-border/40", d.starts.length > 0 ? "in-data-client-page:border-border in-data-client-page:bg-background" : "in-data-client-page:border-rule in-data-client-page:bg-background"),
                    d.starts.length === 0 && "text-muted-foreground",
                  )}
                >
                  {/* The name is what the button shows, with the month and the noun added for a screen reader. */}
                  <span>{formatWallDate(wall, DAY_LABEL)}<span className="sr-only"> {formatWallDate(wall, MONTH)}, </span></span>
                  <span className="text-[10px] font-normal text-muted-foreground in-data-client-page:text-sm">
                    {openCount(d.starts.length)}<span className="sr-only"> times</span>
                  </span>
                </button>
              );
            })}
          </div>

          {day && day.starts.length > 0 ? (
            <div role="group" aria-label={`Open times on ${formatWallDate(parseWallDateKey(day.date), DAY_LONG)}`} className="flex flex-wrap gap-1.5
                 in-data-client-page:grid in-data-client-page:grid-cols-[repeat(auto-fill,minmax(4.25rem,1fr))] in-data-client-page:gap-2
                 page-md:in-data-client-page:grid-cols-[repeat(auto-fill,minmax(8rem,1fr))]">
              {day.starts.map((s) => {
                const selected = selectedIso !== null && new Date(s).getTime() === new Date(selectedIso).getTime();
                return (
                  <Button
                    key={s}
                    type="button"
                    variant={selected ? "default" : "outline"}
                    size="sm"
                    aria-pressed={selected}
                    className={cn("h-9 min-w-16 text-xs tabular-nums", TOUCH, "in-data-client-page:px-0", selected && "in-data-client-page:font-semibold")}
                    onClick={() => onPick(s)}
                  >
                    {formatStudioTime(s, TIME, zone)}
                  </Button>
                );
              })}
            </div>
          ) : (
            <p className={NOTE}>
              {anyInRange ? "No open times this day." : "No open times on these dates."}
            </p>
          )}

          {!anyInRange && (
            data.nextAvailable ? (
              <Button type="button" variant="outline" size="sm" className={cn("h-8 text-xs", TOUCH)} onClick={() => jumpTo(data.nextAvailable!)}>
                Next open time: {formatStudioTime(data.nextAvailable, DAY_TIME, zone)}
              </Button>
            ) : latestIso ? (
              <p className={NOTE}>
                No open times up to {formatStudioTime(latestIso, DAY_TIME, zone)}, the latest this booking can take.
              </p>
            ) : (
              <p className={NOTE}>
                {nothingOpen}
              </p>
            )
          )}
        </>
      )}
    </section>
  );
}
