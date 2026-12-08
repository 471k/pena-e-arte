import { useMemo, type ReactNode } from "react";
import { useSuspensionAwareError } from "@/shared/hooks/useSuspensionAwareError";
import { useNavigate } from "react-router-dom";
import {
  AlertTriangle, Banknote, CalendarDays, ChevronRight,
  LayoutDashboard, RotateCw, Zap,
} from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Separator } from "@/shared/components/ui/separator";
import { cn } from "@/shared/utils/cn";
import { useGetSubscriptionQuery } from "@/features/billing/billingApi";
import { useGetAppointmentsQuery, useGetOwnerExceptionsQuery } from "@/features/appointments/appointmentsApi";
import { useGetArtistsQuery } from "@/features/artists/artistsApi";
import { AppointmentStatusBadge } from "@/features/appointments/components/AppointmentStatusBadge";
import type { SubscriptionResponse } from "@/features/billing/billing.types";
import type { AppointmentResponse } from "@/features/appointments/appointment.types";
import type { ArtistResponse } from "@/features/artists/artistsApi";
import { SetupChecklist } from "./SetupChecklist";
import { OwnerExceptions } from "./OwnerExceptions";
import { OwnerBookingCapCallout } from "@/features/billing/components/BookingCapCallout";
import { OwnerExceptionKind } from "../dashboard.types";
import { useStudioZone } from "@/features/studios/useStudioZone";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import { addWallDays, studioMidnight, studioWallDate } from "@/shared/utils/studioDay";

// ── helpers ────────────────────────────────────────────────────────────────

// "Today" and "this week" are the studio's days, not the viewer's (S01): an owner checking from another
// zone sees the studio's today, and a day that crosses a clock change is still exactly that day.
function studioRanges(now: Date, timeZone: string): { todayStart: Date; tomorrow: Date; weekEnd: Date } {
  const today = studioWallDate(now, timeZone);
  return {
    todayStart: studioMidnight(today, timeZone),
    tomorrow:   studioMidnight(addWallDays(today, 1), timeZone),
    weekEnd:    studioMidnight(addWallDays(today, 7), timeZone),
  };
}

function daysUntil(iso: string): number {
  return Math.max(0, Math.ceil((new Date(iso).getTime() - Date.now()) / 86_400_000));
}

// ── subscription banner ───────────────────────────────────────────────────

interface BannerConfig {
  bg:    string;
  icon:  ReactNode;
  text:  string;
  cta:   string;
  href:  string;
}

// Must match SubscriptionStatus JSON output from backend
// eslint-disable-next-line react-refresh/only-export-components
export function bannerConfig(sub: SubscriptionResponse): BannerConfig | null {
  switch (sub.status) {
    case "Trialing":
      return {
        bg:   "border-blue-500/30 bg-blue-500/10 text-blue-700 dark:text-blue-300",
        icon: <Zap className="h-4 w-4 shrink-0" />,
        text: `Trial ends in ${daysUntil(sub.trialExpiresAt ?? sub.currentPeriodEnd)} day${daysUntil(sub.trialExpiresAt ?? sub.currentPeriodEnd) !== 1 ? "s" : ""}.`,
        cta:  "Subscribe",
        href: "/billing/subscribe",
      };
    case "GracePeriod":
      return {
        bg:   "border-amber-500/30 bg-amber-500/10 text-amber-800 dark:text-amber-400",
        icon: <AlertTriangle className="h-4 w-4 shrink-0" />,
        text: `Trial expired — read-only mode. ${daysUntil(sub.gracePeriodEnd)} day${daysUntil(sub.gracePeriodEnd) !== 1 ? "s" : ""} left.`,
        cta:  "Subscribe now",
        href: "/billing/subscribe",
      };
    case "PastDue":
      return {
        bg:   "border-red-500/30 bg-red-500/10 text-red-700 dark:text-red-400",
        icon: <AlertTriangle className="h-4 w-4 shrink-0" />,
        text: "Last payment failed. Studio access may be restricted.",
        cta:  "Update billing",
        href: "/billing",
      };
    case "Cancelled":
      return {
        bg:   "border-red-500/30 bg-red-500/10 text-red-700 dark:text-red-400",
        icon: <AlertTriangle className="h-4 w-4 shrink-0" />,
        text: "Subscription cancelled.",
        cta:  "Reactivate",
        href: "/billing/subscribe",
      };
    default:
      return null;
  }
}

