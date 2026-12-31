import { useMemo, type ReactNode } from "react";
import { useSuspensionAwareError } from "@/shared/hooks/useSuspensionAwareError";
import { useMinuteClock } from "@/shared/hooks/useMinuteClock";
import { useNavigate } from "react-router-dom";
import { AlertTriangle, CalendarX2, RotateCw, Zap } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { SubscriptionGatedButton } from "@/shared/components/SubscriptionGatedButton";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { cn } from "@/shared/utils/cn";
import { useGetPlansQuery, useGetSubscriptionQuery } from "@/features/billing/billingApi";
import { unpaidCashMonth, type UnpaidCashMonth } from "@/features/billing/unpaidCashPlan";
import { useGetAppointmentsQuery, useGetOwnerExceptionsQuery } from "@/features/appointments/appointmentsApi";
import { staffBookingPath } from "@/features/appointments/staffBookingLink";
import { useGetArtistsQuery } from "@/features/artists/artistsApi";
import type { SubscriptionResponse } from "@/features/billing/billing.types";
import { SetupChecklist } from "./SetupChecklist";
import { OwnerExceptions } from "./OwnerExceptions";
import { DayTimeline } from "./DayTimeline";
import { ThisWeek } from "./ThisWeek";
import { NumbersRow } from "./NumbersRow";
import { EmptyState } from "./EmptyState";
import { OwnerBookingCapCallout } from "@/features/billing/components/BookingCapCallout";
import { daySummaryLine } from "../dayTimeline";
import { useStudioZone } from "@/features/studios/useStudioZone";
import { formatStudioTime } from "@/shared/utils/formatInStudioTimezone";
import { addWallDays, studioMidnight, studioWallDate } from "@/shared/utils/studioDay";

// ── helpers ────────────────────────────────────────────────────────────────

