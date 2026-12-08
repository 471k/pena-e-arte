import { useState } from "react";
import { Link, useLocation, useNavigate, useParams } from "react-router-dom";
import {
  ChevronLeft,
  ChevronRight,
  Clock,
  Images,
  MapPin,
  Phone,
  Users,
  X,
} from "lucide-react";
import { Button }            from "@/shared/components/ui/button";
import { QuickBookBar }      from "./QuickBookBar";
import { Card, CardContent } from "@/shared/components/ui/card";
import { Skeleton }          from "@/shared/components/ui/skeleton";
import {
  Dialog,
  DialogContent,
  DialogTitle,
} from "@/shared/components/ui/dialog";
import { StarRating }              from "@/shared/components/ui/StarRating";
import { useAppSelector }          from "@/app/hooks";
import { useGetPublicStudioQuery } from "../publicApi";
import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import type { PublicArtistSummary, PublicStudioHoursResponse } from "../publicApi";
import { VerifiedSocialBadge } from "@/shared/components/VerifiedSocialBadge";
import { SOCIAL_LINK_ICON, SOCIAL_PLATFORM_LABEL } from "@/shared/utils/socialPlatforms";
import { useDocumentMeta }          from "@/shared/utils/useDocumentMeta";
import { useStructuredData }        from "@/shared/utils/useStructuredData";
import { buildGoogleMapsDirectionsUrl, hasPinnedLocation } from "@/shared/utils/googleMaps";
import { ReviewSection }            from "./ReviewSection";
import { PublicPageHeader }         from "./PublicPageHeader";
import { useIsClientRole } from "@/shared/hooks/useIsClientRole";
import { ConductReportDialog } from "@/features/conduct-reports/components/ConductReportDialog";
import { SITE_URL } from "@/shared/constants/legalEntity";

const SCHEMA_DAY_NAMES = [
  "Sunday", "Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday",
];

function StudioMeta({
  name, slug, description, coverImageUrl, city, latitude, longitude, averageRating, reviewCount, hours, noindex,
}: {
  name: string; slug: string; description: string | null; coverImageUrl: string | null;
  city: string; latitude: number; longitude: number; averageRating: number | null; reviewCount: number;
  hours: PublicStudioHoursResponse[];
  noindex: boolean;
}) {
  useDocumentMeta({
    title:       `${name} — Book a Tattoo on TattooOS`,
    description: description ?? `Book your next tattoo at ${name}.`,
    ogImage:     coverImageUrl ?? undefined,
    canonical:   `${SITE_URL}/s/${slug}`,
    noindex,
  });
  const openHours = hours.filter((h) => h.isOpen);
  useStructuredData({
    "@context":    "https://schema.org",
    "@type":       "TattooParlor",
    name,
    description:   description ?? undefined,
    url:           `${SITE_URL}/s/${slug}`,
    image:         coverImageUrl ?? undefined,
    address:       { "@type": "PostalAddress", addressLocality: city },
    ...(hasPinnedLocation(latitude, longitude)
      ? { geo: { "@type": "GeoCoordinates", latitude, longitude } }
      : {}),
    ...(reviewCount > 0
      ? { aggregateRating: { "@type": "AggregateRating", ratingValue: averageRating, reviewCount } }
      : {}),
    ...(openHours.length > 0
      ? {
          openingHoursSpecification: openHours.map((h) => ({
            "@type":   "OpeningHoursSpecification",
            dayOfWeek: SCHEMA_DAY_NAMES[h.dayOfWeek],
            opens:     h.startTime.slice(0, 5),
            closes:    h.endTime.slice(0, 5),
          })),
        }
      : {}),
  });
  return null;
}

// Mon-first display order (common business-hours convention) even though the underlying
// dayOfWeek value follows JS/C#'s Sunday=0 convention.
const DISPLAY_DAYS: { day: number; label: string }[] = [
  { day: 1, label: "Mon" }, { day: 2, label: "Tue" }, { day: 3, label: "Wed" },
  { day: 4, label: "Thu" }, { day: 5, label: "Fri" }, { day: 6, label: "Sat" },
  { day: 0, label: "Sun" },
];