function SubscriptionBanner({ sub }: { sub: SubscriptionResponse }) {
  const navigate = useNavigate();
  const cfg = bannerConfig(sub);
  if (!cfg) return null;

  return (
    <div className={cn("flex items-center gap-3 rounded-lg border px-4 py-3 text-sm", cfg.bg)}>
      {cfg.icon}
      <span className="flex-1">{cfg.text}</span>
      <Button
        size="sm"
        variant="outline"
        className="h-7 shrink-0 border-current bg-transparent text-inherit hover:bg-current/10"
        onClick={() => navigate(cfg.href)}
      >
        {cfg.cta}
      </Button>
    </div>
  );
}

// ── today's schedule ──────────────────────────────────────────────────────

function artistName(artistId: string | null, artists: ArtistResponse[]): string {
  if (artistId === null) return "Unassigned";
  const a = artists.find((x) => x.id === artistId);
  return a ? `${a.firstName} ${a.lastName}` : "—";
}

function AppointmentRowSkeleton() {
  return (
    <div
      className="flex items-center gap-3 py-2"
      data-testid="appointment-skeleton"
      aria-hidden="true"
    >
      <Skeleton className="h-8 w-8 rounded-full" />
      <div className="flex-1 space-y-1">
        <Skeleton className="h-3 w-1/3" />
        <Skeleton className="h-3 w-1/2" />
      </div>
      <Skeleton className="h-5 w-16 rounded-full" />
    </div>
  );
}

function TodayRow({ appt, artists }: { appt: AppointmentResponse; artists: ArtistResponse[] }) {
  const { zone } = useStudioZone();
  return (
    <div className="flex items-center justify-between py-2.5 gap-4">
      <div className="flex items-center gap-3 min-w-0">
        <span className="text-sm font-medium tabular-nums shrink-0">
          {formatStudioTime(appt.date, { hour: "2-digit", minute: "2-digit" }, zone)}
        </span>
        <AppointmentStatusBadge status={appt.status} />
      </div>
      <span className="text-xs text-muted-foreground truncate">
        {artistName(appt.artistId, artists)}
      </span>
    </div>
  );
}

function TodaySection({
  appointments,
  artists,
  isLoading,
  isError,
  onRetry,
}: {
  appointments: AppointmentResponse[] | undefined;
  artists:      ArtistResponse[];
  isLoading:    boolean;
  isError:      boolean;
  onRetry:      () => void;
}) {
  const navigate = useNavigate();
  const errorMessage = useSuspensionAwareError(isError, "Failed to load appointments.");

  return (
    <Card>
      <CardContent className="p-0">
        <div className="flex flex-wrap items-center justify-between gap-y-1 px-4 pt-4 pb-2">
          <div className="flex items-center gap-2">
            <CalendarDays className="h-4 w-4 text-muted-foreground" />
            <span className="text-sm font-medium">Today</span>
            {appointments && appointments.length > 0 && (
              <span className="text-xs text-muted-foreground">
                {appointments.length} appointment{appointments.length !== 1 ? "s" : ""}
              </span>
            )}
          </div>
          <Button
            variant="link"
            size="sm"
            className="h-7 text-xs px-2 gap-1"
            onClick={() => navigate("/schedule")}
          >
            View schedule
            <ChevronRight className="h-3 w-3" />
          </Button>
        </div>

        <div className="px-4 pb-4">
          {isLoading && (
            <div className="space-y-2" aria-label="Loading appointments">
              <AppointmentRowSkeleton />
              <AppointmentRowSkeleton />
              <AppointmentRowSkeleton />
            </div>
          )}

          {errorMessage && (
            <div className="flex flex-wrap items-center gap-2 py-4" role="alert">
              <p className="text-sm text-destructive-text">{errorMessage}</p>
              <Button type="button" variant="outline" size="sm" className="gap-1.5" onClick={onRetry}>
                <RotateCw aria-hidden="true" className="h-3.5 w-3.5" />
                Try again
              </Button>
            </div>
          )}

          {!isLoading && !isError && appointments?.length === 0 && (
            <div className="py-6 flex flex-col items-center gap-3 text-center">
              <p className="text-sm text-muted-foreground">No appointments today.</p>
              <div className="flex gap-2">
                <Button size="sm" onClick={() => navigate("/schedule")}>
                  Book Appointment
                </Button>
                <Button variant="ghost" size="sm" onClick={() => navigate("/schedule")}>
                  View this week →
                </Button>
              </div>
            </div>
          )}

          {!isLoading && !isError && appointments && appointments.length > 0 && (
            <div>
              {appointments.map((a, i) => (
                <div key={a.id}>
                  {i > 0 && <Separator />}
                  <TodayRow appt={a} artists={artists} />
                </div>
              ))}
            </div>
          )}
        </div>
      </CardContent>
    </Card>
  );
}

