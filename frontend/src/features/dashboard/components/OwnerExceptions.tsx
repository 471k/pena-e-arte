import { useId, useState } from "react";
import { Link } from "react-router-dom";
import { CheckCircle2, ChevronDown, RotateCw } from "lucide-react";
import { Button, buttonVariants } from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { Money } from "@/shared/components/Money";
import { cn } from "@/shared/utils/cn";
import { formatStudioTime, type StudioZone } from "@/shared/utils/formatInStudioTimezone";
import { useSuspensionAwareError } from "@/shared/hooks/useSuspensionAwareError";
import { useGetOwnerExceptionsQuery } from "@/features/appointments/appointmentsApi";
import { useStudioZone } from "@/features/studios/useStudioZone";
import { EmptyState } from "./EmptyState";
import { describeDeposit } from "@/features/payments/depositOutcome";
import { CashDepositConfirmButton } from "@/features/payments/components/CashDepositConfirmButton";
import {
  OwnerExceptionKind,
  type OwnerExceptionGroup,
  type OwnerExceptionItem,
} from "../dashboard.types";

/**
 * "Needs you" (E05a, O01): the owner's home leads with what needs a decision, from GET
 * /dashboard/exceptions. Every count is the server's real count. Groups arrive in the server's fixed
 * order by consequence (cash to confirm last) and only when they have something in them; nothing at
 * all is the good state and says so. Cash isn't hidden by sitting last: each promise on a past session
 * says how long ago the session was, and promises older than a week are marked.
 *
 * REDESIGN-INK P3 changed how it looks only: no card, each group's title on the left and its items on the right once
 * the column is 32rem wide (a container query, so it holds beside "This week" and at 200 % text), and every action a
 * 44px button. Data, order, counts and actions are as before.
 */

/** How many items each group shows before the rest go behind "Show more". */
export const VISIBLE_PER_GROUP = 3;

/** A cash promise still unconfirmed this many days after its session is marked as aged. */
export const CASH_PROMISE_AGED_DAYS = 7;

const DAY_MS = 24 * 60 * 60 * 1000;

/**
 * Whole days since the session, measured against the server's clock (generatedAt), or null when the
 * session hasn't happened yet: a promise for a future session isn't outstanding, it's just early.
 */
function daysSinceSession(appointmentDate: string, generatedAt: string): number | null {
  const elapsed = new Date(generatedAt).getTime() - new Date(appointmentDate).getTime();
  return elapsed < 0 ? null : Math.floor(elapsed / DAY_MS);
}

function describeAge(days: number): string {
  if (days === 0) return "Session was less than a day ago";
  return `Session was ${days} ${days === 1 ? "day" : "days"} ago`;
}

interface GroupCopy {
  title:    (windowDays: number) => string;
  /** Where the owner sees the whole list when there are more than the server sent. */
  moreHref: string;
  moreLabel: string;
}

const COPY: Record<OwnerExceptionKind, GroupCopy> = {
  [OwnerExceptionKind.Unassigned]: {
    title: () => "Requests with no artist",
    moreHref: "/schedule", moreLabel: "the schedule",
  },
  [OwnerExceptionKind.AwaitingConfirmation]: {
    title: () => "Waiting for confirmation",
    moreHref: "/schedule", moreLabel: "the schedule",
  },
  [OwnerExceptionKind.CashToConfirm]: {
    title: () => "Cash to confirm",
    moreHref: "/payments", moreLabel: "Payments",
  },
  [OwnerExceptionKind.UnpaidDeposit]: {
    title: (d) => `Deposits not paid (next ${d} days)`,
    moreHref: "/schedule", moreLabel: "the schedule",
  },
  [OwnerExceptionKind.Preparation]: {
    title: (d) => `Not ready yet (next ${d} days)`,
    moreHref: "/schedule", moreLabel: "the schedule",
  },
};

// S01: the studio's zone or a pending mark; the exceptions and the studio load separately.
function formatWhen(iso: string, zone: StudioZone): string {
  return formatStudioTime(iso, {
    weekday: "short", day: "numeric", month: "short", hour: "2-digit", minute: "2-digit",
  }, zone);
}

