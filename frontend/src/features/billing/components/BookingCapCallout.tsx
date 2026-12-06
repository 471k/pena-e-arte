import { Link } from "react-router-dom";
import { useGetPlanUsageQuery } from "../billingApi";
import type { PlanUsageDimension } from "../billing.types";

/**
 * W4 (R8): a capped plan's booking requests over this month's limit. Clients can always book (the request is kept),
 * so this is a nudge to upgrade, not an error: shown only when the count is OVER the cap. Under or exactly at the cap,
 * or with no cap, it renders nothing. Copy: marketing's K4 (PR-K, 6 Dec; no plan name, Phi's form Q1).
 */
export function BookingCapCallout({ appointments }: { appointments: PlanUsageDimension | undefined }) {
  if (!appointments || appointments.max === null || appointments.current <= appointments.max) return null;

  return (
    <div
      role="status"
      data-testid="booking-cap-callout"
      className="rounded-lg border border-amber-500/30 bg-amber-500/10 px-4 py-3 text-sm text-warning-text dark:text-amber-400"
    >
      <p>
        <span className="font-medium tabular-nums">
          {appointments.current} of {appointments.max}
        </span>{" "}
        booking requests this month. Clients can still book; upgrade for unlimited.
      </p>
      <Link to="/billing/subscribe" className="mt-1 inline-block font-medium underline underline-offset-2">
        Upgrade
      </Link>
    </div>
  );
}

/**
 * The owner home's copy of the callout. It reads the same usage query as the billing page, so nothing new is fetched
 * there. While loading, on an error (owner-only endpoint, a non-critical nudge), or with no plan yet, it shows nothing.
 */
export function OwnerBookingCapCallout() {
  const { data: usage } = useGetPlanUsageQuery();
  return <BookingCapCallout appointments={usage?.appointmentsPerMonth} />;
}
