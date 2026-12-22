import { Link } from "react-router-dom";
import { Users } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
import { Card, CardContent } from "@/shared/components/ui/card";
import { StarRating } from "@/shared/components/ui/StarRating";
import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import { cn } from "@/shared/utils/cn";
import type { PublicArtistSummary, PublicStudioResponse } from "../../publicApi";
import { SectionHeading } from "./SectionHeading";
import { initialsOf } from "./studioAddress";

const STYLES_SHOWN = 3;
const PHOTOS_SHOWN = 4;

function ArtistAvatar({ name, profileImageUrl }: { name: string; profileImageUrl: string | null }) {
  if (profileImageUrl) {
    return <img src={profileImageUrl} alt={`Profile photo of ${name}`} className="h-12 w-12 shrink-0 rounded-full object-cover" />;
  }
  return (
    <div
      aria-hidden="true"
      className="flex h-12 w-12 shrink-0 select-none items-center justify-center rounded-full bg-accent text-sm
                 font-semibold text-accent-foreground"
    >
      {initialsOf(name)}
    </div>
  );
}

/** The studio's artists. With one, the card takes the width and has no photos: Portfolio already shows the same ones. */
export function StudioArtists({ studio }: { studio: PublicStudioResponse }) {
  if (studio.artists.length === 0) return null;
  const alone = studio.artists.length === 1;

  return (
    <section aria-labelledby="artists-heading">
      <SectionHeading id="artists-heading" icon={Users}>{alone ? "Artist" : "Artists"}</SectionHeading>
      <ul className={alone ? "grid grid-cols-1" : "grid grid-cols-1 gap-3 page-md:grid-cols-2"}>
        {studio.artists.map((artist) => (
          <li key={artist.artistId}>
            <ArtistCard artist={artist} studio={studio} alone={alone} />
          </li>
        ))}
      </ul>
    </section>
  );
}

function ArtistCard({ artist, studio, alone }: { artist: PublicArtistSummary; studio: PublicStudioResponse; alone: boolean }) {
  const photos = alone ? [] : (artist.previewImages ?? []).slice(0, PHOTOS_SHOWN);
  // Two cards side by side share their width between the buttons; the wide single card doesn't stretch them.
  const button = cn("min-h-11 flex-1 basis-32", alone && "page-md:flex-none");
  const styles = artist.specializations.map((value) => TATTOO_STYLE_OPTIONS.find((o) => o.value === value)?.label ?? value);
  const more = styles.length - STYLES_SHOWN;

  return (
    <Card className="h-full">
      <CardContent className="flex h-full flex-col gap-3 p-4">
        {/* The text goes under the avatar when it would get narrower than the stars (large text on a small phone). */}
        <div className="flex flex-wrap items-start gap-3">
          <ArtistAvatar name={artist.name} profileImageUrl={artist.profileImageUrl} />
          <div className="min-w-0 flex-1 basis-32 space-y-1">
            <h3 className="font-semibold leading-tight [overflow-wrap:anywhere]">{artist.name}</h3>
            {styles.length > 0 && (
              <p className="text-xs text-muted-foreground [overflow-wrap:anywhere]">
                {styles.slice(0, STYLES_SHOWN).join(", ")}
                {more > 0 && <> +{more} <span className="sr-only">more {more === 1 ? "style" : "styles"}</span></>}
              </p>
            )}
            {artist.reviewCount > 0 && (
              <div className="flex flex-wrap items-center gap-x-1.5">
                <StarRating value={Math.round(artist.averageRating ?? 0)} />
                <span className="text-xs text-muted-foreground">({artist.reviewCount})</span>
              </div>
            )}
            {styles.length === 0 && artist.bio && (
              <p className="line-clamp-2 text-xs text-muted-foreground">{artist.bio}</p>
            )}
          </div>
        </div>

        {photos.length > 0 && (
          <div className="grid grid-cols-4 gap-1.5">
            {photos.map((url) => (
              <img key={url} src={url} alt={`Tattoo by ${artist.name}`} loading="lazy" decoding="async"
                className="aspect-square w-full rounded-md object-cover" />
            ))}
          </div>
        )}

        <div className="mt-auto flex flex-wrap gap-2">
          {studio.showBookingCta && (
            <Button variant="outline" wrapLabel className={button} asChild>
              <Link to={`/book?studio=${studio.slug}&artist=${artist.slug}`}>Book with {artist.name.split(" ")[0]}</Link>
            </Button>
          )}
          <Button variant="ghost" wrapLabel className={button} asChild>
            <Link to={`/artist/${artist.slug}`}>
              <span>View profile <span className="sr-only">of {artist.name}</span></span>
            </Link>
          </Button>
        </div>
      </CardContent>
    </Card>
  );
}
