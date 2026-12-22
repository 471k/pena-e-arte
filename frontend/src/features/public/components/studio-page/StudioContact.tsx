import { ExternalLink, MapPin, Navigation, Phone } from "lucide-react";
import { VerifiedSocialBadge } from "@/shared/components/VerifiedSocialBadge";
import { SITE_URL } from "@/shared/constants/legalEntity";
import { buildGoogleMapsDirectionsUrl, hasPinnedLocation } from "@/shared/utils/googleMaps";
import { SOCIAL_LINK_ICON, SOCIAL_PLATFORM_LABEL } from "@/shared/utils/socialPlatforms";
import { cn } from "@/shared/utils/cn";
import type { PublicStudioResponse } from "../../publicApi";
import { ShareButton } from "./ShareButton";
import { studioAddress } from "./studioAddress";

const LINK_ROW = `flex min-h-[44px] items-center gap-2 rounded-sm text-sm text-muted-foreground transition-colors
  hover:text-foreground focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring`;

/** Address, directions, phone and social links. Directions are a button under the top below page-lg, so not here. */
export function StudioContact({ studio }: { studio: PublicStudioResponse }) {
  const hasContact = !!studio.phoneNumber || studio.socialLinks.length > 0;
  const SocialIcon = SOCIAL_LINK_ICON;

  return (
    <section aria-labelledby="contact-heading" className="space-y-1">
      <h2 id="contact-heading" className="text-sm font-semibold">{hasContact ? "Contact and location" : "Location"}</h2>
      <p className="flex items-start gap-2 py-1 text-sm text-muted-foreground">
        <MapPin className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
        <span className="min-w-0 [overflow-wrap:anywhere]">{studioAddress(studio)}</span>
      </p>
      {hasPinnedLocation(studio.latitude, studio.longitude) && (
        <a
          href={buildGoogleMapsDirectionsUrl(studio.latitude, studio.longitude)}
          target="_blank"
          rel="noopener noreferrer"
          className={cn(LINK_ROW, "max-page-lg:hidden")}
        >
          <ExternalLink className="h-4 w-4 shrink-0" aria-hidden="true" />
          <span>Get directions <span className="sr-only">(opens Google Maps)</span></span>
        </a>
      )}
      {studio.phoneNumber && (
        <a
          href={`tel:${studio.phoneNumber}`}
          className={LINK_ROW}
          aria-label={`Call ${studio.name} at ${studio.phoneNumber}`}
        >
          <Phone className="h-4 w-4 shrink-0" aria-hidden="true" />
          {studio.phoneNumber}
        </a>
      )}
      {studio.socialLinks.map((link) => {
        const label = SOCIAL_PLATFORM_LABEL[link.platform] ?? link.platform;
        return (
          <a key={link.platform} href={link.profileUrl} target="_blank" rel="noopener noreferrer" className={LINK_ROW}>
            <SocialIcon className="h-4 w-4 shrink-0" aria-hidden="true" />
            <span className="min-w-0 [overflow-wrap:anywhere]"><span className="font-medium">{label}</span> @{link.handle}</span>
            {link.isVerified && <VerifiedSocialBadge platform={label} />}
            <span className="sr-only">(opens in a new tab)</span>
          </a>
        );
      })}
    </section>
  );
}

const ACTION = `flex min-h-14 flex-1 basis-[5.5rem] flex-col items-center justify-center gap-1 rounded-lg border bg-background
  px-1 py-2 text-xs font-medium transition-colors hover:bg-accent hover:text-accent-foreground
  focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring`;

/** Below page-lg: what someone on a phone wants first. The bases are in rem, so large text wraps the row. */
export function StudioQuickActions({ studio, className }: { studio: PublicStudioResponse; className?: string }) {
  return (
    <div className={cn("flex flex-wrap gap-2", className)}>
      {studio.phoneNumber && (
        <a href={`tel:${studio.phoneNumber}`} className={ACTION}>
          <Phone className="h-4 w-4 shrink-0" aria-hidden="true" />
          Call
        </a>
      )}
      {hasPinnedLocation(studio.latitude, studio.longitude) && (
        <a
          href={buildGoogleMapsDirectionsUrl(studio.latitude, studio.longitude)}
          target="_blank"
          rel="noopener noreferrer"
          className={ACTION}
        >
          <Navigation className="h-4 w-4 shrink-0" aria-hidden="true" />
          <span>Directions <span className="sr-only">(opens Google Maps)</span></span>
        </a>
      )}
      <ShareButton title={studio.name} url={`${SITE_URL}/s/${studio.slug}`} className={ACTION} />
    </div>
  );
}
