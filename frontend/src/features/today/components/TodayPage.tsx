import { useMemo, useState } from "react";
import { Link, useNavigate } from "react-router-dom";
import { CalendarDays, Plus, RotateCw, Sun } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { SubscriptionGatedButton } from "@/shared/components/SubscriptionGatedButton";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { withStudioTimeZone } from "@/shared/utils/formatInStudioTimezone";
import { studioDayBounds } from "@/shared/utils/studioDay";
import { useSuspensionAwareError } from "@/shared/hooks/useSuspensionAwareError";
import { useAppSelector } from "@/app/hooks";
import { Role } from "@/shared/types/roles";
import { useGetMyStudioQuery } from "@/features/studios/studiosApi";
import { useGetMyArtistQuery } from "@/features/artists/artistsApi";
import { useGetAppointmentsQuery } from "@/features/appointments/appointmentsApi";
import { AppointmentStatus, type AppointmentResponse } from "@/features/appointments/appointment.types";
import { staffBookingPath } from "@/features/appointments/staffBookingLink";
import { CartridgeNeedle } from "@/features/appointments/components/CartridgeNeedle";
import { useMinuteClock } from "@/shared/hooks/useMinuteClock";
import { splitAtNow } from "../todayOrder";
import { CompactSessionCard, MainSessionCard } from "./TodaySessionCard";

// The artist's daily entry point (E04a, A01): the viewer's own assigned sessions for the studio's
// current day, each with its date and time, brief, placement, references, deposit and preparation.
// The schedule (week view) is unchanged and one link away. There is no money figure here: earnings are
// DEC10 and out of scope.
// REDESIGN-INK P4: in time order, split at now: the sessions before it compact, the now-line, the session in
// progress (else the next one) as the main card on paper, then the later ones compact.

const FINISHED = new Set<AppointmentStatus>([
  AppointmentStatus.Completed, AppointmentStatus.Cancelled, AppointmentStatus.NoShow,
]);
const DAY_MS = 24 * 60 * 60 * 1000;

/**
 * The time now across the column: the time, a primary rule (decorative, 5.49:1 light / 3.48:1 dark on the canvas as
 * a graphic) and the brand cartridge laid on its side, tip towards the time (the P3 needle turned 90deg, aria-hidden).
 */
function NowLine({ now, timeZone }: { now: Date; timeZone: string | undefined }) {
  const time = now.toLocaleTimeString("en-GB", withStudioTimeZone({ hour: "2-digit", minute: "2-digit" }, timeZone));
  return (
    <div className="flex items-center gap-3 py-1" data-testid="today-now-line">
      <p className="text-base font-semibold tabular-nums"><span className="sr-only">Now, </span>{time}</p>
      <span aria-hidden="true" className="h-0.5 min-w-8 flex-1 bg-primary forced-colors:bg-[CanvasText]" />
      <span aria-hidden="true" className="relative h-5 w-14 shrink-0 forced-colors:hidden">
        <CartridgeNeedle className="absolute left-1/2 top-1/2 h-14 w-auto -translate-x-1/2 -translate-y-1/2 rotate-90" />
      </span>
    </div>
  );
}

function CompactList({ sessions, timeZone, label }: { sessions: AppointmentResponse[]; timeZone: string | undefined; label: string }) {
  if (sessions.length === 0) return null;
  return (
    <section aria-label={label} className="space-y-4">
      {sessions.map((appt) => <CompactSessionCard key={appt.id} appt={appt} timeZone={timeZone} />)}
    </section>
  );
}

function TodaySkeleton() {
  return (
    <div className="space-y-3" aria-label="Loading today's sessions" aria-busy="true">
      <Skeleton className="h-28 w-full rounded-lg" />
      <Skeleton className="h-28 w-full rounded-lg" />
    </div>
  );
}

