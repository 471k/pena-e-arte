import { useState } from "react";
import { useParams } from "react-router-dom";
import { X } from "lucide-react";
import { Skeleton }          from "@/shared/components/ui/skeleton";
import {
  Dialog,
  DialogContent,
  DialogTitle,
} from "@/shared/components/ui/dialog";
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
import { CONTAINER }               from "../publicLayout";
import { ClientPageBackLink }      from "./ClientPageBackLink";
import { ClientPageLayout }        from "./ClientPageLayout";
import { PublicPageProblem }       from "./PublicPageProblem";
import { QuickBookBar }            from "./QuickBookBar";
import { ReviewSection }           from "./ReviewSection";
import { HowBookingWorks }         from "./studio-page/HowBookingWorks";
import { REVIEWS_ID }              from "./studio-page/RatingLink";
import { ReportLink }              from "./studio-page/ReportLink";
import { SectionHeading }          from "./studio-page/SectionHeading";
import { depositCanApply }         from "./studio-page/servicePricing";
import { StudioArtists }           from "./studio-page/StudioArtists";
import { StudioPhoneBox, StudioSideCard } from "./studio-page/StudioBooking";
import { StudioQuestions, StudioQuickActions } from "./studio-page/StudioContact";
import { studioContactWays }       from "./studio-page/studioContactWays";
import { StudioServices }          from "./studio-page/StudioServices";
import { StudioTop }               from "./studio-page/StudioTop";
import { useNextOpenTime }         from "./studio-page/useNextOpenTime";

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
              className="absolute top-3 right-3 flex h-11 w-11 items-center justify-center rounded-full bg-black/60
                         text-white backdrop-blur-sm transition-colors hover:bg-black/80
                         focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
            >
              <X className="h-4 w-4" aria-hidden="true" />
            </button>
          </div>
        )}
      </DialogContent>
    </Dialog>
  );
}

const COLUMNS = "grid grid-cols-1 items-start gap-12 page-lg:grid-cols-[minmax(0,1fr)_320px] page-lg:gap-14";

// The same rows as the loaded page: back link, the 56 or 88px tile beside the name, the phone's buttons and box, columns.
function StudioPageSkeleton() {
  return (
    <ClientPageLayout>
      <div role="status" aria-label="Loading studio page" className={cn(CONTAINER, "pt-3 pb-18")}>
        <div className="flex h-11 items-center"><Skeleton className="h-4 w-24" /></div>
        <div className="flex items-center gap-4 pt-2 pb-5 page-md:gap-6 page-lg:border-b page-lg:border-rule page-lg:pb-8">
          <Skeleton className="h-14 w-14 shrink-0 page-md:h-[5.5rem] page-md:w-[5.5rem]" />
          <div className="min-w-0 flex-1 space-y-3">
            <Skeleton className="h-9 w-64 max-w-full" />
            <Skeleton className="h-5 w-48 max-w-full" />
          </div>
        </div>
        <div className="space-y-2 page-lg:hidden">
          <div className="flex gap-2">{[0, 1].map((i) => <Skeleton key={i} className="h-12 flex-1" />)}</div>
          <Skeleton className="h-[6.125rem] w-full" />
        </div>
        <div className={cn(COLUMNS, "pt-8")}>
          <div className="space-y-6">
            <Skeleton className="h-8 w-40 max-w-full" />
            <Skeleton className="h-16 w-full" />
            <Skeleton className="h-8 w-56 max-w-full" />
            <Skeleton className="h-40 w-full" />
          </div>
          <Skeleton className="h-96 w-full max-page-lg:hidden" />
        </div>
      </div>
    </ClientPageLayout>
  );
}

