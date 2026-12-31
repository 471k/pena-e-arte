import { useMemo, useState } from "react";
import { Link, useNavigate, useSearchParams } from "react-router-dom";
import { toast } from "sonner";
import { useSuspensionAwareError } from "@/shared/hooks/useSuspensionAwareError";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { CalendarClock, CalendarDays, ChevronLeft, ChevronRight, Download, MessageSquarePlus, PenLine, Plus, RotateCw } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { SubscriptionGatedButton } from "@/shared/components/SubscriptionGatedButton";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { useAppSelector } from "@/app/hooks";
import { Role } from "@/shared/types/roles";
import { downloadAuthenticatedFile } from "@/shared/utils/downloadAuthenticatedFile";
import { useGetAppointmentsQuery } from "../appointmentsApi";
import { useGetMyArtistQuery } from "@/features/artists/artistsApi";
import { AppointmentCard } from "./AppointmentCard";
import { ReminderDialog } from "@/features/reminders/components/ReminderDialog";
import { ARTIST_MODE_PARAM, resolveScheduleScope, withArtistFilter } from "../scheduleScope";
import { staffBookingPath } from "../staffBookingLink";
import { ScheduleScopeBar } from "./ScheduleScopeBar";
import { useStudioZone } from "@/features/studios/useStudioZone";
import {
  addWallDays, formatWallDate, sameWallDate, studioMidnight, studioWallDate, studioWeekStart,
} from "@/shared/utils/studioDay";

function SchedulePageSkeleton() {
  return (
    <main className="max-w-3xl mx-auto px-4 py-6 space-y-8" aria-label="Loading schedule">
      {Array.from({ length: 3 }).map((_, i) => (
        <div key={i} className="space-y-2">
          <Skeleton className="h-4 w-20" />
          <Skeleton className="h-14 w-full rounded-lg" />
          {i === 0 && <Skeleton className="h-14 w-full rounded-lg" />}
        </div>
      ))}
    </main>
  );
}

// The week, its days and "today" are the studio's (S01): Monday-to-Monday on the studio's wall calendar,
// turned into instants only through its zone. A viewer in another zone sees the studio's days, and a
// week with a clock change is 167 or 169 hours long instead of shifting every later day by an hour.

const DAY_NAMES = ["Mon", "Tue", "Wed", "Thu", "Fri", "Sat", "Sun"];

