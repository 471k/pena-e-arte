import { useState } from "react";
import { Link } from "react-router-dom";
import { buttonVariants } from "@/shared/components/ui/button";
import { Money } from "@/shared/components/Money";
import type { MoneyStudio } from "@/shared/hooks/useEurAllRate";
import { cn } from "@/shared/utils/cn";
import { formatSessionLength } from "@/features/appointments/sessionLength";
import type { DepositRuleShape } from "@/features/appointments/depositEstimate";
import type { PublicServiceResponse } from "@/features/services/service.types";
import type { PublicStudioResponse } from "../../publicApi";
import { SectionHeading } from "./SectionHeading";
import { depositBeforeArtist } from "./servicePricing";

const SHOWN_AT_FIRST = 8;

// The button that revealed the rest is gone by then, so focus goes to the first row it revealed. Module-level on
// purpose: a new function on each render would run again and pull the focus back.
function focusOnReveal(row: HTMLLIElement | null): void {
  row?.focus({ preventScroll: true });
}

interface StudioServicesProps {
  studio:   PublicStudioResponse;
  services: PublicServiceResponse[];
  rule:     DepositRuleShape | null;
}

/** What the studio offers. With booking on, each row opens the booking form with that service chosen (S11). */
export function StudioServices({ studio, services, rule }: StudioServicesProps) {
  const [showAll, setShowAll] = useState(false);
  if (services.length === 0) return null;
  const shown = showAll ? services : services.slice(0, SHOWN_AT_FIRST);

  return (
    <section aria-labelledby="services-heading">
      <SectionHeading id="services-heading">Services</SectionHeading>
      <ul className="mt-4 divide-y divide-rule border-y border-rule">
        {shown.map((service, i) => (
          <li key={service.id} {...(showAll && i === SHOWN_AT_FIRST ? { tabIndex: -1, ref: focusOnReveal } : {})}
            className="focus:outline-hidden">
            {studio.showBookingCta ? (
              <Link
                to={`/book?studio=${studio.slug}&service=${service.id}`}
                className="group block rounded-sm focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
              >
                <ServiceRow studio={studio} service={service} rule={rule} bookable />
              </Link>
            ) : (
              <ServiceRow studio={studio} service={service} rule={rule} />
            )}
          </li>
        ))}
      </ul>
      {!showAll && services.length > SHOWN_AT_FIRST && (
        <button
          type="button"
          onClick={() => setShowAll(true)}
          className={cn(buttonVariants({ variant: "outline", wrapLabel: true }), "mt-4 min-h-12 w-full text-base")}
        >
          Show all {services.length} services
        </button>
      )}
      {shown.some((s) => s.price !== null && s.price > 0) && (
        <p className="mt-4 text-muted-foreground">
          “From” prices depend on size and detail. The studio confirms the final price.
        </p>
      )}
    </section>
  );
}

function ServiceRow({ studio, service, rule, bookable = false }: {
  studio: PublicStudioResponse; service: PublicServiceResponse; rule: DepositRuleShape | null; bookable?: boolean;
}) {
  const money: MoneyStudio = { countryCode: studio.countryCode, currency: studio.currency };
  const deposit = depositBeforeArtist(service, rule);

  return (
    <div className="flex flex-wrap items-center justify-between gap-x-6 gap-y-1 py-4">
      <div className="min-w-0 flex-1 basis-52 space-y-0.5 [overflow-wrap:anywhere]">
        <div className="font-semibold">{service.name}</div>
        {service.description && <div className="text-muted-foreground">{service.description}</div>}
        <div className="text-muted-foreground">
          {formatSessionLength(service.durationMinutes)}
          {deposit.kind === "amount" && <> · Deposit <Money amount={deposit.amount} currency={studio.currency} studio={money} /></>}
          {deposit.kind === "awaiting-artist" && " · Deposit depends on the artist"}
        </div>
      </div>
      {/* On a phone always its own row, so every price starts at the left edge and every Book ends at the right. */}
      <div className="flex min-w-0 flex-wrap items-center gap-x-6 gap-y-1 max-page-md:w-full max-page-md:justify-between">
        <div className="font-semibold [overflow-wrap:anywhere]">
          {service.price === null ? "Price on request"
            : service.price > 0 ? <>From <Money amount={service.price} currency={studio.currency} studio={money} /></>
              : "Free"}
        </div>
        {bookable && (
          <div className="flex min-h-11 items-center rounded-md border px-5 font-medium transition-colors group-hover:bg-accent group-hover:text-accent-foreground">
            Book
          </div>
        )}
      </div>
    </div>
  );
}
