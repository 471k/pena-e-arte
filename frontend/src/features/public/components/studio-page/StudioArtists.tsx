import { Link } from "react-router-dom";
import { Button } from "@/shared/components/ui/button";
import { StarRating } from "@/shared/components/ui/StarRating";
import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import type { PublicArtistSummary, PublicStudioResponse } from "../../publicApi";
import { ArtistAvatar } from "./ArtistAvatar";
import { STANDALONE_LINK } from "./linkStyles";
import { SectionHeading } from "./SectionHeading";

const STYLES_SHOWN = 3;
const PHOTOS_SHOWN = 4;

function Styles({ artist }: { artist: PublicArtistSummary }) {
  const styles = artist.specializations.map((value) => TATTOO_STYLE_OPTIONS.find((o) => o.value === value)?.label ?? value);
  const more = styles.length - STYLES_SHOWN;
  if (styles.length === 0) return null;
  return (
    <p className="mt-0.5 text-muted-foreground [overflow-wrap:anywhere]">
      {styles.slice(0, STYLES_SHOWN).join(", ")}
      {more > 0 && <> +{more} <span className="sr-only">more {more === 1 ? "style" : "styles"}</span></>}
    </p>
  );
}

/**
 * Who works here. The only artist heads their own section, without a card, a second Book button or photos (Portfolio
 * already shows the same ones); two or more get a card each.
 */
export function StudioArtists({ studio }: { studio: PublicStudioResponse }) {
  if (studio.artists.length === 0) return null;
  if (studio.artists.length === 1) return <OnlyArtist artist={studio.artists[0]} />;

  return (
    <section aria-labelledby="artists-heading">
      <SectionHeading id="artists-heading">Artists</SectionHeading>
      <ul className="mt-5 grid grid-cols-1 gap-4 page-md:grid-cols-2">
        {studio.artists.map((artist) => (
          <li key={artist.artistId}><ArtistCard artist={artist} studio={studio} /></li>
        ))}
      </ul>
    </section>
  );
}

function OnlyArtist({ artist }: { artist: PublicArtistSummary }) {
  return (
    <section aria-labelledby="artists-heading" className="flex flex-wrap items-center gap-x-4 gap-y-2">
      <ArtistAvatar name={artist.name} profileImageUrl={artist.profileImageUrl} className="h-14 w-14 text-lg" />
      {/* The basis is in rem: large text puts the name under the picture before it gets narrower than a word. */}
      <div className="min-w-0 flex-1 basis-48">
        <SectionHeading id="artists-heading">{artist.name}</SectionHeading>
        <Styles artist={artist} />
      </div>
      <Link to={`/artist/${artist.slug}`} className={STANDALONE_LINK}>View {artist.name.split(" ")[0]}’s profile</Link>
    </section>
  );
}

function ArtistCard({ artist, studio }: { artist: PublicArtistSummary; studio: PublicStudioResponse }) {
  const photos = (artist.previewImages ?? []).slice(0, PHOTOS_SHOWN);

  return (
    <div className="flex h-full flex-col gap-4 rounded-lg border border-rule bg-card p-5">
      {/* The text goes under the avatar when it would get narrower than the stars (large text on a small phone). */}
      <div className="flex flex-wrap items-center gap-x-4 gap-y-2">
        <ArtistAvatar name={artist.name} profileImageUrl={artist.profileImageUrl} className="h-14 w-14 text-lg" />
        <div className="min-w-0 flex-1 basis-32">
          <h3 className="text-xl leading-snug font-semibold [overflow-wrap:anywhere]">{artist.name}</h3>
          <Styles artist={artist} />
          {artist.reviewCount > 0 && (
            <div className="mt-1 flex flex-wrap items-center gap-x-1.5">
              <StarRating value={Math.round(artist.averageRating ?? 0)} />
              <span className="text-sm text-muted-foreground">({artist.reviewCount})</span>
            </div>
          )}
          {artist.specializations.length === 0 && artist.bio && (
            <p className="mt-0.5 line-clamp-2 text-muted-foreground">{artist.bio}</p>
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

      <div className="mt-auto flex flex-wrap items-center gap-x-5 gap-y-1">
        {studio.showBookingCta && (
          <Button variant="outline" wrapLabel className="min-h-11 px-5 text-base [overflow-wrap:anywhere]" asChild>
            <Link to={`/book?studio=${studio.slug}&artist=${artist.slug}`}>Book with {artist.name.split(" ")[0]}</Link>
          </Button>
        )}
        <Link to={`/artist/${artist.slug}`} className={STANDALONE_LINK}>
          <span>View profile <span className="sr-only">of {artist.name}</span></span>
        </Link>
      </div>
    </div>
  );
}
