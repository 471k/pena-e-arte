import type { MouseEvent } from "react";
import { MapPin } from "lucide-react";
import { buttonVariants } from "@/shared/components/ui/button";
import { StarRating } from "@/shared/components/ui/StarRating";
import { SITE_URL } from "@/shared/constants/legalEntity";
import { cn } from "@/shared/utils/cn";
import type { PublicStudioResponse } from "../../publicApi";
import { ShareButton } from "./ShareButton";
import { initialsOf, studioAddress } from "./studioAddress";

/** The same width and side padding as the page below it, so the name sits on the content's own edge. */
export const PAGE_WIDTH = "mx-auto w-full max-w-6xl px-4";

/** The studio's square: its logo, else its initials. White behind a logo in both modes: a black logo with a
 *  transparent background would vanish on a dark page. */
function StudioTile({ name, logoUrl }: { name: string; logoUrl: string | null | undefined }) {
  const box = "h-[72px] w-[72px] shrink-0 overflow-hidden rounded-lg border";
  if (logoUrl) return <img src={logoUrl} alt="" className={cn(box, "bg-white object-contain")} />;
  return (
    <div
      aria-hidden="true"
      className={cn(box, "flex select-none items-center justify-center bg-accent text-xl font-semibold text-accent-foreground")}
    >
      {initialsOf(name)}
    </div>
  );
}

/**
 * The top of a studio's page. With a cover photo, the photo sits behind the name; without one, a short band. The text
 * sets the height and the photo follows it, so a long name at 200% text grows the top instead of being cut off (FU2).
 */
export function StudioTop({ studio }: { studio: PublicStudioResponse }) {
  const cover = studio.coverImageUrl;

  const content = (
    <div className={cn(PAGE_WIDTH, "flex items-center gap-4", cover ? "pb-6 pt-1" : "py-6")}>
      {(!cover || studio.logoUrl) && <StudioTile name={studio.name} logoUrl={studio.logoUrl} />}
      <div className="min-w-0 flex-1 space-y-1">
        <h1 className="text-2xl font-bold tracking-tight [overflow-wrap:anywhere] page-md:text-3xl">{studio.name}</h1>
        {studio.reviewCount > 0 && <RatingLink studio={studio} onPhoto={!!cover} />}
        <p className={cn("flex items-start gap-1.5 text-sm", cover ? "text-white" : "text-muted-foreground")}>
          <MapPin className="mt-0.5 h-4 w-4 shrink-0" aria-hidden="true" />
          <span className="min-w-0 [overflow-wrap:anywhere]">{studioAddress(studio)}</span>
        </p>
      </div>
      {/* Below page-lg, Share is one of the three buttons under the top (StudioQuickActions). */}
      <div className="shrink-0 max-page-lg:hidden">
        <ShareButton
          title={studio.name}
          url={`${SITE_URL}/s/${studio.slug}`}
          className={cn(buttonVariants({ variant: "outline" }), "h-11 text-foreground")}
        />
      </div>
    </div>
  );

  if (!cover) return <div className="border-y bg-muted/40">{content}</div>;

  return (
    <div className="relative flex min-h-72 flex-col justify-end overflow-hidden border-y bg-muted">
      <img src={cover} alt={`${studio.name} cover`} className="absolute inset-0 h-full w-full object-cover" />
      <div aria-hidden="true" className="relative h-20 bg-gradient-to-t from-black/65 to-transparent" />
      {/* One flat 65% black behind all of the text: white on it is 7:1 even over a white photo. A gradient that thins
          out towards the top left the first line of a two-line name under 3:1. */}
      <div className="relative bg-black/65 text-white">{content}</div>
    </div>
  );
}

function RatingLink({ studio, onPhoto }: { studio: PublicStudioResponse; onPhoto: boolean }) {
  // Scrolls without a new history entry: with one, the page's own Back link would only undo the jump.
  function showReviews(event: MouseEvent<HTMLAnchorElement>): void {
    const reviews = document.getElementById("reviews");
    if (!reviews) return;
    event.preventDefault();
    reviews.scrollIntoView({ block: "start" });
    reviews.focus({ preventScroll: true });
  }

  return (
    <a
      href="#reviews"
      onClick={showReviews}
      className={cn(
        "inline-flex min-h-6 flex-wrap items-center gap-x-2 rounded-sm text-sm underline-offset-4 hover:underline",
        "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring",
        onPhoto ? "text-white" : "text-muted-foreground hover:text-foreground",
      )}
    >
      <StarRating value={Math.round(studio.averageRating ?? 0)} />
      <span>
        {studio.averageRating?.toFixed(1)} · {studio.reviewCount} review{studio.reviewCount !== 1 ? "s" : ""}
      </span>
    </a>
  );
}
