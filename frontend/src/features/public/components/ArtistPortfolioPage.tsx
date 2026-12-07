import { useMemo, useRef, useState } from "react";
import { Link, useLocation, useNavigate, useParams } from "react-router-dom";
import {
  AtSign,
  ChevronLeft,
  Images,
  Sparkles,
  X,
  ZoomIn,
} from "lucide-react";
import { Button }   from "@/shared/components/ui/button";
import { QuickBookBar } from "./QuickBookBar";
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
import { useDocumentMeta }         from "@/shared/utils/useDocumentMeta";
import { useStructuredData }       from "@/shared/utils/useStructuredData";
import { ReviewSection }           from "./ReviewSection";
import { PublicPageHeader }        from "./PublicPageHeader";
import { useEffect } from "react";
import { VerifiedSocialBadge } from "@/shared/components/VerifiedSocialBadge";
import { SOCIAL_LINK_ICON, SOCIAL_PLATFORM_LABEL } from "@/shared/utils/socialPlatforms";
import { useIsClientRole } from "@/shared/hooks/useIsClientRole";
import { ConductReportDialog } from "@/features/conduct-reports/components/ConductReportDialog";
import { CategoryTabs } from "./CategoryTabs";
import { CATEGORIES } from "./categoryConstants";
import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import { SITE_URL } from "@/shared/constants/legalEntity";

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

// ── Avatar ─────────────────────────────────────────────────────────────────────

function ArtistAvatar({
  name, profileImageUrl,
}: {
  name: string; profileImageUrl: string | null;
}) {
  const initials = name
    .split(/\s+/)
    .filter(Boolean)
    .slice(0, 2)
    .map((w) => w[0]?.toUpperCase() ?? "")
    .join("");

  if (profileImageUrl) {
    return (
      <img
        src={profileImageUrl}
        alt={`Profile photo of ${name}`}
        className="h-24 w-24 rounded-full object-cover ring-2 ring-border/60"
      />
    );
  }

  return (
    <div
      className="h-24 w-24 rounded-full bg-gradient-to-br from-zinc-700 to-zinc-800
                 ring-2 ring-border/40 flex items-center justify-center"
      aria-hidden="true"
    >
      <span className="text-2xl font-bold text-white/25 select-none">{initials}</span>
    </div>
  );
}

// ── Style filter chips ─────────────────────────────────────────────────────────

// Shared with PortfolioFeed.tsx and TattooIntakeFields.tsx — see tattooStyles.ts.
const STYLES = TATTOO_STYLE_OPTIONS;

function chipClass(active: boolean): string {
  return `shrink-0 px-3 py-2 min-h-[44px] rounded-full text-xs font-medium
          border transition-colors whitespace-nowrap flex items-center
          ${active
            ? "bg-primary border-primary text-primary-foreground"
            : "border-border text-muted-foreground hover:text-foreground hover:border-border/80"
          }`;
}

// ── Specialization chips ───────────────────────────────────────────────────────