function StudioHoursDisplay({ hours }: { hours: PublicStudioHoursResponse[] }) {
  const openByDay = new Map(hours.filter((h) => h.isOpen).map((h) => [h.dayOfWeek, h]));
  if (openByDay.size === 0) return null;

  return (
    <div className="flex items-start gap-2 text-sm text-muted-foreground">
      <Clock className="h-4 w-4 shrink-0 mt-0.5" aria-hidden="true" />
      <ul className="space-y-0.5">
        {DISPLAY_DAYS.filter(({ day }) => openByDay.has(day)).map(({ day, label }) => {
          const entry = openByDay.get(day)!;
          return (
            <li key={day}>
              {label} {entry.startTime.slice(0, 5)}–{entry.endTime.slice(0, 5)}
            </li>
          );
        })}
      </ul>
    </div>
  );
}

function ArtistAvatar({ name, profileImageUrl }: { name: string; profileImageUrl: string | null }) {
  if (profileImageUrl) {
    return (
      <img
        src={profileImageUrl}
        alt={`Profile photo of ${name}`}
        className="h-10 w-10 rounded-full object-cover shrink-0"
      />
    );
  }
  const initials = name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((w) => w[0]?.toUpperCase() ?? "")
    .join("");
  return (
    <div
      className="h-10 w-10 rounded-full bg-gradient-to-br from-zinc-700 to-zinc-800
                 shrink-0 flex items-center justify-center"
      aria-hidden="true"
    >
      <span className="text-xs font-bold text-white/25 select-none">{initials}</span>
    </div>
  );
}

function ArtistCard({ artist }: { artist: PublicArtistSummary }) {
  const primarySpecValue = artist.specializations[0] ?? null;
  const primarySpec = primarySpecValue
    ? (TATTOO_STYLE_OPTIONS.find((o) => o.value === primarySpecValue)?.label ?? primarySpecValue)
    : null;

  return (
    <Link
      to={`/artist/${artist.slug}`}
      aria-label={`View ${artist.name}'s portfolio`}
      className="block focus-visible:outline-hidden
                 focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-1
                 rounded-lg"
    >
      <Card
        className="hover:border-border/80 hover:shadow-sm hover:shadow-black/20
                   transition-all cursor-pointer group h-full"
      >
        <CardContent className="p-4 space-y-2.5">
          <div className="flex items-center gap-3">
            <ArtistAvatar
              name={artist.name}
              profileImageUrl={artist.profileImageUrl}
            />
            <div className="min-w-0 flex-1">
              {/* FU2: the whole name, broken if it must, rather than cut off by truncate at 200% text. */}
              <p className="font-semibold text-sm leading-tight [overflow-wrap:anywhere]">
                {artist.name}
              </p>
              {primarySpec && (
                <p className="text-xs text-muted-foreground truncate mt-0.5">
                  {primarySpec}
                </p>
              )}
            </div>
            <ChevronRight
              className="h-4 w-4 text-muted-foreground/40 shrink-0
                         group-hover:text-foreground/70 transition-colors"
              aria-hidden="true"
            />
          </div>

          {artist.reviewCount > 0 && (
            <div className="flex items-center gap-1.5">
              <StarRating value={Math.round(artist.averageRating ?? 0)} />
              <span className="text-xs text-muted-foreground">
                ({artist.reviewCount})
              </span>
            </div>
          )}

          {!primarySpec && artist.bio && (
            <p className="text-xs text-muted-foreground line-clamp-2">{artist.bio}</p>
          )}
        </CardContent>
      </Card>
    </Link>
  );
}

function GalleryLightbox({
  imageUrl, studioName, onClose,
}: {
  imageUrl:   string | null;
  studioName: string;
  onClose:    () => void;
}) {
  return (
    <Dialog open={!!imageUrl} onOpenChange={(open) => { if (!open) onClose(); }}>
      <DialogContent
        className="max-w-5xl w-full p-0 bg-black border-0 overflow-hidden"
        aria-label={`Portfolio image from ${studioName}`}
        aria-describedby={undefined}
      >
        {imageUrl && (
          <div className="relative">
            <DialogTitle className="sr-only">Portfolio image from {studioName}</DialogTitle>
            <img
              src={imageUrl}
              alt={`Tattoo portfolio by ${studioName}`}
              className="w-full h-auto max-h-[90vh] object-contain"
            />
            <button
              type="button"
              onClick={onClose}
              aria-label="Close image"
              className="absolute top-3 right-3 rounded-full bg-black/60 backdrop-blur-sm
                         p-1.5 text-white hover:bg-black/80 transition-colors"
            >
              <X className="h-4 w-4" aria-hidden="true" />
            </button>
          </div>
        )}
      </DialogContent>
    </Dialog>
  );
}

