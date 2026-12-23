import { useEffect, useMemo, useRef, useState } from "react";
import { Link, useParams } from "react-router-dom";
import { Images, Sparkles, X, ZoomIn } from "lucide-react";
import { Button }   from "@/shared/components/ui/button";
import { Skeleton } from "@/shared/components/ui/skeleton";
import {
  Dialog,
  DialogContent,
  DialogTitle,
} from "@/shared/components/ui/dialog";
import { StarRating }  from "@/shared/components/ui/StarRating";
import { Money } from "@/shared/components/Money";
import type { MoneyStudio } from "@/shared/hooks/useEurAllRate";
import { useAppSelector } from "@/app/hooks";
import {
  useGetPublicArtistQuery,
  useRecordArtistViewMutation,
  useGetArtistInstagramPostsQuery,
  useGetDesignCatalogQuery,
  type ArtistPortfolioImage,
  type DesignCatalogItemResponse,
} from "../publicApi";
import { cn }                      from "@/shared/utils/cn";
import { useDocumentMeta }         from "@/shared/utils/useDocumentMeta";
import { useStructuredData }       from "@/shared/utils/useStructuredData";
import { VerifiedSocialBadge } from "@/shared/components/VerifiedSocialBadge";
import { SOCIAL_PLATFORM_LABEL } from "@/shared/utils/socialPlatforms";
import { useIsClientRole } from "@/shared/hooks/useIsClientRole";
import { ConductReportDialog } from "@/features/conduct-reports/components/ConductReportDialog";
import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import { SITE_URL } from "@/shared/constants/legalEntity";
import { ALL_STYLES, emptyWorkHeading, FILTER_STYLE } from "../discoverCopy";
import { CONTAINER } from "../publicLayout";
import { CATEGORIES } from "./categoryConstants";
import { CategoryTabs } from "./CategoryTabs";
import { ClientPageBackLink } from "./ClientPageBackLink";
import { ClientPageLayout } from "./ClientPageLayout";
import { FilterChips } from "./FilterChips";
import { PublicInstagramSection } from "./PublicInstagramSection";
import { PublicPageProblem } from "./PublicPageProblem";
import { QuickBookBar } from "./QuickBookBar";
import { ReviewSection } from "./ReviewSection";
import { ArtistAvatar } from "./studio-page/ArtistAvatar";
import { ArtistBookingCard } from "./studio-page/ArtistBookingCard";
import { STANDALONE_LINK } from "./studio-page/linkStyles";
import { ReportLink } from "./studio-page/ReportLink";
import { SectionHeading } from "./studio-page/SectionHeading";
import { useNextOpenTime } from "./studio-page/useNextOpenTime";

// ── Document meta ──────────────────────────────────────────────────────────────

function ArtistMeta({
  name, slug, bio, coverImage, noindex,
}: {
  name: string; slug: string; bio: string | null; coverImage?: string; noindex: boolean;
}) {
  useDocumentMeta({
    title:       `${name} — Tattoo Artist on TattooOS`,
    description: bio ?? `View the tattoo portfolio of ${name}.`,
    ogImage:     coverImage,
    canonical:   `${SITE_URL}/artist/${slug}`,
    noindex,
  });
  useStructuredData({
    "@context":  "https://schema.org",
    "@type":     "Person",
    jobTitle:    "Tattoo Artist",
    name,
    description: bio ?? undefined,
    image:       coverImage,
    url:         `${SITE_URL}/artist/${slug}`,
  });
  return null;
}

// ── Style filter chips ─────────────────────────────────────────────────────────

// Shared with PortfolioFeed.tsx and TattooIntakeFields.tsx — see tattooStyles.ts.
const STYLES = TATTOO_STYLE_OPTIONS;

// ── Specialization chips ───────────────────────────────────────────────────────

function SpecializationChips({ value }: { value: string[] }) {
  if (value.length === 0) return null;
  return (
    <div className="flex flex-wrap gap-2">
      {value.map((tag) => (
        <span
          key={tag}
          className="rounded-md border border-rule px-3 py-1 text-muted-foreground"
        >
          {TATTOO_STYLE_OPTIONS.find((o) => o.value === tag)?.label ?? tag}
        </span>
      ))}
    </div>
  );
}