export function TodayPage() {
  useDocumentMeta({ title: "Today — TattooOS", canonical: "/today" });
  const role = useAppSelector((s) => s.auth.role);
  const navigate = useNavigate();
  const [now] = useState(() => new Date());
  // The day is decided once (as before); the clock only moves the split and the now-line, on the minute.
  const clock = useMinuteClock();

  const studioQuery = useGetMyStudioQuery();
  const timeZone = studioQuery.data?.timezone;
  // An owner reaches the week view of their own work with ?artistId (artist mode); an artist needs none.
  const { data: myArtist } = useGetMyArtistQuery(undefined, { skip: role !== Role.Owner });
  const scheduleHref = role === Role.Owner && myArtist ? `/schedule?artistId=${myArtist.id}` : "/schedule";

  // The studio's day, decided once its timezone is known. The query starts a day early so a session
  // that began last night and runs past midnight is still shown.
  const day = useMemo(() => (timeZone ? studioDayBounds(now, timeZone) : null), [now, timeZone]);
  const appointmentsQuery = useGetAppointmentsQuery(
    day
      ? { from: new Date(day.start.getTime() - DAY_MS).toISOString(), to: day.end.toISOString(), assignedToMe: true }
      : { assignedToMe: true },
    { skip: !day },
  );

  const isError = studioQuery.isError || appointmentsQuery.isError;
  const errorMessage = useSuspensionAwareError(isError, "Couldn't load today's sessions.");
  const loading = studioQuery.isLoading || (!!day && appointmentsQuery.isLoading);

  const sessions = useMemo(() => {
    if (!day || !appointmentsQuery.data) return undefined;
    return appointmentsQuery.data
      .filter((a) => new Date(a.endDate) > day.start && new Date(a.date) < day.end)
      .sort((a, b) => new Date(a.date).getTime() - new Date(b.date).getTime());
  }, [appointmentsQuery.data, day]);

  const dateLabel = now.toLocaleDateString(
    "en-GB", withStudioTimeZone({ weekday: "long", day: "numeric", month: "long", year: "numeric" }, timeZone));

  function retry() {
    if (studioQuery.isError) void studioQuery.refetch();
    else void appointmentsQuery.refetch();
  }

  const allFinished = !!sessions && sessions.length > 0 && sessions.every((s) => FINISHED.has(s.status));
  const parts = useMemo(() => (sessions ? splitAtNow(sessions, clock) : null), [sessions, clock]);

  return (
    <main className="mx-auto max-w-[48rem] space-y-5 px-4 py-6">
      <header className="space-y-1">
        <h1 className="text-[clamp(2.5rem,6vw,3.25rem)] font-semibold leading-none tracking-tight">Today</h1>
        <div className="flex flex-wrap items-center justify-between gap-x-4">
          {timeZone && <p className="text-muted-foreground">{dateLabel}</p>}
          <div className="flex flex-wrap items-center gap-x-4 gap-y-1">
            <Link
              to={scheduleHref}
              className="inline-flex min-h-11 items-center gap-1.5 text-link underline underline-offset-4"
            >
              <CalendarDays aria-hidden="true" className="h-4 w-4" />
              Open schedule
            </Link>
            {/* The page shows the viewer's own work, so an owner starts with themselves as the artist too. */}
            <SubscriptionGatedButton
              variant="outline" wrapLabel className="min-h-11 gap-1.5"
              onClick={() => navigate(staffBookingPath({ artistId: role === Role.Owner ? myArtist?.id : undefined }))}
            >
              <Plus aria-hidden="true" className="h-4 w-4 shrink-0" />
              New appointment
            </SubscriptionGatedButton>
          </div>
        </div>
      </header>

      <div aria-live="polite" className="text-xs text-muted-foreground min-h-4">
        {appointmentsQuery.isFetching && !appointmentsQuery.isLoading && sessions ? "Updating…" : null}
      </div>

      {loading ? (
        <TodaySkeleton />
      ) : isError ? (
        <div role="alert" className="flex flex-col items-center gap-3 py-12 text-center">
          <p className="text-sm text-destructive-text">{errorMessage}</p>
          <Button type="button" variant="outline" size="sm" className="gap-1.5" onClick={retry}>
            <RotateCw aria-hidden="true" className="h-3.5 w-3.5" />
            Try again
          </Button>
        </div>
      ) : sessions && sessions.length === 0 ? (
        <div className="flex flex-col items-center gap-3 py-12 text-center">
          <Sun aria-hidden="true" className="h-9 w-9 text-muted-foreground/40" />
          <p className="text-sm font-medium">No sessions today</p>
          <p className="text-xs text-muted-foreground">Your schedule shows what&apos;s coming up next.</p>
          <Button asChild size="sm"><Link to={scheduleHref}>Open your schedule</Link></Button>
        </div>
      ) : sessions && parts ? (
        <>
          {allFinished && (
            <p className="text-sm text-muted-foreground">
              Every session today is finished or cancelled.{" "}
              <Link to={scheduleHref} className="text-link underline underline-offset-2">See what&apos;s next on your schedule</Link>.
            </p>
          )}
          <div className="space-y-5">
            <CompactList sessions={parts.before} timeZone={timeZone} label="Earlier today" />
            <NowLine now={clock} timeZone={timeZone} />
            {parts.main && <MainSessionCard appt={parts.main} timeZone={timeZone} inProgress={parts.inProgress} />}
            <CompactList sessions={parts.after} timeZone={timeZone} label="Later today" />
          </div>
        </>
      ) : null}
    </main>
  );
}