export function StudioPortfolioPage() {
  const { slug = "" }  = useParams<{ slug: string }>();
  const token          = useAppSelector((s) => s.auth.token);
  const role           = useAppSelector((s) => s.auth.role);
  const tenantId       = useAppSelector((s) => s.auth.tenantId);
  const [lightboxUrl,  setLightboxUrl] = useState<string | null>(null);
  const [reportOpen,   setReportOpen]  = useState(false);
  const canFileReport  = useIsClientRole();

  // currentData, not data: data keeps the studio of the address before this one.
  const { currentData: studio, error, isFetching, refetch } = useGetPublicStudioQuery(slug, { skip: !slug });
  // Asked for at once, not after the studio: the slug is all they need. If either fails, its part is left out;
  // booking still works, and the booking form reads both again.
  const { data: serviceList } = useGetPublicServicesQuery(slug, { skip: !slug });
  const { data: depositRule } = useGetPublicDepositRuleQuery(slug, { skip: !slug });
  const next = useNextOpenTime({
    studioSlug: slug, timeZone: studio?.timezone, bookable: studio?.showBookingCta === true,
  });

  if (!studio) {
    return error
      ? <PublicPageProblem what="studio" path={`/s/${slug}`} error={error} retrying={isFetching} onRetry={() => void refetch()} />
      : <StudioPageSkeleton />;
  }

  // Guest checkout (Decision #1/#13, 2026-08-31): /book itself now branches on auth state,
  // so an unauthenticated visitor goes straight there instead of a forced /login hop.
  const ctaUrl = `/book?studio=${studio.slug}`;
  const canRespond = role === "owner" && tenantId === studio.studioId;
  const services = serviceList ?? [];
  const rule = depositRule ?? null;
  const booking = { studio, next, bookTo: ctaUrl };

  return (
    // Below page-lg the card with the Book button isn't beside the page, and the bar carries it.
    <ClientPageLayout bar={studio.showBookingCta && <QuickBookBar to={ctaUrl} label="Book an appointment" />}>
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

      <div className={cn(CONTAINER, "pt-3")}><ClientPageBackLink to="/discover?tab=studios" label="All studios" /></div>
      <StudioTop studio={studio} />

      {/* Below page-lg: what a phone needs first stands here instead of beside the page. */}
      <div className={cn(CONTAINER, "space-y-2 page-lg:hidden", studio.coverImageUrl && "pt-5")}>
        <StudioQuickActions studio={studio} />
        <StudioPhoneBox {...booking} />
      </div>

      <div className={cn(CONTAINER, COLUMNS, "pt-8 pb-18")}>
        <div className="min-w-0 space-y-12 page-lg:space-y-16">
          {studio.description && (
            <section aria-labelledby="about-heading">
              <SectionHeading id="about-heading">About</SectionHeading>
              <p className="mt-3 max-w-prose whitespace-pre-line text-muted-foreground [overflow-wrap:anywhere]">
                {studio.description}
              </p>
            </section>
          )}

          {studio.galleryImages.length > 0 && (
            <section aria-labelledby="gallery-heading">
              <SectionHeading id="gallery-heading">Portfolio</SectionHeading>
              <div className="mt-5 columns-2 gap-2 page-md:columns-3">
                {studio.galleryImages.map((url, i) => (
                  <button
                    key={url}
                    type="button"
                    onClick={() => setLightboxUrl(url)}
                    className="mb-2 break-inside-avoid block w-full group relative
                               overflow-hidden rounded-lg cursor-zoom-in
                               focus-visible:outline-hidden focus-visible:ring-2
                               focus-visible:ring-ring focus-visible:ring-offset-1 focus-visible:ring-offset-background"
                    aria-label={`View portfolio image ${i + 1} of ${studio.galleryImages.length}`}
                  >
                    <img
                      src={url}
                      alt={`Tattoo portfolio work at ${studio.name} — image ${i + 1}`}
                      loading={i < 6 ? "eager" : "lazy"}
                      decoding="async"
                      className="min-h-11 w-full object-cover transition-transform duration-300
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

          <StudioArtists studio={studio} />

          {studio.showBookingCta && (
            <HowBookingWorks
              artists={studio.artists.length}
              hasServices={services.length > 0}
              depositPossible={depositCanApply(services, rule)}
            />
          )}

          {/* The rating under the studio's name leads here. The gap is on top of html's scroll-padding, which clears the header. */}
          <div id={REVIEWS_ID} tabIndex={-1} className="scroll-mt-6 focus:outline-hidden">
            <ReviewSection slug={studio.slug} target="studio" token={token} canRespond={canRespond} />
          </div>

          {/* On a computer this stands in the card. */}
          {studio.showBookingCta && studioContactWays(studio).length > 0 && (
            <section aria-labelledby="questions-heading-phone" className="page-lg:hidden">
              <SectionHeading id="questions-heading-phone">Questions?</SectionHeading>
              <div className="mt-2"><StudioQuestions studio={studio} /></div>
            </section>
          )}

          {canFileReport && <ReportLink onClick={() => setReportOpen(true)}>Report this studio</ReportLink>}
        </div>

        <div className="min-w-0 page-lg:sticky page-lg:top-[5.5rem] max-page-lg:hidden"><StudioSideCard {...booking} /></div>
      </div>

      {canFileReport && (
        <ConductReportDialog
          open={reportOpen}
          onOpenChange={setReportOpen}
          target={{ kind: "studio", slug: studio.slug, name: studio.name }}
        />
      )}
    </ClientPageLayout>
  );
}