/** The line under the client's name that says what the decision is about. */
function Detail({ kind, item, generatedAt }: { kind: OwnerExceptionKind; item: OwnerExceptionItem; generatedAt: string }) {
  if (kind === OwnerExceptionKind.Preparation && item.readiness) {
    return (
      <span className="text-warning-text">
        Preparation: {item.readiness.satisfied} of {item.readiness.required} done
      </span>
    );
  }
  if (item.deposit) {
    const d = item.deposit;
    return (
      <span>
        Deposit <Money amount={d.amount} currency={d.currency} frozen={d.payment} />
        {" · "}
        {d.payment ? describeDeposit(d.payment).ownerDetail : "No payment started yet"}
        {kind === OwnerExceptionKind.CashToConfirm && <PromiseAge item={item} generatedAt={generatedAt} />}
      </span>
    );
  }
  return <span>{item.artistName ?? "No artist assigned"}</span>;
}

function PromiseAge({ item, generatedAt }: { item: OwnerExceptionItem; generatedAt: string }) {
  const days = daysSinceSession(item.appointmentDate, generatedAt);
  if (days === null) return null;
  const aged = days >= CASH_PROMISE_AGED_DAYS;
  return (
    <>
      {" · "}
      <span className={cn(aged && "text-warning-text font-medium")} data-testid="cash-promise-age" data-aged={aged}>
        {describeAge(days)}
      </span>
    </>
  );
}

function Action({ kind, item }: { kind: OwnerExceptionKind; item: OwnerExceptionItem }) {
  if (kind === OwnerExceptionKind.CashToConfirm && item.deposit?.payment) {
    const p = item.deposit.payment;
    return (
      <CashDepositConfirmButton
        paymentId={p.id}
        clientName={item.clientName}
        amount={p.amount}
        currency={p.currency}
      />
    );
  }
  const label = kind === OwnerExceptionKind.Unassigned ? "Assign"
    : kind === OwnerExceptionKind.AwaitingConfirmation ? "Review"
    : "Open";
  return (
    <Link
      to={`/appointments/${item.appointmentId}`}
      className={cn(buttonVariants({ variant: "outline" }), "min-h-11 shrink-0 px-4")}
      aria-label={`${label}: ${item.clientName}'s booking`}
    >
      {label}
    </Link>
  );
}

interface ItemRowProps {
  kind:        OwnerExceptionKind;
  item:        OwnerExceptionItem;
  zone:        StudioZone;
  generatedAt: string;
}

function ItemRow({ kind, item, zone, generatedAt }: ItemRowProps) {
  return (
    <li className="flex flex-wrap items-center justify-between gap-x-4 gap-y-2 py-2.5">
      <div className="min-w-0 space-y-0.5">
        <p className="text-sm break-words">
          <span className="font-medium tabular-nums">{formatWhen(item.appointmentDate, zone)}</span>
          {" · "}
          <span className="font-medium">{item.clientName}</span>
        </p>
        <p className="text-xs text-muted-foreground break-words">
          <Detail kind={kind} item={item} generatedAt={generatedAt} />
        </p>
      </div>
      {/* The cash button is the payments feature's own; this only makes its target 44px here. */}
      <div className="shrink-0 [&_button]:min-h-11">
        <Action kind={kind} item={item} />
      </div>
    </li>
  );
}

/**
 * How many listed cash promises are a week or more past their session. Items come oldest session
 * first, so when every listed one is aged and the server holds more, there may be more aged ones.
 */
function AgedCashNote({ group, generatedAt }: { group: OwnerExceptionGroup; generatedAt: string }) {
  const aged = group.items.filter((i) => {
    const days = daysSinceSession(i.appointmentDate, generatedAt);
    return days !== null && days >= CASH_PROMISE_AGED_DAYS;
  }).length;
  if (aged === 0) return null;
  const atLeast = aged === group.items.length && group.total > group.items.length;
  return (
    <p className="text-xs text-warning-text" data-testid="cash-aged-note">
      {atLeast ? "At least " : ""}{aged} still unconfirmed a week or more after the session
    </p>
  );
}

interface GroupProps {
  group:       OwnerExceptionGroup;
  windowDays:  number;
  zone:        StudioZone;
  generatedAt: string;
}