// "Today" and "this week" are the studio's days, not the viewer's (S01): an owner checking from another
// zone sees the studio's today, and a day that crosses a clock change is still exactly that day.
function studioRanges(now: Date, timeZone: string): { today: ReturnType<typeof studioWallDate>; todayStart: Date; tomorrow: Date; weekEnd: Date } {
  const today = studioWallDate(now, timeZone);
  return {
    today,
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
export function bannerConfig(
  sub: SubscriptionResponse, unpaidMonth: UnpaidCashMonth | null = null, planName: string | null = null,
): BannerConfig | null {
  switch (sub.status) {
    case "Active":
      // CASH-PLANS: paid in cash or by bank transfer, and the month is over. Nothing is blocked meanwhile.
      return unpaidMonth && {
        bg:   "border-warning-text/30 bg-warning-text/10 text-warning-text",
        icon: <AlertTriangle className="h-4 w-4 shrink-0" />,
        text: planName
          ? `Your ${planName} month has ended. Pay by ${unpaidMonth.payBy} to keep it.`
          : `Your paid month has ended. Pay by ${unpaidMonth.payBy} to keep your plan.`,
        cta:  "Open billing",
        href: "/billing",
      };
    case "Trialing":
      return {
        bg:   "border-info-text/30 bg-info-text/10 text-info-text",
        icon: <Zap className="h-4 w-4 shrink-0" />,
        text: `Trial ends in ${daysUntil(sub.trialExpiresAt ?? sub.currentPeriodEnd)} day${daysUntil(sub.trialExpiresAt ?? sub.currentPeriodEnd) !== 1 ? "s" : ""}.`,
        cta:  "Subscribe",
        href: "/billing/subscribe",
      };
    case "GracePeriod":
      return {
        bg:   "border-warning-text/30 bg-warning-text/10 text-warning-text",
        icon: <AlertTriangle className="h-4 w-4 shrink-0" />,
        text: `Trial expired — read-only mode. ${daysUntil(sub.gracePeriodEnd)} day${daysUntil(sub.gracePeriodEnd) !== 1 ? "s" : ""} left.`,
        cta:  "Subscribe now",
        href: "/billing/subscribe",
      };
    case "PastDue":
      return {
        bg:   "border-destructive-text/30 bg-destructive-text/10 text-destructive-text",
        icon: <AlertTriangle className="h-4 w-4 shrink-0" />,
        text: "Last payment failed. Studio access may be restricted.",
        cta:  "Update billing",
        href: "/billing",
      };
    case "Cancelled":
      return {
        bg:   "border-destructive-text/30 bg-destructive-text/10 text-destructive-text",
        icon: <AlertTriangle className="h-4 w-4 shrink-0" />,
        text: "Subscription cancelled.",
        cta:  "Reactivate",
        href: "/billing/subscribe",
      };
    default:
      return null;
  }
}

function SubscriptionBanner({ sub, timeZone }: { sub: SubscriptionResponse; timeZone: string | null }) {
  const navigate = useNavigate();
  const unpaidMonth = unpaidCashMonth(sub, timeZone);
  // Only this one banner names the plan.
  const { data: plans } = useGetPlansQuery(undefined, { skip: unpaidMonth === null });
  const cfg = bannerConfig(sub, unpaidMonth, plans?.find((p) => p.id === sub.planId)?.name);
  if (!cfg) return null;

  return (
    // Wraps only where the text and the button no longer fit side by side: 200% text on a phone.
    <div className={cn("flex flex-wrap items-center gap-3 rounded-lg border px-4 py-3 text-sm", cfg.bg)}>
      {cfg.icon}
      <span className="flex-1">{cfg.text}</span>
      <Button wrapLabel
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

// ── today by artist: loading, error, empty ────────────────────────────────

function TimelineSkeleton() {
  return (
    <div className="space-y-3" aria-label="Loading appointments" data-testid="timeline-loading">
      {[0, 1, 2].map((i) => (
        <div key={i} className="flex items-center gap-4" data-testid="appointment-skeleton" aria-hidden="true">
          <Skeleton className="h-4 w-24 shrink-0" />
          <Skeleton className="h-14 flex-1" />
        </div>
      ))}
    </div>
  );
}

// ── page ──────────────────────────────────────────────────────────────────

/**
 * The owner's home (REDESIGN-INK P3): the studio's date and a line on the day, the account notices, today by artist
 * (DayTimeline: lanes, status shapes, the needle at now), then what needs the owner beside this week. Inside the
 * signed-in shell and its After Hours scope: light and dark follow the device.
 */
export function DashboardPage() {
  const navigate    = useNavigate();
  const today       = useMemo(() => new Date(), []);
  const now         = useMinuteClock();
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
    refetch:   refetchWeek,
  } = useGetAppointmentsQuery({
    from: ranges?.todayStart.toISOString() ?? "",
    to:   ranges?.weekEnd.toISOString() ?? "",
  }, { skip: ranges === null });
  // Until the studio's zone is known there is no "today" to ask for; if it can't be read, that is an error,
  // never an empty day or a zero count.
  const loadingAppts     = zone.status === "loading" || apptsLoading;
  const loadingWeekAppts = zone.status === "loading" || weekLoading;
  const apptError        = zone.status === "error" || apptsError;
  const errorMessage     = useSuspensionAwareError(apptError, "Failed to load appointments.");
  const { data: artists = [] } = useGetArtistsQuery(undefined);

  // The numbers row reads Needs you's own response (E05a), so "Deposits due" and "Requests waiting" are the same
  // numbers as its groups. Cash promises are left out of deposits (they're "Cash to confirm").
  const {
    data:      exceptions,
    isLoading: loadingExceptions,
    isError:   exceptionsError,
    refetch:   refetchExceptions,
  } = useGetOwnerExceptionsQuery();

  const showDay = !loadingAppts && !apptError && todayAppts !== undefined && ranges !== null && zone.status === "ready";

  return (
    <div className="min-h-page bg-background">
      {/* OWNER-DASHBOARD 2.1: one 40px gap between sections, 12px from a section's heading to its content. */}
      <main className="mx-auto max-w-7xl space-y-10 px-4 py-6 sm:px-6 page-lg:px-10 page-lg:py-8" data-testid="dashboard-main">
        {/* The date is the page's title; the button drops under it when the two don't fit side by side (a phone, or
            200 % text), so it never runs off a 320px screen. */}
        <header className="flex flex-wrap items-start justify-between gap-x-6 gap-y-4">
          <div className="min-w-[min(14rem,100%)] basis-0 grow">
            <h1
              className="text-[clamp(1.75rem,2.6vw,2.25rem)] font-semibold leading-[1.1] tracking-tight [overflow-wrap:anywhere]"
              data-testid="dashboard-date"
            >
              {formatStudioTime(today, { weekday: "long", day: "numeric", month: "long" }, zone)}
            </h1>
            {showDay && (
              <p className="mt-2 text-lg text-muted-foreground" data-testid="day-summary">{daySummaryLine(todayAppts)}</p>
            )}
          </div>
          <SubscriptionGatedButton wrapLabel className="min-h-11 shrink-0 px-6" onClick={() => navigate(staffBookingPath())}>
            Book an appointment
          </SubscriptionGatedButton>
        </header>

        <NumbersRow
          range={ranges && zone.status === "ready"
            ? { today: ranges.today, todayStart: ranges.todayStart, tomorrow: ranges.tomorrow, timeZone: zone.timeZone }
            : null}
          zoneFailed={zone.status === "error"}
          exceptions={{
            data: exceptions, isLoading: loadingExceptions, isError: exceptionsError, refetch: () => void refetchExceptions(),
          }}
          week={{
            appointments: weekAppts,
            isLoading: loadingWeekAppts,
            isError: weekError,
            refetch: zone.status === "error" ? retryZone : () => void refetchWeek(),
          }}
        />

        {/* Kept, in this order, above the day. `empty:hidden` so no gap is left when none of them has anything to say. */}
        <div className="space-y-4 empty:hidden">
          {sub && <SubscriptionBanner sub={sub} timeZone={zone.status === "ready" ? zone.timeZone : null} />}
          {/* W4 (R8): over a capped plan's monthly bookings, the requests were kept; nudge to upgrade. */}
          <OwnerBookingCapCallout />
          {/* Includes "Add your services" (C04): one source with the server, which replaced 6d's separate notice. */}
          <SetupChecklist />
        </div>

        <section aria-labelledby="today-by-artist">
          <h2 id="today-by-artist" className="mb-3 text-2xl font-semibold tracking-tight">Today by artist</h2>
          {loadingAppts && <TimelineSkeleton />}
          {errorMessage && (
            <div className="flex flex-wrap items-center gap-2 py-4" role="alert">
              <p className="text-sm text-destructive-text">{errorMessage}</p>
              <Button wrapLabel
                type="button" variant="outline" size="sm" className="min-h-11 gap-1.5"
                onClick={zone.status === "error" ? retryZone : () => void refetchToday()}
              >
                <RotateCw aria-hidden="true" className="h-3.5 w-3.5" />
                Try again
              </Button>
            </div>
          )}
          {showDay && todayAppts.length === 0 && (
            // One empty-state pattern (2.5); the page's one primary button stays in the header, so these are outlined.
            <EmptyState
              icon={CalendarX2}
              testId="day-empty"
              title="No appointments today"
              description="Book one yourself, or share your booking page so clients can."
              actions={
                <>
                  <SubscriptionGatedButton wrapLabel variant="outline" className="min-h-10" onClick={() => navigate(staffBookingPath())}>
                    Book an appointment
                  </SubscriptionGatedButton>
                  <Button wrapLabel variant="outline" className="min-h-10" onClick={() => navigate("/schedule")}>View this week</Button>
                </>
              }
            />
          )}
          {showDay && todayAppts.length > 0 && (
            <DayTimeline
              appointments={todayAppts}
              artists={artists}
              day={ranges.today}
              timeZone={zone.timeZone}
              now={now}
            />
          )}
        </section>

        {/* What needs a decision on the left, the week on the right, side by side from 1100px. */}
        <div className="grid gap-10 page-lg:grid-cols-[minmax(0,1fr)_minmax(16rem,22rem)]">
          <OwnerExceptions />
          <ThisWeek
            appointments={weekError ? undefined : weekAppts}
            today={ranges?.today ?? null}
            timeZone={zone.status === "ready" ? zone.timeZone : null}
            isLoading={loadingWeekAppts}
            isError={zone.status === "error" || weekError}
          />
        </div>
      </main>
    </div>
  );
}