export function SchedulePage() {
  useDocumentMeta({ title: "Schedule — TattooOS", canonical: "/schedule" });

  // Weeks away from the studio's current week (0 = this week); a number, so it means the same thing
  // before and after the studio's zone has loaded.
  const [weekOffset, setWeekOffset] = useState(0);
  const now = useMemo(() => new Date(), []);
  const { zone, retry: retryZone } = useStudioZone();
  const [quickReminderOpen, setQuickReminderOpen] = useState(false);
  const navigate = useNavigate();
  const { role, token, tenantId } = useAppSelector((s) => s.auth);
  // Whose appointments this is (E05c, O03; see scheduleScope.ts). `?artistId=` is an owner's own
  // artist view, reached from OwnerLayout's artist-mode nav: just their own appointments, the scoping a
  // real artist caller already gets (GetAppointmentsHandler forces an artist's own id regardless of
  // the param). `?artist=` is an owner's or admin's filter to one artist. Both reach the server as
  // `artistId`; the scope bar says which is in force.
  const [searchParams, setSearchParams] = useSearchParams();
  // Artist mode needs `?artistId=` to be the owner's own artist id, so an owner arriving with one is
  // checked against /artists/me (OwnerLayout has usually fetched it already). No artist profile (404)
  // or a different id gives the plain owner view.
  const checksOwnArtist = role === Role.Owner && !!searchParams.get(ARTIST_MODE_PARAM);
  const { data: myArtist, isLoading: myArtistLoading } = useGetMyArtistQuery(undefined, { skip: !checksOwnArtist });
  const ownArtistPending = checksOwnArtist && myArtistLoading;
  const { scope, requestArtistId, isOwnerInArtistMode } = resolveScheduleScope(role, searchParams, myArtist?.id);
  const artistId = isOwnerInArtistMode ? requestArtistId : undefined;
  // Raw-contact reminders need an ArtistId. The backend infers it for an artist caller; an owner
  // has to name one. An owner in their own Artist view carries it in the URL (`?artistId=`), so
  // they get the button and the dialog sends that id. Filtering the studio schedule to an artist
  // is not acting as that artist, so the owner's filter never turns the button on (it would send
  // reminders in another artist's name).
  const canQuickRemind = role === Role.Artist || isOwnerInArtistMode;
  const canExport = role === Role.Owner || role === Role.Admin;
  const canFilter = (role === Role.Owner || role === Role.Admin) && !isOwnerInArtistMode;
  const isFiltered = scope.kind === "artist";

  function handleFilterChange(next: string | null) {
    setSearchParams(withArtistFilter(searchParams, next));
  }
  const [exporting, setExporting] = useState(false);

  async function handleExportCsv() {
    setExporting(true);
    try {
      await downloadAuthenticatedFile("appointments/export.csv", "appointments.csv", token, tenantId);
    } catch {
      toast.error("Couldn't export appointments. Please try again.");
    } finally {
      setExporting(false);
    }
  }

  const week = useMemo(() => {
    if (zone.status !== "ready") return null;
    const tz = zone.timeZone;
    const start = addWallDays(studioWeekStart(now, tz), weekOffset * 7);
    return {
      tz,
      start,
      days:  Array.from({ length: 7 }, (_, i) => addWallDays(start, i)),
      from:  studioMidnight(start, tz),
      to:    studioMidnight(addWallDays(start, 7), tz),
      today: studioWallDate(now, tz),
    };
  }, [zone, now, weekOffset]);

  const { data: appointments, isLoading: apptsLoading, isError: apptsError } = useGetAppointmentsQuery({
    from: week?.from.toISOString() ?? "",
    to:   week?.to.toISOString() ?? "",
    artistId: requestArtistId,
  }, { skip: ownArtistPending || week === null });
  const isLoading = zone.status === "loading" || apptsLoading;
  const isError = apptsError;

  const errorMessage = useSuspensionAwareError(isError, "Failed to load appointments. Please try again.");

  const weekLabel = week
    ? formatWallDate(week.start, { day: "numeric", month: "short", year: "numeric" }) +
      " – " +
      formatWallDate(week.days[6], { day: "numeric", month: "short", year: "numeric" })
    : "…";

  const isCurrentWeek = weekOffset === 0;
  const days = week?.days ?? [];
  const studioDayOf = (iso: string) => studioWallDate(new Date(iso), week!.tz);

  const weekHasAppointments = days.some((day) =>
    (appointments ?? []).some((a) => sameWallDate(studioDayOf(a.date), day))
  );

  // Until the owner's own artist id is known, neither the scope nor the header's buttons are settled.
  if (ownArtistPending) return <SchedulePageSkeleton />;

  return (
    <div className="min-h-page bg-background">
      {/* Wraps on phones: at 390 px the one-row header pushed "Next week", Today and Export 244 px off-screen.
          Not sticky on a short viewport (short-viewport, max-height 30rem; see index.css): wrapped, it is 137px
          tall under the 56px top bar, and at 400% zoom (320x256) the two left 63px of the viewport, hiding focused
          session actions under them (WCAG 2.4.11). A portrait phone has the height, so it stays pinned there. */}
      <header className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 px-4 sm:px-6 py-3 border-b bg-background sticky short-viewport:relative top-[var(--shell-top,0px)] z-10">
        <div className="flex items-center gap-2">
          <PenLine className="h-5 w-5" />
          <span className="font-semibold tracking-tight">Schedule</span>
        </div>

        <div className="flex flex-wrap items-center gap-1">
          {/* Takes along whose schedule this is and the week on screen; a week that is over has no open times. */}
          <SubscriptionGatedButton
            size="sm"
            wrapLabel
            className="mr-1 gap-1.5 text-xs"
            onClick={() => navigate(staffBookingPath({
              artistId: requestArtistId,
              date: week && weekOffset > 0 ? week.start : undefined,
            }))}
          >
            <Plus className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
            New appointment
          </SubscriptionGatedButton>

          <div className="flex items-center gap-1">
            <Button
              variant="ghost"
              size="icon"
              onClick={() => setWeekOffset((w) => w - 1)}
              aria-label="Previous week"
            >
              <ChevronLeft className="h-4 w-4" />
            </Button>

            <div className="flex items-center gap-1.5 text-sm px-2 sm:min-w-[230px] justify-center">
              <CalendarDays className="h-4 w-4 text-muted-foreground shrink-0" />
              <span>{weekLabel}</span>
            </div>

            <Button
              variant="ghost"
              size="icon"
              onClick={() => setWeekOffset((w) => w + 1)}
              aria-label="Next week"
            >
              <ChevronRight className="h-4 w-4" />
            </Button>
          </div>

          <Button
            variant="outline"
            size="sm"
            className="ml-2 text-xs"
            disabled={isCurrentWeek}
            onClick={() => setWeekOffset(0)}
          >
            Today
          </Button>

          {canQuickRemind && (
            <Button
              variant="ghost"
              size="icon"
              className="ml-1"
              onClick={() => setQuickReminderOpen(true)}
              aria-label="Quick reminder"
            >
              <MessageSquarePlus className="h-4 w-4" />
            </Button>
          )}

          {/* E04c (A06): working hours and time off, one step from the schedule. Shown to whoever has
              their own artist row here: an artist, or an owner in their own artist view. */}
          {canQuickRemind && (
            <Button asChild variant="outline" size="sm" className="ml-2 text-xs gap-1.5">
              <Link
                to={isOwnerInArtistMode ? `/schedule/availability?artistId=${encodeURIComponent(artistId ?? "")}` : "/schedule/availability"}
                data-tour="artist-availability-link"
              >
                <CalendarClock className="h-3.5 w-3.5" aria-hidden="true" />
                Availability
              </Link>
            </Button>
          )}

          {canExport && (
            <Button
              variant="outline"
              size="sm"
              className="ml-2 text-xs gap-1.5"
              onClick={handleExportCsv}
              disabled={exporting}
            >
              <Download className="h-3.5 w-3.5" />
              {/* The export has no artist filter: say so rather than let a filtered view imply one. */}
              {isFiltered ? "Export CSV (all artists)" : "Export CSV"}
            </Button>
          )}
        </div>
      </header>

      <ScheduleScopeBar
        scope={scope}
        isOwnerInArtistMode={isOwnerInArtistMode}
        canFilter={canFilter}
        linkUnassignedToDashboard={role === Role.Owner}
        onFilterChange={handleFilterChange}
      />

      {isLoading ? (
        <SchedulePageSkeleton />
      ) : (
        <main className="max-w-3xl mx-auto px-4 py-6 space-y-8">
          {zone.status === "error" && (
            <div className="flex flex-col items-center gap-3 py-16 text-center" role="alert">
              <p className="text-sm text-destructive-text">
                Couldn&apos;t load the studio&apos;s time zone, so the schedule can&apos;t be laid out by day.
              </p>
              <Button type="button" variant="outline" size="sm" className="gap-1.5" onClick={retryZone}>
                <RotateCw aria-hidden="true" className="h-3.5 w-3.5" />
                Try again
              </Button>
            </div>
          )}

          {errorMessage && (
            <p className="text-center text-sm text-destructive-text py-16" role="alert">
              {errorMessage}
            </p>
          )}

          {week && !isError && !weekHasAppointments && appointments !== undefined && (
            <div className="flex flex-col items-center gap-3 py-16 text-center">
              <CalendarDays className="h-9 w-9 text-muted-foreground/40" />
              <p className="text-sm font-medium">No appointments this week</p>
              <p className="text-xs text-muted-foreground">
                Use the arrows to navigate to a different week.
              </p>
            </div>
          )}

          {week && !isError && weekHasAppointments && days.map((day, i) => {
            const isToday = sameWallDate(day, week.today);
            const dayAppointments = (appointments ?? [])
              .filter((a) => sameWallDate(studioDayOf(a.date), day))
              .sort((a, b) => new Date(a.date).getTime() - new Date(b.date).getTime());

            return (
              <section key={`${day.year}-${day.month}-${day.day}`}>
                <div className="flex items-center gap-2 mb-3">
                  <span className={`text-sm font-semibold ${isToday ? "text-link" : "text-foreground"}`}>
                    {DAY_NAMES[i]}
                  </span>
                  <span className={`text-sm ${isToday ? "text-link" : "text-muted-foreground"}`}>
                    {formatWallDate(day, { day: "numeric", month: "short" })}
                  </span>
                  {isToday && (
                    <span className="text-xs bg-primary text-primary-foreground rounded-full px-2 py-0.5 font-medium">
                      Today
                    </span>
                  )}
                  {dayAppointments.length > 0 && (
                    <span className="ml-auto text-xs text-muted-foreground">
                      {dayAppointments.length} appointment{dayAppointments.length !== 1 ? "s" : ""}
                    </span>
                  )}
                </div>

                {dayAppointments.length === 0 ? (
                  <p className="text-xs text-muted-foreground pl-1">No appointments</p>
                ) : (
                  <div className="space-y-2">
                    {dayAppointments.map((appt) => (
                      // Whose session each one is, only when the view spans several artists.
                      <AppointmentCard key={appt.id} appointment={appt} showArtist={scope.kind === "studio"} />
                    ))}
                  </div>
                )}
              </section>
            );
          })}
        </main>
      )}

      <ReminderDialog
        open={quickReminderOpen}
        onOpenChange={setQuickReminderOpen}
        artistId={isOwnerInArtistMode ? artistId : undefined}
      />
    </div>
  );
}