// ── stat card ─────────────────────────────────────────────────────────────

interface StatCardProps {
  label:     string;
  /** null when the count couldn't be worked out: shown as unavailable, never as 0. */
  value:     number | null;
  icon:      ReactNode;
  isLoading: boolean;
  testId?:   string;
}

function StatCard({ label, value, icon, isLoading, testId }: StatCardProps) {
  return (
    <div
      className="rounded-xl border border-border bg-card p-4 flex flex-col gap-1"
      data-testid={testId}
    >
      {/* The icon sits on the label's FIRST line. A long label ("Unpaid deposits (7 days)") wraps in a third-width
          card on a phone: with flex items-center the icon was centred between the lines and squeezed to 0-7px wide.
          Floated, it keeps its size and shares the first line with the first word, and the lines below use the
          card's full width, so the row needs no more room than before. Its box is one text-xs line tall (h-4), so
          it is centred on that line at any text size. Where no word fits beside it (a 320px phone), the label
          starts on the line below it. */}
      <div className="text-xs font-medium text-muted-foreground">
        <span className="float-left mr-1.5 flex h-4 items-center" aria-hidden="true">{icon}</span>
        {label}
      </div>
      {isLoading ? (
        <Skeleton className="h-8 w-12 mt-1" />
      ) : (
        value === null
          ? <span className="text-3xl font-bold tabular-nums text-muted-foreground" aria-label="Unavailable" title="Couldn't be loaded">—</span>
          : <span className="text-3xl font-bold tabular-nums">{value}</span>
      )}
    </div>
  );
}

// ── page ──────────────────────────────────────────────────────────────────