function StudioPageSkeleton() {
  return (
    <div className="min-h-screen bg-background" aria-label="Loading studio page" aria-busy="true">
      {/* Header placeholder — matches real header height (~48px) */}
      <div className="h-[49px] border-b bg-background/95" aria-hidden="true" />

      <Skeleton className="h-72 w-full rounded-none" />

      <div className="max-w-6xl mx-auto px-4 py-8">
        <div className="grid grid-cols-1 page-lg:grid-cols-[1fr_300px] gap-8 page-lg:gap-12 items-start">
          <div className="space-y-6">
            <div className="space-y-3">
              <Skeleton className="h-8 w-56" />
              <Skeleton className="h-4 w-32" />
              <Skeleton className="h-4 w-20" />
              <Skeleton className="h-16 w-full" />
            </div>
            <div className="grid grid-cols-1 gap-3 page-md:grid-cols-2">
              {Array.from({ length: 4 }).map((_, i) => (
                <Skeleton key={i} className="h-20 w-full rounded-lg" />
              ))}
            </div>
          </div>
          <div className="space-y-3">
            <Skeleton className="h-11 w-full rounded-md" />
            <Skeleton className="h-4 w-24" />
            <Skeleton className="h-4 w-32" />
          </div>
        </div>
      </div>
    </div>
  );
}