// ── Rating summary ─────────────────────────────────────────────────────────────

function RatingSummary({
  averageRating, reviewCount, onWriteReview,
}: {
  averageRating: number | null;
  reviewCount:   number;
  onWriteReview: () => void;
}) {
  // Five empty stars read as a rating of zero.
  if (reviewCount === 0) return null;
  return (
    <div className="flex flex-wrap items-center gap-x-3">
      <StarRating value={Math.round(averageRating ?? 0)} />
      <span className="text-muted-foreground">
        {averageRating?.toFixed(1)} · {reviewCount} review{reviewCount !== 1 ? "s" : ""}
      </span>
      <button type="button" onClick={onWriteReview} className={STANDALONE_LINK}>
        Leave a review
      </button>
    </div>
  );
}

// ── Profile Strength nudge (own profile only) ──────────────────────────────────

function ProfileStrengthNudge({
  hasBio, hasAvatar, hasSpecializations, hasPortfolio, hasRate,
}: {
  hasBio:             boolean;
  hasAvatar:          boolean;
  hasSpecializations: boolean;
  hasPortfolio:       boolean;
  hasRate:            boolean;
}) {
  const items = [hasBio, hasAvatar, hasSpecializations, hasPortfolio, hasRate];
  const done  = items.filter(Boolean).length;
  const total = items.length;
  const pct   = Math.round((done / total) * 100);

  if (pct === 100) return null;

  const missing: string[] = [];
  if (!hasBio)             missing.push("Add a bio");
  if (!hasAvatar)          missing.push("Upload a profile photo");
  if (!hasSpecializations) missing.push("Add your specialties");
  if (!hasPortfolio)       missing.push("Upload at least 1 portfolio image");
  if (!hasRate)            missing.push("Set your hourly rate");

  return (
    <div className="space-y-3 rounded-lg border border-warning-text/40 bg-warning-text/10 p-4">
      <div className="flex flex-wrap items-center justify-between gap-x-3 text-warning-text">
        <p className="font-semibold">
          Profile {pct}% complete
        </p>
        <span className="text-sm">{done}/{total} sections</span>
      </div>

      <div className="h-1.5 overflow-hidden rounded-full bg-warning-text/25">
        <div
          className="h-full rounded-full bg-warning-text transition-all duration-500"
          style={{ width: `${pct}%` }}
          aria-valuenow={pct}
          aria-valuemin={0}
          aria-valuemax={100}
          role="progressbar"
          aria-label="Profile completion"
        />
      </div>

      <ul className="space-y-1">
        {missing.map((action) => (
          <li key={action} className="flex items-center gap-1.5 text-sm">
            <span aria-hidden="true">·</span>
            {action}
          </li>
        ))}
      </ul>

      <p className="text-sm text-muted-foreground">
        Only visible to you. Complete your profile to attract more clients.
      </p>
    </div>
  );
}

// ── Flash catalog ────────────────────────────────────────────────────────────

function FlashCatalogCard({ item, ctaUrl, countryCode }: {
  item: DesignCatalogItemResponse; ctaUrl: string; countryCode: string | undefined;
}) {
  return (
    <div className="flex h-full flex-col overflow-hidden rounded-lg border border-rule bg-card">
      {item.imageUrl ? (
        <img
          src={item.imageUrl}
          alt={item.title}
          className="aspect-square w-full object-cover"
          loading="lazy"
        />
      ) : (
        <div className="aspect-square w-full bg-muted flex items-center justify-center">
          <Sparkles className="h-6 w-6 text-muted-foreground/40" aria-hidden="true" />
        </div>
      )}
      <div className="flex flex-1 flex-col gap-2 p-3">
        <p className="font-medium [overflow-wrap:anywhere]">{item.title}</p>
        {item.price != null && (
          <p className="text-muted-foreground">
            <Money amount={item.price} currency={item.currency}
              studio={{ countryCode, currency: item.currency } satisfies MoneyStudio} />
          </p>
        )}
        <Button asChild wrapLabel variant="outline" className="mt-auto min-h-11 w-full px-3 text-base">
          <Link to={ctaUrl} state={{ flashDesignId: item.id, flashDesignTitle: item.title, flashDesignImageUrl: item.imageUrl }}>
            Book this design
          </Link>
        </Button>
      </div>
    </div>
  );
}

