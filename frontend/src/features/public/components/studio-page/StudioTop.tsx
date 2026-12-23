import { MapPin } from "lucide-react";
import { buttonVariants } from "@/shared/components/ui/button";
import { SITE_URL } from "@/shared/constants/legalEntity";
import { cn } from "@/shared/utils/cn";
import { buildGoogleMapsDirectionsUrl, hasPinnedLocation } from "@/shared/utils/googleMaps";
import type { PublicStudioResponse } from "../../publicApi";
import { CONTAINER } from "../../publicLayout";
import { STANDALONE_LINK } from "./linkStyles";
import { RatingLink } from "./RatingLink";
import { ShareButton } from "./ShareButton";
import { initialsOf, studioAddress } from "./studioAddress";

/** The studio's square: its logo, else its initials. White behind a logo: a black logo with a transparent background
 *  would vanish on the dark page. */
function StudioTile({ name, logoUrl }: { name: string; logoUrl: string | null | undefined }) {
  const box = "h-14 w-14 shrink-0 overflow-hidden rounded-lg border page-md:h-[5.5rem] page-md:w-[5.5rem]";
  if (logoUrl) return <img src={logoUrl} alt="" className={cn(box, "bg-white object-contain")} />;
  return (
    <div
      aria-hidden="true"
      className={cn(box, "flex select-none items-center justify-center bg-accent text-xl font-semibold text-accent-foreground page-md:text-[1.75rem]")}
    >
      {initialsOf(name)}
    </div>
  );
}

/**
 * The top of a studio's page. With a cover photo, the photo sits behind the name; without one, a thin rule closes it. The
 * text sets the height and the photo follows it, so a long name at 200% text grows the top instead of being cut off (FU2).
 */
export function StudioTop({ studio }: { studio: PublicStudioResponse }) {
  const cover = studio.coverImageUrl;

  const content = (
    <div className={cn("flex items-center gap-4 @max-[20rem]:flex-col @max-[20rem]:items-stretch page-md:gap-6", cover ? `${CONTAINER} pb-5 pt-1` : "pb-5 pt-2 page-lg:border-b page-lg:border-rule page-lg:pb-8")}>
      {(!cover || studio.logoUrl) && <StudioTile name={studio.name} logoUrl={studio.logoUrl} />}
      {/* At large text on a phone the square goes above: beside it, one long word no longer fits. */}
      <div className="min-w-0 flex-1">
        <h1 className="text-[1.75rem] leading-[1.15] font-semibold tracking-[-0.02em] [overflow-wrap:anywhere] page-md:text-[2.5rem]">
          {studio.name}
        </h1>
        {studio.reviewCount > 0 && (
          <RatingLink averageRating={studio.averageRating} reviewCount={studio.reviewCount} onPhoto={!!cover} />
        )}
        <div className="flex flex-wrap items-center gap-x-4">
          <p className={cn("flex min-w-0 items-start gap-2 py-1", cover ? "text-white" : "text-muted-foreground")}>
            <MapPin className="mt-[3px] h-[18px] w-[18px] shrink-0" aria-hidden="true" />
            <span className="min-w-0 [overflow-wrap:anywhere]">{studioAddress(studio)}</span>
          </p>
          {/* Below page-lg, Directions and Share are buttons under the top (StudioQuickActions). White on a photo: the
              link colour is under 4.5:1 there where the photo is white. */}
          {hasPinnedLocation(studio.latitude, studio.longitude) && (
            <a
              href={buildGoogleMapsDirectionsUrl(studio.latitude, studio.longitude)}
              target="_blank"
              rel="noopener noreferrer"
              className={cn(STANDALONE_LINK, cover && "text-white", "max-page-lg:hidden")}
            >
              <span>Get directions <span className="sr-only">(opens Google Maps)</span></span>
            </a>
          )}
        </div>
      </div>
      <div className="shrink-0 max-page-lg:hidden">
        <ShareButton
          title={studio.name}
          url={`${SITE_URL}/s/${studio.slug}`}
          className={cn(buttonVariants({ variant: "outline" }), "h-12 px-5 text-base text-foreground")}
        />
      </div>
    </div>
  );

  if (!cover) return <div className={CONTAINER}>{content}</div>;

  return (
    <div className="relative flex min-h-72 flex-col justify-end overflow-hidden border-y border-rule bg-muted page-md:min-h-80">
      <img src={cover} alt={`${studio.name} cover`} className="absolute inset-0 h-full w-full object-cover" />
      <div aria-hidden="true" className="relative h-20 bg-gradient-to-t from-black/65 to-transparent" />
      {/* One flat 65% black behind all of the text: white on it is 7:1 even over a white photo. A gradient that thins
          out towards the top left the first line of a two-line name under 3:1. */}
      <div className="relative bg-black/65 text-white">{content}</div>
    </div>
  );
}