export function StudioPortfolioPage() {
  const { slug = "" }  = useParams<{ slug: string }>();
  const token          = useAppSelector((s) => s.auth.token);
  const role           = useAppSelector((s) => s.auth.role);
  const tenantId       = useAppSelector((s) => s.auth.tenantId);
  const [lightboxUrl,  setLightboxUrl] = useState<string | null>(null);
  const [reportOpen,   setReportOpen]  = useState(false);
  const navigate       = useNavigate();
  const location       = useLocation();
  const canFileReport = useIsClientRole();

  // React Router gives the very first history entry key "default" — anything
  // navigated to from within the app gets a real key. Only that case has
  // somewhere to go back TO; otherwise (direct link, refresh) fall back to
  // /discover instead of leaving the browser's own history.
  const canGoBack = location.key !== "default";
  function handleBack() {
    if (canGoBack) navigate(-1);
    else navigate("/discover");
  }

  const { data: studio, isLoading, isError } =
    useGetPublicStudioQuery(slug, { skip: !slug });

  if (isLoading) return <StudioPageSkeleton />;

  if (isError || !studio) {
    return (
      <div className="min-h-screen bg-background flex flex-col">
        <PublicPageHeader />
        <div className="flex flex-col items-center justify-center flex-1 gap-4">
          <p className="text-muted-foreground">Studio not found.</p>
          <Button variant="outline" asChild>
            <Link to="/discover">Browse studios</Link>
          </Button>
        </div>
      </div>
    );
  }

  // Guest checkout (Decision #1/#13, 2026-08-31): /book itself now branches on auth state,
  // so an unauthenticated visitor goes straight there instead of a forced /login hop.
  const ctaUrl = `/book?studio=${studio.slug}`;
  const canRespond = role === "owner" && tenantId === studio.studioId;

  return (
    <div className="min-h-screen bg-background flex flex-col">
      <StudioMeta
        name={studio.name}
        slug={studio.slug}
        description={studio.description}
        coverImageUrl={studio.coverImageUrl}
        city={studio.city}
        latitude={studio.latitude}
        longitude={studio.longitude}
        averageRating={studio.averageRating}
        reviewCount={studio.reviewCount}
        hours={studio.hours}
        noindex={studio.listedOnDiscover === false}
      />

      <GalleryLightbox
        imageUrl={lightboxUrl}
        studioName={studio.name}
        onClose={() => setLightboxUrl(null)}
      />

      <PublicPageHeader />

      {/* Hero. FU2: the text layer sets the height (at least h-72, as before) and the cover sits behind it, so a long
          studio name at 200% text grows the hero downwards instead of being cut off at its top. */}
      <div className="relative bg-zinc-900 overflow-hidden">
        {studio.coverImageUrl ? (
          <img
            src={studio.coverImageUrl}
            alt={`${studio.name} cover`}
            className="absolute inset-0 w-full h-full object-cover"
          />
        ) : (
          <div
            className="absolute inset-0 w-full h-full bg-gradient-to-br from-zinc-800 to-zinc-900
                       flex items-center justify-center"
            aria-hidden="true"
          >
            <span className="text-6xl font-bold text-white/10 select-none">
              {studio.name.split(/\s+/).map((w) => w[0]).join("").slice(0, 2).toUpperCase()}
            </span>
          </div>
        )}
        <div
          className="relative min-h-72 bg-gradient-to-t from-black/70 via-black/20 to-transparent
                     flex flex-col justify-end px-6 py-6"
        >
          <h1 className="text-3xl font-bold text-white tracking-tight drop-shadow-lg [overflow-wrap:anywhere]">
            {studio.name}
          </h1>
        </div>
      </div>

      {/* Content */}
      <div className="flex-1 max-w-6xl mx-auto w-full px-4 py-8">
        <button
          type="button"
          onClick={handleBack}
          className="inline-flex items-center gap-1 text-sm text-muted-foreground
                     hover:text-foreground transition-colors mb-6
                     py-2 -my-2 min-h-[44px]"
          aria-label={canGoBack ? "Go back" : "Back to studio discovery"}
        >
          <ChevronLeft className="h-3.5 w-3.5" aria-hidden="true" />
          {canGoBack ? "Back" : "Browse studios"}
        </button>

        <div className="grid grid-cols-1 page-lg:grid-cols-[1fr_300px] gap-8 page-lg:gap-12 items-start">

          {/* Left: main content */}
          <div className="space-y-10">

            <div className="space-y-3">
              <div className="flex items-center gap-1.5 text-sm text-muted-foreground">
                <MapPin className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
                <span>
                  {studio.addressLine1
                    ? `${studio.addressLine1}${studio.addressLine2 ? `, ${studio.addressLine2}` : ""}, ${studio.city}`
                    : studio.city}
                </span>
              </div>

              {studio.reviewCount > 0 && (
                <div className="flex items-center gap-2">
                  <StarRating value={Math.round(studio.averageRating ?? 0)} />
                  <span className="text-sm text-muted-foreground">
                    {studio.averageRating?.toFixed(1)} · {studio.reviewCount}{" "}
                    review{studio.reviewCount !== 1 ? "s" : ""}
                  </span>
                </div>
              )}

              {studio.description && (
                <p className="text-sm text-muted-foreground leading-relaxed">
                  {studio.description}
                </p>
              )}
            </div>

            {studio.artists.length > 0 && (
              <section aria-labelledby="artists-heading">
                <div className="flex items-center gap-2.5 mb-4">
                  <h2
                    id="artists-heading"
                    className="text-lg font-semibold flex items-center gap-2"
                  >
                    <Users className="h-5 w-5 text-muted-foreground/70" aria-hidden="true" />
                    Artists
                  </h2>
                  <span className="text-sm text-muted-foreground">
                    ({studio.artists.length})
                  </span>
                </div>
                <div className="grid grid-cols-1 gap-3 page-md:grid-cols-2">
                  {studio.artists.map((a) => (
                    <ArtistCard key={a.artistId} artist={a} />
                  ))}
                </div>
              </section>
            )}

            {studio.galleryImages.length > 0 && (
              <section aria-labelledby="gallery-heading">
                <div className="flex items-center gap-2.5 mb-4">
                  <h2
                    id="gallery-heading"
                    className="text-lg font-semibold flex items-center gap-2"
                  >
                    <Images className="h-5 w-5 text-muted-foreground/70" aria-hidden="true" />
                    Portfolio
                  </h2>
                  <span className="text-sm text-muted-foreground">
                    ({studio.galleryImages.length})
                  </span>
                </div>
                <div className="columns-2 page-md:columns-3 gap-3">
                  {studio.galleryImages.map((url, i) => (
                    <button
                      key={url}
                      type="button"
                      onClick={() => setLightboxUrl(url)}
                      className="mb-3 break-inside-avoid block w-full group relative
                                 overflow-hidden rounded-lg cursor-zoom-in
                                 focus-visible:outline-hidden focus-visible:ring-2
                                 focus-visible:ring-ring focus-visible:ring-offset-1"
                      aria-label={`View portfolio image ${i + 1} of ${studio.galleryImages.length}`}
                    >
                      <img
                        src={url}
                        alt={`Tattoo portfolio work at ${studio.name} — image ${i + 1}`}
                        loading={i < 6 ? "eager" : "lazy"}
                        decoding="async"
                        className="w-full object-cover transition-transform duration-300
                                   group-hover:scale-[1.03]"
                      />
                      <div
                        className="absolute inset-0 bg-black/0 group-hover:bg-black/20
                                   transition-colors duration-200"
                      />
                    </button>
                  ))}
                </div>
              </section>
            )}

            <ReviewSection slug={studio.slug} target="studio" token={token} canRespond={canRespond} />

            {canFileReport && (
              <div className="text-center">
                <button
                  type="button"
                  onClick={() => setReportOpen(true)}
                  className="text-xs text-muted-foreground hover:text-muted-foreground
                             underline underline-offset-2 transition-colors"
                >
                  Report this studio
                </button>
              </div>
            )}
          </div>

          {/* Right: sticky sidebar */}
          <aside className="page-lg:sticky page-lg:top-[72px] space-y-4">

            <div className="rounded-xl border bg-muted/10 p-5 space-y-4">
              {studio.showBookingCta && (
                <Button
                  className="w-full bg-primary hover:bg-primary-hover
                             text-primary-foreground border-0 min-h-[44px] text-sm font-semibold"
                  asChild
                >
                  <Link to={ctaUrl}>Book an Appointment</Link>
                </Button>
              )}

              {studio.phoneNumber && (
                <a
                  href={`tel:${studio.phoneNumber}`}
                  className="flex items-center gap-2 text-sm text-muted-foreground
                             hover:text-foreground transition-colors min-h-[44px]"
                  aria-label={`Call ${studio.name} at ${studio.phoneNumber}`}
                >
                  <Phone className="h-4 w-4 shrink-0" aria-hidden="true" />
                  {studio.phoneNumber}
                </a>
              )}

              {studio.socialLinks.map((link) => {
                const Icon = SOCIAL_LINK_ICON;
                const label = SOCIAL_PLATFORM_LABEL[link.platform] ?? link.platform;
                return (
                  <a
                    key={link.platform}
                    href={link.profileUrl}
                    target="_blank"
                    rel="noopener noreferrer"
                    className="flex items-center gap-2 text-sm text-muted-foreground
                               hover:text-foreground transition-colors min-h-[44px]"
                    aria-label={`${studio.name} on ${label}`}
                  >
                    <Icon className="h-4 w-4 shrink-0" aria-hidden="true" />
                    <span className="font-medium">{label}</span>
                    @{link.handle}
                    {link.isVerified && <VerifiedSocialBadge platform={label} />}
                  </a>
                );
              })}

              {hasPinnedLocation(studio.latitude, studio.longitude) ? (
                <a
                  href={buildGoogleMapsDirectionsUrl(studio.latitude, studio.longitude)}
                  target="_blank"
                  rel="noopener noreferrer"
                  className="flex items-center gap-2 text-sm text-muted-foreground
                             hover:text-foreground transition-colors min-h-[44px]"
                  aria-label={`Get Directions — ${studio.addressLine1 ?? studio.city} — opens Google Maps`}
                >
                  <MapPin className="h-4 w-4 shrink-0" aria-hidden="true" />
                  Get Directions — {studio.addressLine1 ?? studio.city}
                </a>
              ) : (
                <div className="flex items-center gap-2 text-sm text-muted-foreground">
                  <MapPin className="h-4 w-4 shrink-0" aria-hidden="true" />
                  {studio.addressLine1 ?? studio.city}
                </div>
              )}

              <StudioHoursDisplay hours={studio.hours} />
            </div>

            <p className="text-xs text-muted-foreground text-center px-1">
              Booking requests go directly to the studio.
            </p>
          </aside>
        </div>
      </div>

      <footer className="py-4 text-center text-xs text-foreground/65 border-t mt-auto">
        <a
          href="https://app.tattooos.co"
          target="_blank"
          rel="noopener noreferrer"
          className="hover:text-foreground/80 hover:underline transition-colors"
        >
          Powered by TattooOS
        </a>
      </footer>

      {/* Below page-lg the aside's Book button stacks after the portfolio, so it was off screen at every width under
          1100. The same bar as the artist page, gated and linked the same way as the aside's button. */}
      {studio.showBookingCta && <QuickBookBar to={ctaUrl} label="Book an Appointment" />}

      {canFileReport && (
        <ConductReportDialog
          open={reportOpen}
          onOpenChange={setReportOpen}
          target={{ kind: "studio", slug: studio.slug, name: studio.name }}
        />
      )}
    </div>
  );
}