// ── Portfolio masonry ──────────────────────────────────────────────────────────

function PortfolioGrid({
  images, artistName, onImageClick, emptyMessage,
}: {
  images:        ArtistPortfolioImage[];
  artistName:    string;
  onImageClick:  (item: ArtistPortfolioImage) => void;
  emptyMessage?: string;
}) {
  if (images.length === 0) {
    return (
      <div className="flex flex-col items-center gap-3 rounded-lg border border-dashed border-border px-4 py-16 text-center">
        <Images className="h-8 w-8 text-muted-foreground" aria-hidden="true" />
        <p className="text-muted-foreground">
          {emptyMessage ?? "No portfolio images yet."}
        </p>
      </div>
    );
  }

  return (
    <div className="columns-2 gap-2 page-md:columns-3">
      {images.map((item, i) => (
        <button
          key={item.imageId}
          type="button"
          onClick={() => onImageClick(item)}
          className="mb-2 break-inside-avoid block w-full group relative
                     overflow-hidden rounded-lg cursor-zoom-in
                     focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring
                     focus-visible:ring-offset-1 focus-visible:ring-offset-background"
          aria-label={`View portfolio image ${i + 1} of ${images.length} by ${artistName}`}
        >
          <img
            src={item.imageUrl}
            alt={`Tattoo by ${artistName} — image ${i + 1}`}
            loading={i < 6 ? "eager" : "lazy"}
            decoding="async"
            className="min-h-11 w-full object-cover transition-transform duration-300
                       group-hover:scale-[1.03]"
          />
          <div
            className="absolute inset-0 bg-black/0 group-hover:bg-black/25
                       transition-colors duration-200
                       flex items-center justify-center"
          >
            <ZoomIn
              className="h-6 w-6 text-white drop-shadow-lg
                         opacity-0 group-hover:opacity-100 transition-opacity duration-200"
              aria-hidden="true"
            />
          </div>
        </button>
      ))}
    </div>
  );
}

// ── Lightbox ───────────────────────────────────────────────────────────────────

interface LightboxItem {
  imageId:  string;
  imageUrl: string;
}

function Lightbox({
  item, artistName, artistSlug, token, onClose,
}: {
  item:       LightboxItem | null;
  artistName: string;
  artistSlug: string;
  token:      string | null;
  onClose:    () => void;
}) {
  return (
    <Dialog open={!!item} onOpenChange={(open) => { if (!open) onClose(); }}>
      <DialogContent
        className="max-w-3xl w-full p-0 overflow-hidden"
        aria-label={`Portfolio image by ${artistName}`}
        aria-describedby={undefined}
      >
        {item && (
          // md:, not page-md: the split is sized to this dialog's own max-w-3xl (768px), not to the page (6e).
          <div className="grid md:grid-cols-2">
            <DialogTitle className="sr-only">Portfolio image by {artistName}</DialogTitle>

            <div className="bg-black flex items-center justify-center min-h-[240px]">
              <img
                src={item.imageUrl}
                alt={`Tattoo portfolio by ${artistName}`}
                className="w-full h-auto max-h-[70vh] object-contain"
              />
            </div>

            <div className="p-5 overflow-y-auto max-h-[70vh] space-y-4">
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

              <ReviewSection
                slug={artistSlug}
                target="tattoo"
                token={token}
                imageId={item.imageId}
              />
            </div>
          </div>
        )}
      </DialogContent>
    </Dialog>
  );
}

// ── Skeleton ───────────────────────────────────────────────────────────────────

const COLUMNS = "grid grid-cols-1 items-start gap-10 page-lg:grid-cols-[320px_minmax(0,1fr)] page-lg:gap-18";

