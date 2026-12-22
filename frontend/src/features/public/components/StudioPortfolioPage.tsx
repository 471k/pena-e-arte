import { useState } from "react";
import { Link, useLocation, useNavigate, useParams } from "react-router-dom";
import { ChevronLeft, Images, Info, X } from "lucide-react";
import { Button }            from "@/shared/components/ui/button";
import { Skeleton }          from "@/shared/components/ui/skeleton";
import {
  Dialog,
  DialogContent,
  DialogTitle,
} from "@/shared/components/ui/dialog";
import { SiteFooter }              from "@/shared/components/SiteFooter";
import { useAppSelector }          from "@/app/hooks";
import { useDocumentMeta }         from "@/shared/utils/useDocumentMeta";
import { useStructuredData }       from "@/shared/utils/useStructuredData";
import { hasPinnedLocation }       from "@/shared/utils/googleMaps";
import { cn }                      from "@/shared/utils/cn";
import { useIsClientRole }         from "@/shared/hooks/useIsClientRole";
import { ConductReportDialog }     from "@/features/conduct-reports/components/ConductReportDialog";
import { SITE_URL }                from "@/shared/constants/legalEntity";
import {
  useGetPublicDepositRuleQuery, useGetPublicServicesQuery, useGetPublicStudioQuery,
  type PublicStudioHoursResponse,
} from "../publicApi";
import { PublicPageHeader }        from "./PublicPageHeader";
import { QuickBookBar }            from "./QuickBookBar";
import { ReviewSection }           from "./ReviewSection";
import { HowBookingWorks }         from "./studio-page/HowBookingWorks";
import { SectionHeading }          from "./studio-page/SectionHeading";
import { depositCanApply }         from "./studio-page/servicePricing";
import { StudioArtists }           from "./studio-page/StudioArtists";
import { StudioContact, StudioQuickActions } from "./studio-page/StudioContact";
import { StudioHoursDetails, StudioHoursPanel } from "./studio-page/StudioHours";
import { StudioServices }          from "./studio-page/StudioServices";
import { PAGE_WIDTH, StudioTop }   from "./studio-page/StudioTop";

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

// The same rows as the loaded page: header, back link, the band with its 72px tile, the phone's buttons, two columns.
function StudioPageSkeleton() {
  return (
    <div className="min-h-screen bg-background" aria-label="Loading studio page" aria-busy="true">
      <div className="h-[57px] border-b bg-background/95" aria-hidden="true" />
      <div className={cn(PAGE_WIDTH, "flex h-11 items-center")}><Skeleton className="h-4 w-24" /></div>
      <div className="border-y bg-muted/40">
        <div className={cn(PAGE_WIDTH, "flex items-center gap-4 py-6")}>
          <Skeleton className="h-[72px] w-[72px] shrink-0 rounded-lg" />
          <div className="min-w-0 flex-1 space-y-2">
            <Skeleton className="h-8 w-56 max-w-full" />
            <Skeleton className="h-4 w-40 max-w-full" />
          </div>
        </div>
      </div>
      <div className={cn(PAGE_WIDTH, "flex gap-2 pt-4 page-lg:hidden")}>
        {Array.from({ length: 3 }).map((_, i) => <Skeleton key={i} className="h-14 flex-1 rounded-lg" />)}
      </div>
      <div className={cn(PAGE_WIDTH, "py-8")}>
        <div className="grid grid-cols-1 items-start gap-8 page-lg:grid-cols-[1fr_300px] page-lg:gap-12">
          <div className="space-y-6">
            <Skeleton className="h-7 w-32" />
            <Skeleton className="h-16 w-full" />
            <Skeleton className="h-7 w-32" />
            <Skeleton className="h-40 w-full rounded-lg" />
          </div>
          <Skeleton className="h-96 w-full rounded-xl max-page-lg:hidden" />
        </div>
      </div>
    </div>
  );
}

/** Back to where the visitor came from inside the app; for a visitor who opened the link directly, the studio list. */
function BackLink() {
  const navigate = useNavigate();
  const location = useLocation();
  // React Router gives the very first history entry key "default". Anything navigated to from within the app gets a
  // real key, and only then is there somewhere to go back to without leaving the site.
  const canGoBack = location.key !== "default";
  const className = `-ml-1 inline-flex min-h-11 items-center gap-1 rounded-sm px-1 text-sm text-muted-foreground
    transition-colors hover:text-foreground focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring`;
  const icon = <ChevronLeft className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />;

  return canGoBack
    ? <button type="button" onClick={() => navigate(-1)} className={className}>{icon}Back</button>
    : <Link to="/discover?tab=studios" className={className}>{icon}All studios</Link>;
}