export function DashboardPage() {
  const navigate    = useNavigate();
  const today       = useMemo(() => new Date(), []);
  const { zone, retry: retryZone } = useStudioZone();
  const ranges      = useMemo(
    () => (zone.status === "ready" ? studioRanges(today, zone.timeZone) : null), [today, zone]);

  const { data: sub } = useGetSubscriptionQuery();
  const {
    data:      todayAppts,
    isLoading: apptsLoading,
    isError:   apptsError,
    refetch:   refetchToday,
  } = useGetAppointmentsQuery({
    from: ranges?.todayStart.toISOString() ?? "",
    to:   ranges?.tomorrow.toISOString() ?? "",
  }, { skip: ranges === null });
  const {
    data:      weekAppts,
    isLoading: weekLoading,
    isError:   weekError,
  } = useGetAppointmentsQuery({
    from: ranges?.todayStart.toISOString() ?? "",
    to:   ranges?.weekEnd.toISOString() ?? "",
  }, { skip: ranges === null });
  // Until the studio's zone is known there is no "today" to ask for; if it can't be read, that is an error,
  // never an empty day or a zero count.
  const loadingAppts     = zone.status === "loading" || apptsLoading;
  const loadingWeekAppts = zone.status === "loading" || weekLoading;
  const apptError        = zone.status === "error" || apptsError;
  const { data: artists = [] } = useGetArtistsQuery(undefined);

  // The server's count of unpaid deposits in the next 7 days (E05a), the same number as the "Deposits
  // not paid" group below, rather than a second derivation of deposit state here that could disagree
  // with it. Cash promises are left out (they're "Cash to confirm"), so this is not everything owed,
  // and the label names the window and the unpaid-only sense so it can't read as a total.
  const { data: exceptions, isLoading: loadingExceptions } = useGetOwnerExceptionsQuery();
  const depositsDue =
    (exceptions && Array.isArray(exceptions.groups) ? exceptions.groups : [])
      .find((g) => g.kind === OwnerExceptionKind.UnpaidDeposit)?.total ?? 0;
  const depositWindowDays = exceptions?.windowDays ?? 7;

  return (
    <div className="min-h-screen bg-background">
      {/* The date sits under the title, not beside the button: on a 390px phone the three in one row
          made "Dashboard" touch the button and wrapped the date to three lines. The row wraps only when the
          title block would drop under 7rem (200% text on a phone): the button then takes its own line and its
          label may wrap, instead of running 100px off a 320px screen. */}
      <div className="flex flex-wrap items-center justify-between gap-3 px-4 sm:px-6 py-3 border-b bg-background">
        <div className="flex items-center gap-2 basis-0 grow min-w-[min(7rem,100%)]">
          <LayoutDashboard className="h-5 w-5 shrink-0" />
          <div className="min-w-0">
            <span className="block font-semibold tracking-tight truncate">Dashboard</span>
            <span className="block text-xs text-muted-foreground truncate" data-testid="dashboard-date">{formatStudioTime(today, { weekday: "long", day: "numeric", month: "long" }, zone)}</span>
          </div>
        </div>
        <Button size="sm" wrapLabel className="shrink-0" onClick={() => navigate("/schedule")}>
          + Book Appointment
        </Button>
      </div>

      <main className="max-w-2xl mx-auto px-4 py-6 space-y-4">
        {sub && <SubscriptionBanner sub={sub} />}
        {/* W4 (R8): over a capped plan's monthly bookings, the requests were kept; nudge to upgrade. */}
        <OwnerBookingCapCallout />
        {/* Includes "Add your services" (C04): one source with the server, which replaced 6d's separate notice. */}
        <SetupChecklist />

        {/* E05a (O01): what needs a decision comes first; the counts and today's list follow. */}
        <OwnerExceptions />

        {/* KPI stat cards: as many columns as fit at 5.5rem each. At 100% text that is three on a 320px phone,
            as before; at 200% text the cards stack instead of shrinking to 69px with 3px for their label. */}
        <div className="grid grid-cols-[repeat(auto-fit,minmax(min(100%,5.5rem),1fr))] gap-3">
          <StatCard
            label="Today"
            value={apptError ? null : todayAppts?.length ?? 0}
            icon={<CalendarDays className="h-3.5 w-3.5" />}
            isLoading={loadingAppts}
            testId="stat-today"
          />
          <StatCard
            label="This Week"
            value={zone.status === "error" || weekError ? null : weekAppts?.length ?? 0}
            icon={<CalendarDays className="h-3.5 w-3.5" />}
            isLoading={loadingWeekAppts}
            testId="stat-week"
          />
          <StatCard
            label={`Unpaid deposits (${depositWindowDays} days)`}
            value={depositsDue}
            icon={<Banknote className="h-3.5 w-3.5" />}
            isLoading={loadingExceptions}
            testId="stat-deposits"
          />
        </div>

        <TodaySection
          appointments={todayAppts}
          artists={artists}
          isLoading={loadingAppts}
          isError={apptError}
          onRetry={zone.status === "error" ? retryZone : () => void refetchToday()}
        />
      </main>
    </div>
  );
}
