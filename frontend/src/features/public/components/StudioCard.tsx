import type { ReactElement } from "react";
import { Link } from "react-router-dom";
import { MapPin, Users } from "lucide-react";
import { Skeleton }   from "@/shared/components/ui/skeleton";
import { Card, CardContent } from "@/shared/components/ui/card";
import { StarRating } from "@/shared/components/ui/StarRating";
import type { NearbyStudioResponse } from "../publicApi";

// Moved out of DiscoverPage.tsx (LP3 PR-1) so the home page's "Studios near Tirana" row renders the same card.
// LP3 PR-2 (6 Dec 2026), found by the home page's 320px / 200% text and axe checks, so Discover gains them too:
// every line wraps (name, city, the rating row, the city/distance row) instead of setting a minimum width, and the
// distance unit no longer fades to opacity 60% (it failed WCAG contrast on the light card).

function DistanceLabel({ km }: { km: number }): ReactElement {
  if (km < 1) {
    return (
      <span>
        {Math.round(km * 1000)}{" "}
        <span className="text-[10px]">m</span>
      </span>
    );
  }
  return (
    <span>
      {km}{" "}
      <span className="text-[10px]">km</span>
    </span>
  );
}

export function StudioMonogram({ name }: { name: string }): ReactElement {
  const initials = name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((w) => w[0]?.toUpperCase() ?? "")
    .join("");
  return (
    <div
      className="h-40 rounded-t-lg flex items-center justify-center
                 bg-gradient-to-br from-zinc-800 to-zinc-900"
      aria-hidden="true"
    >
      <span className="text-3xl font-bold text-white/20 select-none">{initials}</span>
    </div>
  );
}

// ── StudioCard ────────────────────────────────────────────────────────────────

export function StudioCard({ studio }: { studio: NearbyStudioResponse }): ReactElement {
  return (
    <Link
      to={`/s/${studio.slug}`}
      className="block rounded-lg focus-visible:outline-hidden
                 focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-1"
    >
      <Card className="hover:border-border/80 hover:shadow-md hover:shadow-black/20
                       transition-all cursor-pointer h-full">
        {studio.coverImageUrl ? (
          <div className="h-40 bg-muted overflow-hidden rounded-t-lg">
            <img
              src={studio.coverImageUrl}
              alt={`${studio.name} cover`}
              className="w-full h-full object-cover"
              loading="lazy"
            />
          </div>
        ) : (
          <StudioMonogram name={studio.name} />
        )}
        <CardContent className="p-4 space-y-2">
          <p className="font-semibold text-sm leading-tight line-clamp-2 break-words">{studio.name}</p>

          <div className="flex flex-wrap items-center gap-1.5">
            {studio.reviewCount > 0 ? (
              <>
                <StarRating value={Math.round(studio.averageRating ?? 0)} />
                <span className="text-xs text-muted-foreground">({studio.reviewCount})</span>
              </>
            ) : (
              <span className="text-xs text-muted-foreground italic">No reviews yet</span>
            )}
          </div>

          <div className="flex flex-wrap items-center gap-1 text-xs text-muted-foreground">
            <MapPin className="h-3 w-3 shrink-0" aria-hidden="true" />
            <span className="min-w-0 break-words">{studio.city}</span>
            <span className="ml-auto font-medium text-foreground/80 whitespace-nowrap">
              <DistanceLabel km={studio.distanceKm} />
            </span>
          </div>

          {studio.artistCount > 0 && (
            <div className="flex items-center gap-1 text-xs text-muted-foreground">
              <Users className="h-3 w-3 shrink-0" aria-hidden="true" />
              <span>{studio.artistCount} artist{studio.artistCount !== 1 ? "s" : ""}</span>
            </div>
          )}
        </CardContent>
      </Card>
    </Link>
  );
}

// ── Studio grid skeleton ───────────────────────────────────────────────────────

/** `count` cards (Discover shows 6; the home page's studios row 3, LP3). */
export function StudioSkeleton({ count = 6 }: { count?: number } = {}): ReactElement {
  return (
    <div className="grid grid-cols-1 gap-4 page-md:grid-cols-2 page-lg:grid-cols-3"
         aria-label="Loading studios" aria-busy="true">
      {Array.from({ length: count }).map((_, i) => (
        <div key={i} className="rounded-lg overflow-hidden border border-border/40">
          <Skeleton className="h-40 w-full rounded-none" />
          <div className="p-4 space-y-2.5">
            <Skeleton className="h-4 w-36" />
            <Skeleton className="h-3 w-24" />
            <Skeleton className="h-3 w-20" />
          </div>
        </div>
      ))}
    </div>
  );
}