function Group({ group, windowDays, zone, generatedAt }: GroupProps) {
  const [open, setOpen] = useState(false);
  const headingId = useId();
  const regionId = useId();
  const copy = COPY[group.kind];
  const visible = group.items.slice(0, VISIBLE_PER_GROUP);
  const rest = group.items.slice(VISIBLE_PER_GROUP);
  const notSent = group.total - group.items.length;

  return (
    <section
      aria-labelledby={headingId}
      data-testid={`exception-group-${group.kind}`}
      className="grid gap-x-6 gap-y-1 py-4 @lg:grid-cols-[10rem_minmax(0,1fr)]"
    >
      <h3 id={headingId} className="pt-2.5 font-medium [overflow-wrap:anywhere]">
        {copy.title(windowDays)} <span className="text-muted-foreground font-normal tabular-nums">({group.total})</span>
      </h3>
      <div className="min-w-0">
      {group.kind === OwnerExceptionKind.CashToConfirm && <AgedCashNote group={group} generatedAt={generatedAt} />}
      <ul className="divide-y divide-border">
        {visible.map((item, i) => (
          <ItemRow key={`${item.appointmentId}-${i}`} kind={group.kind} item={item} zone={zone} generatedAt={generatedAt} />
        ))}
      </ul>
      {rest.length > 0 && (
        <>
          <button
            type="button"
            className="mt-1 flex items-center gap-1 text-xs text-link underline underline-offset-2"
            aria-expanded={open}
            aria-controls={regionId}
            onClick={() => setOpen((v) => !v)}
          >
            {open ? "Show fewer" : `Show ${rest.length} more`}
            <ChevronDown className={cn("h-3 w-3 transition-transform", open && "rotate-180")} aria-hidden="true" />
          </button>
          {/* `hidden` while collapsed, so nothing inside is focusable or announced (E04c's pattern). */}
          <ul id={regionId} hidden={!open} aria-label={`More: ${copy.title(windowDays)}`} className="divide-y divide-border border-t border-border">
            {rest.map((item, i) => (
              <ItemRow key={`${item.appointmentId}-more-${i}`} kind={group.kind} item={item} zone={zone} generatedAt={generatedAt} />
            ))}
          </ul>
        </>
      )}
      {notSent > 0 && (
        <p className="mt-1 text-xs text-muted-foreground">
          {notSent} more not listed here. See all of them in{" "}
          <Link to={copy.moreHref} className="text-link underline underline-offset-2">{copy.moreLabel}</Link>.
        </p>
      )}
      </div>
    </section>
  );
}

export function OwnerExceptions() {
  // Refetch on every visit to the dashboard: some changes (a client paying, a new booking from the
  // public page) happen without an action in this browser to invalidate the cache.
  const { data, isLoading, isError, refetch, isFetching } =
    useGetOwnerExceptionsQuery(undefined, { refetchOnMountOrArgChange: true });
  const { zone } = useStudioZone();
  // A response without a groups list is treated like a failed read, never as "nothing needs you".
  const malformed = !isLoading && !isError && data !== undefined && !Array.isArray(data.groups);
  const errorMessage = useSuspensionAwareError(isError || malformed, "We couldn't load what needs you.");
  const groups = data && Array.isArray(data.groups) ? data.groups : null;

  return (
    // id="needs-you": the numbers row's "Requests waiting" tile links here (OWNER-DASHBOARD 2.2).
    <section id="needs-you" data-testid="owner-exceptions" aria-labelledby="needs-you-heading" className="@container min-w-0 scroll-mt-20">
        <h2 id="needs-you-heading" className="mb-3 text-2xl font-semibold tracking-tight">Needs you</h2>

        {isLoading && (
          <div className="pb-4 space-y-2" aria-label="Loading what needs you" data-testid="exceptions-loading">
            <Skeleton className="h-4 w-1/2" />
            <Skeleton className="h-4 w-3/4" />
            <Skeleton className="h-4 w-2/3" />
          </div>
        )}

        {!isLoading && errorMessage && (
          <div className="pb-4 flex flex-wrap items-center justify-between gap-3">
            <p className="text-sm text-destructive-text basis-0 grow min-w-[min(8rem,100%)]" role="alert">{errorMessage}</p>
            <Button size="sm" variant="outline" className="min-h-11 gap-1" disabled={isFetching} onClick={() => void refetch()}>
              <RotateCw className="h-3.5 w-3.5" aria-hidden="true" />
              Try again
            </Button>
          </div>
        )}

        {!isLoading && !errorMessage && groups && groups.length === 0 && (
          // The home's one empty-state pattern (OWNER-DASHBOARD 2.5), same words as before.
          <EmptyState
            icon={CheckCircle2}
            testId="exceptions-empty"
            title="Nothing needs you right now"
            description={"Requests with no artist, bookings waiting for confirmation, unpaid deposits, sessions that "
              + "aren't ready and cash to confirm will show up here."}
          />
        )}

        {!isLoading && !errorMessage && data && groups && groups.length > 0 && (
          <div className="divide-y divide-rule border-y border-rule">
            {groups.map((g) => (
              <Group key={g.kind} group={g} windowDays={data.windowDays} zone={zone} generatedAt={data.generatedAt} />
            ))}
          </div>
        )}
    </section>
  );
}