export function StudioPortfolioPage() {
  const { slug = "" }  = useParams<{ slug: string }>();
  const token          = useAppSelector((s) => s.auth.token);
  const role           = useAppSelector((s) => s.auth.role);
  const tenantId       = useAppSelector((s) => s.auth.tenantId);
  const [lightboxUrl,  setLightboxUrl] = useState<string | null>(null);
  const [reportOpen,   setReportOpen]  = useState(false);
  const canFileReport  = useIsClientRole();

  const { data: studio, isLoading, isError } =
    useGetPublicStudioQuery(slug, { skip: !slug });
  // Asked for at once, not after the studio: the slug is all they need. If either fails, its part is left out;
  // booking still works, and the booking form reads both again.
  const { data: serviceList } = useGetPublicServicesQuery(slug, { skip: !slug });
  const { data: depositRule } = useGetPublicDepositRuleQuery(slug, { skip: !slug });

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
  const services = serviceList ?? [];
  const rule = depositRule ?? null;
  const hours = { hours: studio.hours, closures: studio.upcomingClosures ?? [], timeZone: studio.timezone };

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

      <div className={PAGE_WIDTH}><BackLink /></div>
      <StudioTop studio={studio} />

      {/* Below page-lg the side panel stacks after the reviews, so what a phone needs first stands here instead. */}
      <div className={cn(PAGE_WIDTH, "space-y-2 pt-4 page-lg:hidden")}>
        <StudioQuickActions studio={studio} />
        <StudioHoursDetails {...hours} />
      </div>

      <div className={cn(PAGE_WIDTH, "flex-1 py-8")}>
        <div className="grid grid-cols-1 items-start gap-8 page-lg:grid-cols-[1fr_300px] page-lg:gap-12">

          <div className="min-w-0 space-y-10">
            {studio.description && (
              <section aria-labelledby="about-heading">
                <SectionHeading id="about-heading" icon={Info}>About</SectionHeading>
                <p className="max-w-prose whitespace-pre-line text-sm leading-relaxed text-muted-foreground [overflow-wrap:anywhere]">
                  {studio.description}
                </p>
              </section>
            )}

            {studio.galleryImages.length > 0 && (
              <section aria-labelledby="gallery-heading">
                <SectionHeading id="gallery-heading" icon={Images}>Portfolio</SectionHeading>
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

            <StudioServices studio={studio} services={services} rule={rule} />

            {studio.showBookingCta && (
              <HowBookingWorks hasServices={services.length > 0} depositPossible={depositCanApply(services, rule)} />
            )}

            <StudioArtists studio={studio} />

            {/* The rating under the studio's name leads here; scroll-mt clears the pinned header. */}
            <div id="reviews" tabIndex={-1} className="scroll-mt-20 focus:outline-hidden">
              <ReviewSection slug={studio.slug} target="studio" token={token} canRespond={canRespond} />
            </div>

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

          <aside className="min-w-0 page-lg:sticky page-lg:top-[72px]">
            <div className="space-y-5 rounded-xl border bg-muted/10 p-5">
              {studio.showBookingCta && (
                <Button
                  className="w-full bg-primary hover:bg-primary-hover text-primary-foreground border-0 min-h-[44px]
                             text-sm font-semibold max-page-lg:hidden"
                  asChild
                >
                  <Link to={ctaUrl}>Book an appointment</Link>
                </Button>
              )}
              <StudioHoursPanel {...hours} className="max-page-lg:hidden" />
              <StudioContact studio={studio} />
            </div>
          </aside>
        </div>
      </div>

      {/* Not a second <footer>: SiteFooter is the page's one. This line stays whatever the studio's branding switch
          says, because the page is ours, on our domain (Decisions Log, 14 Nov 2026). */}
      <p className="border-t py-3 text-center text-xs text-muted-foreground">
        <a
          href="https://app.tattooos.co"
          target="_blank"
          rel="noopener noreferrer"
          className="underline-offset-2 transition-colors hover:text-foreground hover:underline"
        >
          Powered by TattooOS
        </a>
      </p>
      <SiteFooter />

      {/* Below page-lg the panel's Book button is hidden and this bar carries it. The same bar as the artist page,
          gated and linked the same way as the panel's button. */}
      {studio.showBookingCta && <QuickBookBar to={ctaUrl} label="Book an appointment" />}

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