function SpecializationChips({ value }: { value: string[] }) {
  if (value.length === 0) return null;
  return (
    <div className="flex flex-wrap gap-1.5">
      {value.map((tag) => (
        <span
          key={tag}
          className="text-xs px-2.5 py-1 rounded-full
                     bg-muted/60 text-muted-foreground
                     border border-border/50"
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
  if (reviewCount === 0) {
    return (
      <div className="flex items-center gap-2">
        <StarRating value={0} />
        <button
          type="button"
          onClick={onWriteReview}
          className="text-xs text-link hover:text-foreground transition-colors
                     underline underline-offset-2"
        >
          Be the first to review
        </button>
      </div>
    );
  }
  return (
    <div className="flex items-center gap-2 flex-wrap">
      <StarRating value={Math.round(averageRating ?? 0)} />
      <span className="text-sm text-muted-foreground">
        {averageRating?.toFixed(1)} · {reviewCount} review{reviewCount !== 1 ? "s" : ""}
      </span>
      <button
        type="button"
        onClick={onWriteReview}
        className="text-xs text-link hover:text-foreground transition-colors
                   underline underline-offset-2 ml-auto"
      >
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
    <div className="rounded-lg border border-amber-800/50 bg-amber-500/10 dark:bg-amber-950/20 p-4 space-y-3">
      <div className="flex items-center justify-between">
        <p className="text-sm font-semibold text-warning-text dark:text-amber-300">
          Profile {pct}% complete
        </p>
        <span className="text-xs text-warning-text dark:text-amber-400/70">{done}/{total} sections</span>
      </div>

      <div className="h-1.5 rounded-full bg-amber-900/40 overflow-hidden">
        <div
          className="h-full rounded-full bg-amber-400 transition-all duration-500"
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
          <li key={action} className="flex items-center gap-1.5 text-xs text-foreground dark:text-amber-300/70">
            <span aria-hidden="true">·</span>
            {action}
          </li>
        ))}
      </ul>

      <p className="text-xs text-muted-foreground dark:text-amber-400/70">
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
    <div className="rounded-lg border overflow-hidden flex flex-col">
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
      <div className="p-2.5 space-y-1.5">
        <p className="text-xs font-medium truncate">{item.title}</p>
        {item.price != null && (
          <p className="text-xs text-muted-foreground">
            <Money amount={item.price} currency={item.currency}
              studio={{ countryCode, currency: item.currency } satisfies MoneyStudio} />
          </p>
        )}
        <Button asChild size="sm" variant="outline" className="w-full h-7 text-xs">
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
      <div className="flex flex-col items-center gap-3 py-16 text-center rounded-lg
                      border border-dashed border-border/50">
        <Images className="h-8 w-8 text-muted-foreground/30" aria-hidden="true" />
        <p className="text-sm text-muted-foreground">
          {emptyMessage ?? "No portfolio images yet."}
        </p>
      </div>
    );
  }

  return (
    <div className="columns-2 page-md:columns-3 gap-3">
      {images.map((item, i) => (
        <button
          key={item.imageId}
          type="button"
          onClick={() => onImageClick(item)}
          className="mb-3 break-inside-avoid block w-full group relative
                     overflow-hidden rounded-lg cursor-zoom-in
                     focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring
                     focus-visible:ring-offset-1"
          aria-label={`View portfolio image ${i + 1} of ${images.length} by ${artistName}`}
        >
          <img
            src={item.imageUrl}
            alt={`Tattoo by ${artistName} — image ${i + 1}`}
            loading={i < 6 ? "eager" : "lazy"}
            decoding="async"
            className="w-full object-cover transition-transform duration-300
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
                className="absolute top-3 right-3 rounded-full bg-black/60 backdrop-blur-sm
                           p-1.5 text-white hover:bg-black/80 transition-colors"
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

function ArtistPageSkeleton() {
  return (
    <div
      className="min-h-screen bg-background"
      aria-label="Loading artist profile"
      aria-busy="true"
    >
      {/* Header placeholder */}
      <div className="h-[49px] border-b bg-background/95" aria-hidden="true" />

      <div className="max-w-6xl mx-auto px-4 py-8">
        <Skeleton className="h-4 w-32 mb-6" />

        <div className="grid grid-cols-1 page-lg:grid-cols-[340px_1fr] gap-8 page-lg:gap-12">
          <div className="space-y-5">
            <Skeleton className="h-24 w-24 rounded-full" />
            <Skeleton className="h-7 w-48" />
            <Skeleton className="h-4 w-24" />
            <Skeleton className="h-16 w-full" />
            <div className="flex gap-1.5">
              <Skeleton className="h-6 w-20 rounded-full" />
              <Skeleton className="h-6 w-24 rounded-full" />
            </div>
            <Skeleton className="h-11 w-full rounded-md" />
          </div>

          <div className="columns-2 page-md:columns-3 gap-3">
            {["h-52", "h-40", "h-64", "h-48", "h-60", "h-44"].map((h, i) => (
              <div key={i} className={`mb-3 break-inside-avoid ${h}`}>
                <Skeleton className="w-full h-full rounded-lg" />
              </div>
            ))}
          </div>
        </div>
      </div>
    </div>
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
  const navigate       = useNavigate();
  const location       = useLocation();

  // See StudioPortfolioPage — "default" is React Router's key for the first
  // history entry, meaning there's nothing in-app to go back to.
  const canGoBack = location.key !== "default";

  const { data: artist, isLoading, isError } =
    useGetPublicArtistQuery(slug, { skip: !slug });

  const { data: instagramPosts = [] } = useGetArtistInstagramPostsQuery(slug, { skip: !slug });

  const { data: studioDesignCatalog = [] } = useGetDesignCatalogQuery(
    artist?.studioSlug ?? "", { skip: !artist?.studioSlug },
  );
  const flashCatalog = studioDesignCatalog.filter((item) => item.artistId === artist?.artistId);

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
    return CATEGORIES.filter(({ value }) => value !== "" && seen.has(value));
  }, [artist]);

  function scrollToReviews() {
    reviewsRef.current?.scrollIntoView({ behavior: "smooth", block: "start" });
  }

  if (isLoading) return <ArtistPageSkeleton />;

  if (isError || !artist) {
    return (
      <div className="min-h-screen bg-background flex flex-col">
        <PublicPageHeader />
        <div className="flex flex-col items-center justify-center flex-1 gap-4">
          <p className="text-muted-foreground">Artist not found.</p>
          <Button variant="outline" asChild>
            <Link to="/discover">Browse artists</Link>
          </Button>
        </div>
      </div>
    );
  }

  // Guest checkout (Decision #1/#13, 2026-08-31): /book itself branches on auth state, so an
  // unauthenticated visitor goes straight there instead of a forced /login hop — mirrors the
  // fix already applied to StudioPortfolioPage's own booking CTA. Found via manual browser
  // verification, 2026-09-02: this page's CTA was never updated when the guest checkout
  // feature shipped, so every anonymous visitor landing here was forced through login first.
  const ctaUrl = `/book?studio=${artist.studioSlug}&artist=${artist.slug}`;
  const studioSlug = artist.studioSlug;

  function handleBack() {
    if (canGoBack) navigate(-1);
    else navigate(`/s/${studioSlug}`);
  }

  const visibleImages = artist.portfolioImages.filter((p) =>
    (!activeStyle || p.style === activeStyle) &&
    (!activeCategory || p.category === activeCategory)
  );

  const activeStyleLabel = STYLES.find(({ value }) => value === activeStyle)?.label ?? activeStyle;
  const activeCategoryLabel = CATEGORIES.find(({ value }) => value === activeCategory)?.label ?? activeCategory;

  return (
    <div className="min-h-screen bg-background flex flex-col">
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

      <PublicPageHeader />

      <div className="flex-1 max-w-6xl mx-auto w-full px-4 py-8 space-y-6">
        {/* Back link */}
        <button
          type="button"
          onClick={handleBack}
          className="inline-flex max-w-full items-center gap-1 text-left text-sm text-muted-foreground
                     hover:text-foreground transition-colors
                     py-2 -my-2 min-h-[44px]"
          aria-label={canGoBack ? "Go back" : `Back to ${artist.studioName}`}
        >
          <ChevronLeft className="h-3.5 w-3.5 shrink-0" aria-hidden="true" />
          {/* FU2: a long one-word studio name breaks instead of running past a 320px screen at 200% text. */}
          <span className="min-w-0 [overflow-wrap:anywhere]">{canGoBack ? "Back" : artist.studioName}</span>
        </button>

        {/* Two-column layout */}
        <div className="grid grid-cols-1 page-lg:grid-cols-[340px_1fr] gap-8 page-lg:gap-12 items-start">

          {/* LEFT: sticky profile panel */}
          <aside className="page-lg:sticky page-lg:top-[72px] space-y-5">

            {/* Only the artist sees this: visitors are not told the studio chose to stay off Discover. */}
            {artist.isOwnProfile && artist.listedOnDiscover === false && (
              <p role="note" className="rounded-lg border bg-muted/40 p-3 text-xs text-muted-foreground">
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

            <ArtistAvatar
              name={artist.name}
              profileImageUrl={artist.profileImageUrl}
            />

            <div className="space-y-1.5">
              <h1 className="text-2xl font-bold tracking-tight [overflow-wrap:anywhere]">{artist.name}</h1>
              <p className="text-sm text-muted-foreground [overflow-wrap:anywhere]">
                at{" "}
                <Link
                  to={`/s/${artist.studioSlug}`}
                  className="hover:text-foreground underline underline-offset-2 transition-colors"
                >
                  {artist.studioName}
                </Link>
              </p>
            </div>

            <RatingSummary
              averageRating={artist.averageRating}
              reviewCount={artist.reviewCount}
              onWriteReview={scrollToReviews}
            />

            {artist.bio && (
              <p className="text-sm text-muted-foreground leading-relaxed whitespace-pre-wrap">
                {artist.bio}
              </p>
            )}

            {artist.specializations.length > 0 && (
              <SpecializationChips value={artist.specializations} />
            )}

            {artist.hourlyRate != null && (
              <p className="text-sm text-muted-foreground">
                From{" "}
                <span className="font-semibold text-foreground">
                  <Money amount={artist.hourlyRate} currency={artist.currency}
                  studio={{ countryCode: artist.countryCode, currency: artist.currency }} />/hr
                </span>
              </p>
            )}

            {artist.socialLinks.length > 0 && (
              <div className="flex flex-col gap-1.5">
                {artist.socialLinks.map((link) => {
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
                      aria-label={`${artist.name} on ${label}`}
                    >
                      <Icon className="h-4 w-4 shrink-0" aria-hidden="true" />
                      <span className="font-medium">{label}</span>
                      @{link.handle}
                      {link.isVerified && <VerifiedSocialBadge platform={label} />}
                    </a>
                  );
                })}
              </div>
            )}

            {artist.showBookingCta && (
              <Button
                className="w-full bg-primary hover:bg-primary-hover
                           text-primary-foreground border-0 min-h-[44px] text-sm font-semibold"
                asChild
              >
                <Link to={ctaUrl}>
                  Book an Appointment
                </Link>
              </Button>
            )}

            <div className="rounded-lg border bg-muted/20 p-3.5 space-y-1">
              <p className="text-xs text-muted-foreground uppercase tracking-wide font-medium">
                Studio
              </p>
              <Link
                to={`/s/${artist.studioSlug}`}
                className="text-sm font-medium hover:underline underline-offset-2 [overflow-wrap:anywhere]"
              >
                {artist.studioName}
              </Link>
            </div>
          </aside>

          {/* RIGHT: portfolio + reviews */}
          <div className="space-y-12">

            <section aria-labelledby="portfolio-heading">
              <div className="flex items-center gap-2.5 mb-5">
                <h2 id="portfolio-heading" className="text-lg font-semibold flex items-center gap-2">
                  <Images className="h-5 w-5 text-muted-foreground/70" aria-hidden="true" />
                  Portfolio
                </h2>
                {artist.portfolioImages.length > 0 && (
                  <span className="text-sm text-muted-foreground">
                    ({artist.portfolioImages.length}{" "}
                    {artist.portfolioImages.length === 1 ? "image" : "images"})
                  </span>
                )}
              </div>

              {availableCategories.length > 1 && (
                <CategoryTabs
                  activeCategory={activeCategory}
                  onChange={setActiveCategory}
                  categories={[{ value: "", label: "All" }, ...availableCategories]}
                  className="mb-4"
                />
              )}

              {availableStyles.length > 1 && (
                <div
                  role="group"
                  aria-label="Filter by tattoo style"
                  className="flex items-center gap-1.5 overflow-x-auto scrollbar-none pb-1
                             -mx-4 px-4 sm:mx-0 sm:px-0 mb-4"
                >
                  <button
                    type="button" role="radio" aria-checked={activeStyle === ""}
                    onClick={() => setActiveStyle("")}
                    className={chipClass(activeStyle === "")}
                  >
                    All
                  </button>
                  {availableStyles.map(({ value, label }) => (
                    <button
                      key={value} type="button" role="radio"
                      aria-checked={activeStyle === value}
                      onClick={() => setActiveStyle(value)}
                      className={chipClass(activeStyle === value)}
                    >
                      {label}
                    </button>
                  ))}
                </div>
              )}

              <PortfolioGrid
                images={visibleImages}
                artistName={artist.name}
                onImageClick={(item) => setLightboxItem(item)}
                emptyMessage={
                  activeStyle && activeCategory
                    ? `No ${activeStyleLabel} ${activeCategoryLabel.toLowerCase()} yet.`
                    : activeStyle
                      ? `No ${activeStyleLabel} images yet.`
                      : activeCategory
                        ? `No ${activeCategoryLabel.toLowerCase()} yet.`
                        : undefined
                }
              />
            </section>

            {flashCatalog.length > 0 && (
              <section aria-labelledby="flash-heading" className="space-y-3">
                <h2 id="flash-heading" className="text-lg font-semibold flex items-center gap-2">
                  <Sparkles className="h-5 w-5 text-muted-foreground/70" aria-hidden="true" />
                  Flash
                </h2>
                <div className="grid grid-cols-2 gap-3 page-md:grid-cols-3">
                  {flashCatalog.map((item) => (
                    <FlashCatalogCard key={item.id} item={item} ctaUrl={ctaUrl} countryCode={artist.countryCode} />
                  ))}
                </div>
              </section>
            )}

            {instagramPosts.length > 0 && (
              <section aria-labelledby="instagram-heading" className="space-y-3">
                <h2
                  id="instagram-heading"
                  className="text-sm font-semibold flex items-center gap-2 text-muted-foreground"
                >
                  <AtSign className="h-4 w-4" aria-hidden="true" />
                  Instagram
                </h2>
                <div className="grid grid-cols-2 gap-2 page-md:grid-cols-3">
                  {instagramPosts.map((post) => (
                    <img
                      key={post.id}
                      src={post.mediaUrl ?? post.thumbnailUrl ?? ""}
                      alt={post.caption?.slice(0, 80) ?? "Portfolio photo"}
                      className="aspect-square w-full object-cover rounded-md"
                      loading="lazy"
                    />
                  ))}
                </div>
              </section>
            )}

            <div ref={reviewsRef}>
              <ReviewSection slug={artist.slug} target="artist" token={token} />
            </div>

            {canFileReport && (
              <div className="text-center">
                <button
                  type="button"
                  onClick={() => setReportOpen(true)}
                  className="text-xs text-muted-foreground hover:text-muted-foreground
                             underline underline-offset-2 transition-colors"
                >
                  Report this artist
                </button>
              </div>
            )}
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

      {/* Below page-lg the page's own Book button sits after the portfolio; this keeps one on screen. Its spacer
          ends the page, so the footer is never under it (the old pb-20 padded the content, not the footer). */}
      {artist.showBookingCta && <QuickBookBar to={ctaUrl} label={`Book with ${artist.name.split(" ")[0]}`} />}
    </div>
  );
}