function ArtistPageSkeleton() {
  return (
    <ClientPageLayout>
      <div role="status" aria-label="Loading artist profile" className={cn(CONTAINER, "pt-3 pb-18")}>
        <div className="flex h-11 items-center"><Skeleton className="h-4 w-32" /></div>
        <div className={cn(COLUMNS, "pt-2")}>
          <div className="space-y-5">
            <div className="flex items-center gap-4 page-lg:block page-lg:space-y-5">
              <Skeleton className="h-16 w-16 shrink-0 rounded-full page-lg:h-24 page-lg:w-24" />
              <div className="min-w-0 flex-1 space-y-3">
                <Skeleton className="h-9 w-48 max-w-full" />
                <Skeleton className="h-5 w-40 max-w-full" />
              </div>
            </div>
            <Skeleton className="h-9 w-full" />
            <Skeleton className="h-12 w-full page-lg:h-40" />
          </div>
          <div className="columns-2 gap-2 page-md:columns-3">
            {["h-52", "h-40", "h-64", "h-48", "h-60", "h-44"].map((h) => (
              <Skeleton key={h} className={`mb-2 w-full break-inside-avoid ${h}`} />
            ))}
          </div>
        </div>
      </div>
    </ClientPageLayout>
  );
}

// ── Main page ──────────────────────────────────────────────────────────────────

