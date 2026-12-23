import { Navigation, Phone } from "lucide-react";
import { Link } from "react-router-dom";
import { VerifiedSocialBadge } from "@/shared/components/VerifiedSocialBadge";
import { buttonVariants } from "@/shared/components/ui/button";
import { SITE_URL } from "@/shared/constants/legalEntity";
import { cn } from "@/shared/utils/cn";
import { buildGoogleMapsDirectionsUrl, hasPinnedLocation } from "@/shared/utils/googleMaps";
import type { PublicStudioResponse } from "../../publicApi";
import { STANDALONE_LINK } from "./linkStyles";
import { ShareButton } from "./ShareButton";
import { studioContactWays, type ContactWay } from "./studioContactWays";

function ContactAnchor({ way, className }: { way: ContactWay; className: string }) {
  return (
    <a href={way.href} {...(way.external ? { target: "_blank", rel: "noopener noreferrer" } : {})} className={className}>
      <span className="min-w-0 [overflow-wrap:anywhere]">
        {way.label}{way.external && <>{" "}<span className="sr-only">(opens in a new tab)</span></>}
      </span>
    </a>
  );
}

/** "Questions?": the studio's phone and social links as links. The caller leaves it out when the studio has neither. */
export function StudioQuestions({ studio }: { studio: PublicStudioResponse }) {
  return (
    <ul>
      {studioContactWays(studio).map((way) => (
        <li key={way.key} className="flex flex-wrap items-center gap-x-2">
          <ContactAnchor way={way} className={STANDALONE_LINK} />
          {way.verified && <VerifiedSocialBadge platform={way.verified} />}
        </li>
      ))}
    </ul>
  );
}

/**
 * What stands where the Book button would, on a studio's page and in the booking form, while nobody there can be booked
 * (`showBookingCta` is false). TODO(marketing): new words.
 */
export function NoOnlineBooking({ studio }: { studio: PublicStudioResponse }) {
  const ways = studioContactWays(studio);
  return (
    <div>
      <h2 className="text-xl leading-snug font-semibold">No online booking yet</h2>
      <p className="mt-1 text-muted-foreground">
        This studio doesn’t take bookings on TattooOS yet.{ways.length > 0 && " Ask them directly."}
      </p>
      {ways.length > 0 && (
        <div className="mt-4 space-y-2">
          {ways.map((way) => (
            <ContactAnchor
              key={way.key}
              way={way}
              className={cn(buttonVariants({ variant: "outline", wrapLabel: true }), "min-h-12 w-full text-base text-foreground")}
            />
          ))}
        </div>
      )}
      <Link to="/discover?tab=studios" className={cn(STANDALONE_LINK, "mt-2")}>See other studios</Link>
    </div>
  );
}

const ACTION: string = cn(buttonVariants({ variant: "outline", wrapLabel: true }), "min-h-12 flex-1 basis-28 px-3 text-base text-foreground");
// Three don't fit side by side on a phone unless the icon stands above the word.
const ACTION_OF_THREE: string = cn(ACTION, "min-h-14 basis-[5.5rem] flex-col gap-1 px-1 py-2");

/** Below page-lg: what someone on a phone wants first. The bases are in rem, so large text wraps the row. */
export function StudioQuickActions({ studio }: { studio: PublicStudioResponse }) {
  const pinned = hasPinnedLocation(studio.latitude, studio.longitude);
  const action = studio.phoneNumber && pinned ? ACTION_OF_THREE : ACTION;
  return (
    <div className="flex flex-wrap gap-2">
      {studio.phoneNumber && (
        <a href={`tel:${studio.phoneNumber}`} className={action}>
          <Phone className="h-[18px] w-[18px] shrink-0" aria-hidden="true" />
          Call
        </a>
      )}
      {pinned && (
        <a
          href={buildGoogleMapsDirectionsUrl(studio.latitude, studio.longitude)}
          target="_blank"
          rel="noopener noreferrer"
          className={action}
        >
          <Navigation className="h-[18px] w-[18px] shrink-0" aria-hidden="true" />
          <span>Directions <span className="sr-only">(opens Google Maps)</span></span>
        </a>
      )}
      <ShareButton title={studio.name} url={`${SITE_URL}/s/${studio.slug}`} className={action} />
    </div>
  );
}