export function ArtistPortfolioPage() {
  const { slug = "" }  = useParams<{ slug: string }>();
  const token          = useAppSelector((s) => s.auth.token);
  const reviewsRef     = useRef<HTMLDivElement>(null);
  const [lightboxItem, setLightboxItem] = useState<LightboxItem | null>(null);
  const [activeStyle,  setActiveStyle]  = useState<string>("");
  const [activeCategory, setActiveCategory] = useState<string>("");
  const [reportOpen,   setReportOpen]   = useState(false);
  const canFileReport  = useIsClientRole();

  // currentData, not data: data keeps the artist of the address before this one.
  const { currentData: artist, error, isFetching, refetch } = useGetPublicArtistQuery(slug, { skip: !slug });

  const { data: instagramPosts = [], isLoading: instagramLoading } = useGetArtistInstagramPostsQuery(slug, { skip: !slug });

  const { data: studioDesignCatalog = [] } = useGetDesignCatalogQuery(
    artist?.studioSlug ?? "", { skip: !artist?.studioSlug },
  );
  const flashCatalog = studioDesignCatalog.filter((item) => item.artistId === artist?.artistId);

  const next = useNextOpenTime({
    studioSlug: artist?.studioSlug ?? "", artistId: artist?.artistId, timeZone: artist?.studioTimezone,
    bookable: artist?.showBookingCta === true,
  });

  const [recordView] = useRecordArtistViewMutation();

  // Track portfolio view for discovery feed ranking.
  useEffect(() => {
    if (!slug) return;
    void recordView(slug);
  }, [slug, recordView]);

  // Styles derived from the loaded data, not the global list — no dead chips.
  const availableStyles = useMemo(() => {
    if (!artist) return [];
    const seen = new Set(artist.portfolioImages.map((p) => p.style).filter(Boolean));
    return STYLES.filter(({ value }) => seen.has(value));
  }, [artist]);

  const availableCategories = useMemo(() => {
    if (!artist) return [];
    const seen = new Set(artist.portfolioImages.map((p) => p.category).filter(Boolean));
    return CATEGORIES.filter(({ value }) => value === "" || seen.has(value));
  }, [artist]);

  function scrollToReviews() {
    reviewsRef.current?.scrollIntoView({ behavior: "smooth", block: "start" });
  }

  if (!artist) {
    return error
      ? <PublicPageProblem what="artist" path={`/artist/${slug}`} error={error} retrying={isFetching} onRetry={() => void refetch()} />
      : <ArtistPageSkeleton />;
  }

  // Guest checkout (Decision #1/#13, 2026-08-31): /book itself branches on auth state, so an
  // unauthenticated visitor goes straight there instead of a forced /login hop — mirrors the
  // fix already applied to StudioPortfolioPage's own booking CTA. Found via manual browser
  // verification, 2026-09-02: this page's CTA was never updated when the guest checkout
  // feature shipped, so every anonymous visitor landing here was forced through login first.
  const ctaUrl = `/book?studio=${artist.studioSlug}&artist=${artist.slug}`;
  const firstName = artist.name.split(" ")[0];
  const bookLabel = `Book with ${firstName}`;

  const visibleImages = artist.portfolioImages.filter((p) =>
    (!activeStyle || p.style === activeStyle) &&
    (!activeCategory || p.category === activeCategory)
  );

  const activeStyleLabel = STYLES.find(({ value }) => value === activeStyle)?.label ?? activeStyle;
  // A visitor sees no empty box: the artist, on their own page, does, because it's where their work will go.
  const showPortfolio = artist.portfolioImages.length > 0 || artist.isOwnProfile;

  return (
    // Below page-lg the card with the Book button isn't beside the portfolio, and the bar carries it.
    <ClientPageLayout bar={artist.showBookingCta && <QuickBookBar to={ctaUrl} label={bookLabel} />}>
      <ArtistMeta
        name={artist.name}
        slug={artist.slug}
        bio={artist.bio}
        coverImage={artist.portfolioImages[0]?.imageUrl ?? artist.profileImageUrl ?? undefined}
        noindex={artist.listedOnDiscover === false}
      />

      <Lightbox
        item={lightboxItem}
        artistName={artist.name}
        artistSlug={artist.slug}
        token={token}
        onClose={() => setLightboxItem(null)}
      />

      <div className={cn(CONTAINER, "pt-3 pb-18")}>
        <ClientPageBackLink to={`/s/${artist.studioSlug}`} label={artist.studioName} />

        <div className={cn(COLUMNS, "pt-2")}>

          {/* LEFT: who they are, pinned beside the work */}
          <div className="min-w-0 space-y-5 page-lg:sticky page-lg:top-[5.5rem]">

            {/* Only the artist sees this: visitors are not told the studio chose to stay off Discover. */}
            {artist.isOwnProfile && artist.listedOnDiscover === false && (
              <p role="note" className="rounded-lg border border-rule bg-card p-4 text-sm text-muted-foreground">
                Your studio is not listed on Discover, so this page is left out of Discover and search
                engines. Your link still works: anyone you send it to can see your work and book you.
              </p>
            )}

            {artist.isOwnProfile && (
              <ProfileStrengthNudge
                hasBio={!!artist.bio}
                hasAvatar={!!artist.profileImageUrl}
                hasSpecializations={artist.specializations.length > 0}
                hasPortfolio={artist.portfolioImages.length > 0}
                hasRate={artist.hourlyRate != null}
              />
            )}

            {/* The basis is in rem: large text puts the name under the picture before it gets narrower than a word. */}
            <div className="flex flex-wrap items-center gap-4 page-lg:block page-lg:space-y-5">
              <ArtistAvatar
                name={artist.name}
                profileImageUrl={artist.profileImageUrl}
                className="h-16 w-16 text-xl page-lg:h-24 page-lg:w-24 page-lg:text-[2rem]"
              />
              <div className="min-w-0 flex-1 basis-48">
                <h1 className="text-[1.75rem] leading-[1.15] font-semibold tracking-[-0.02em] [overflow-wrap:anywhere] page-lg:text-[2.5rem]">
                  {artist.name}
                </h1>
                <p className="mt-1 text-muted-foreground [overflow-wrap:anywhere]">
                  at{" "}
                  <Link
                    to={`/s/${artist.studioSlug}`}
                    className="rounded-sm text-link underline underline-offset-4 transition-colors hover:text-foreground
                               focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
                  >
                    {artist.studioName}
                  </Link>
                  {artist.studioCity && `, ${artist.studioCity}`}
                </p>
              </div>
            </div>

            <RatingSummary
              averageRating={artist.averageRating}
              reviewCount={artist.reviewCount}
              onWriteReview={scrollToReviews}
            />

            {artist.bio && (
              <p className="max-w-prose whitespace-pre-wrap text-muted-foreground [overflow-wrap:anywhere]">{artist.bio}</p>
            )}

            {artist.specializations.length > 0 && (
              <SpecializationChips value={artist.specializations} />
            )}

            {artist.hourlyRate != null && (
              <p className="text-muted-foreground">
                From{" "}
                <span className="font-semibold text-foreground">
                  <Money amount={artist.hourlyRate} currency={artist.currency}
                  studio={{ countryCode: artist.countryCode, currency: artist.currency }} />/hr
                </span>
              </p>
            )}

            {artist.socialLinks.length > 0 && (
              <ul>
                {artist.socialLinks.map((link) => {
                  const label = SOCIAL_PLATFORM_LABEL[link.platform] ?? link.platform;
                  return (
                    <li key={link.platform} className="flex flex-wrap items-center gap-x-2">
                      <a href={link.profileUrl} target="_blank" rel="noopener noreferrer" className={STANDALONE_LINK}>
                        <span className="min-w-0 [overflow-wrap:anywhere]">
                          {label} @{link.handle} <span className="sr-only">(opens in a new tab)</span>
                        </span>
                      </a>
                      {link.isVerified && <VerifiedSocialBadge platform={label} />}
                    </li>
                  );
                })}
              </ul>
            )}

            {artist.showBookingCta && (
              <ArtistBookingCard next={next} timeZone={artist.studioTimezone} bookTo={ctaUrl} label={bookLabel} />
            )}
          </div>

          {/* RIGHT: portfolio + reviews */}
          <div className="min-w-0 space-y-12 page-lg:space-y-16">

            {showPortfolio && (
              <section aria-labelledby="portfolio-heading">
                <div className="mb-5 flex flex-wrap items-baseline gap-x-3">
                  <SectionHeading id="portfolio-heading">Portfolio</SectionHeading>
                  {artist.portfolioImages.length > 0 && (
                    <span className="text-muted-foreground">
                      ({artist.portfolioImages.length}{" "}
                      {artist.portfolioImages.length === 1 ? "image" : "images"})
                    </span>
                  )}
                </div>

                {availableCategories.length > 2 && (
                  <CategoryTabs
                    activeCategory={activeCategory}
                    onChange={setActiveCategory}
                    categories={availableCategories}
                    className="mb-4"
                  />
                )}

                {availableStyles.length > 1 && (
                  <FilterChips
                    label={FILTER_STYLE}
                    options={[{ value: "", label: ALL_STYLES }, ...availableStyles]}
                    value={activeStyle}
                    onChange={setActiveStyle}
                    className="mb-4"
                  />
                )}

                <PortfolioGrid
                  images={visibleImages}
                  artistName={artist.name}
                  onImageClick={(item) => setLightboxItem(item)}
                  emptyMessage={
                    activeCategory
                      ? `${emptyWorkHeading({ style: activeStyle ? activeStyleLabel : "", category: activeCategory, words: "", city: "", radius: "anywhere" })}.`
                      : activeStyle
                        ? `No ${activeStyleLabel} images yet.`
                        : undefined
                  }
                />
              </section>
            )}

            <PublicInstagramSection
              posts={instagramPosts}
              {...(showPortfolio ? {} : {
                heading: "Work",
                note:    `From ${firstName}’s Instagram`,
                empty:   instagramLoading ? null : <p className="text-muted-foreground [overflow-wrap:anywhere]">{firstName} hasn’t added any work yet.</p>,
              })}
            />

            {/* Without a time to book there is nothing to do with a flash design. */}
            {artist.showBookingCta && flashCatalog.length > 0 && (
              <section aria-labelledby="flash-heading">
                <SectionHeading id="flash-heading">Flash</SectionHeading>
                <div className="mt-5 grid grid-cols-2 gap-3 page-md:grid-cols-3">
                  {flashCatalog.map((item) => (
                    <FlashCatalogCard key={item.id} item={item} ctaUrl={ctaUrl} countryCode={artist.countryCode} />
                  ))}
                </div>
              </section>
            )}

            <div ref={reviewsRef} className="scroll-mt-6">
              <ReviewSection slug={artist.slug} target="artist" token={token} />
            </div>

            {canFileReport && <ReportLink onClick={() => setReportOpen(true)}>Report this artist</ReportLink>}
          </div>
        </div>
      </div>

      {canFileReport && (
        <ConductReportDialog
          open={reportOpen}
          onOpenChange={setReportOpen}
          target={{ kind: "artist", slug: artist.slug, name: artist.name }}
        />
      )}
    </ClientPageLayout>
  );
}
