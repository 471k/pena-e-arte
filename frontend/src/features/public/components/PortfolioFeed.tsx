import { useEffect, useMemo, useState, type ReactNode } from "react";
import { Link } from "react-router-dom";
import { Bookmark, MapPin, X, ChevronLeft, ChevronRight } from "lucide-react";
import { Button, buttonVariants } from "@/shared/components/ui/button";
import { Badge }    from "@/shared/components/ui/badge";
import { Skeleton } from "@/shared/components/ui/skeleton";
import { ImageWithFallback } from "@/shared/components/ImageWithFallback";
import { StarRating } from "@/shared/components/ui/StarRating";
import {
  Dialog,
  DialogContent,
  DialogTitle,
} from "@/shared/components/ui/dialog";
import { useAppSelector } from "@/app/hooks";
import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import {
  useGetPortfolioFeedPagesInfiniteQuery,
  type PortfolioImageResponse,
  type PortfolioFeedPagesArgs,
} from "../publicApi";
import {
  useGetSavedImageIdsQuery,
  useSaveImageMutation,
  useUnsaveImageMutation,
} from "../savedImagesApi";
import { ReviewSection } from "./ReviewSection";
import { CategoryTabs } from "./CategoryTabs";
import { CATEGORIES } from "./categoryConstants";
import { SHOW_ALL_STYLES_LABEL, styleEmptyHeading } from "../discoverCopy";

// ── Props ─────────────────────────────────────────────────────────────────────

interface PortfolioFeedProps {
  lat:            number | null;
  lng:            number | null;
  radiusKm:       number;
  nearOnly:       boolean;
  keyword:        string;
  locationSource: "geo" | "default" | "search";
  locationLabel:  string;
  /** The style chip to start on (Discover's ?style=, LP3). Ignored unless it is one of TATTOO_STYLE_OPTIONS' values. */
  initialStyle?:  string;
  /** Told about every style chip change, so Discover can keep ?style= in step. */
  onStyleChange?: (style: string) => void;
  /**
   * The style, held by the page instead (REDESIGN-INK P2: Discover's one search field sets it too). When given, the
   * chips show it and report changes through onStyleChange; initialStyle is then unused.
   */
  style?:         string;
  /** Shown instead of the default "nothing here" message when the feed is empty (Discover's no-results, P2.6). */
  emptyState?:    ReactNode;
}

function isKnownStyle(value: string | undefined): value is string {
  return value !== undefined && TATTOO_STYLE_OPTIONS.some((option) => option.value === value);
}

// ── Style chips ───────────────────────────────────────────────────────────────

// Keep in sync with TattooStyle.cs constants on the backend.
const STYLES: ReadonlyArray<{ value: string; label: string }> = [
  { value: "", label: "All" },
  ...TATTOO_STYLE_OPTIONS,
];

interface StyleChipsProps {
  activeStyle: string;
  onChange:    (style: string) => void;
}

function StyleChips({ activeStyle, onChange }: StyleChipsProps) {
  return (
    <div
      role="group"
      aria-label="Filter by tattoo style"
      className="flex items-center gap-1.5 overflow-x-auto scrollbar-none pb-1
                 -mx-4 px-4 sm:mx-0 sm:px-0"
    >
      {STYLES.map(({ value, label }) => {
        const isActive = activeStyle === value;
        return (
          <button
            key={value}
            type="button"
            role="radio"
            aria-checked={isActive}
            onClick={() => onChange(value)}
            className={`shrink-0 px-3 py-2 min-h-[44px] rounded-full text-xs font-medium
                        border transition-colors whitespace-nowrap flex items-center
                        ${isActive
                          ? "bg-primary border-primary text-primary-foreground"
                          : "border-border text-muted-foreground hover:text-foreground hover:border-border/80"
                        }`}
          >
            {label}
          </button>
        );
      })}
    </div>
  );
}

// ── Skeleton ──────────────────────────────────────────────────────────────────

const SKELETON_HEIGHTS = [
  "h-52", "h-72", "h-64",
  "h-80", "h-48", "h-56",
  "h-60", "h-76", "h-44",
  "h-68", "h-52", "h-80",
] as const;

function PortfolioSkeleton() {
  return (
    <div
      className="flex gap-3"
      aria-label="Loading portfolio"
      aria-busy="true"
    >
      {[0, 1, 2].map((col) => (
        <div key={col} className="flex flex-col gap-3 flex-1 min-w-0">
          {SKELETON_HEIGHTS.slice(col * 4, col * 4 + 4).map((h, i) => (
            // A token, not `dark:bg-zinc-800`: Discover is the ink palette in both schemes (REDESIGN-INK), so a
            // device-scheme variant no longer matches the page.
            <Skeleton key={i} className={`w-full ${h} rounded-lg bg-muted`} />
          ))}
        </div>
      ))}
    </div>
  );
}

// ── Lightbox ──────────────────────────────────────────────────────────────────

interface LightboxProps {
  images:       PortfolioImageResponse[];
  currentIndex: number;
  token:        string | null;
  onClose:      () => void;
  onNavigate:   (index: number) => void;
}

function PortfolioLightbox({ images, currentIndex, token, onClose, onNavigate }: LightboxProps) {
  const image   = images[currentIndex];
  const hasPrev = currentIndex > 0;
  const hasNext = currentIndex < images.length - 1;

  // Keyboard navigation — browser API side-effect, not data fetching.
  // Must be before the early return to satisfy rules-of-hooks.
  useEffect(() => {
    function handleKey(e: KeyboardEvent) {
      if (e.key === "ArrowLeft"  && hasPrev) onNavigate(currentIndex - 1);
      if (e.key === "ArrowRight" && hasNext) onNavigate(currentIndex + 1);
    }
    window.addEventListener("keydown", handleKey);
    return () => window.removeEventListener("keydown", handleKey);
  }, [currentIndex, hasPrev, hasNext, onNavigate]);

  if (!image) return null;

  return (
    <Dialog open onOpenChange={(open) => { if (!open) onClose(); }}>
      <DialogContent
        className="max-w-3xl p-0 overflow-hidden"
        aria-label={`Tattoo by ${image.artistName} at ${image.studioName}`}
      >
        <DialogTitle className="sr-only">
          Tattoo by {image.artistName} at {image.studioName}
        </DialogTitle>

        <button
          type="button"
          onClick={onClose}
          className="absolute right-3 top-3 z-10 rounded-full bg-black/60 p-1
                     text-white hover:bg-black/80 transition-colors"
          aria-label="Close"
        >
          <X className="h-4 w-4" />
        </button>

        {/* md:, not page-md: the split is sized to this dialog's own max-w-3xl (768px), not to the page (6e). */}
        <div className="grid md:grid-cols-2">
          {/* Image panel */}
          <div className="bg-black flex items-center justify-center min-h-[280px] relative">
            <ImageWithFallback
              src={image.imageUrl}
              alt={`Tattoo by ${image.artistName}`}
              className="w-full h-full object-contain max-h-[70vh]"
              fallbackClassName="w-full min-h-[280px] max-h-[70vh]"
            />

            {hasPrev && (
              <button
                type="button"
                onClick={() => onNavigate(currentIndex - 1)}
                aria-label="Previous image"
                className="absolute left-2 top-1/2 -translate-y-1/2 z-10
                           rounded-full bg-black/60 p-2 text-white
                           hover:bg-black/80 transition-colors
                           focus-visible:ring-2 focus-visible:ring-white"
              >
                <ChevronLeft className="h-5 w-5" aria-hidden="true" />
              </button>
            )}

            {hasNext && (
              <button
                type="button"
                onClick={() => onNavigate(currentIndex + 1)}
                aria-label="Next image"
                className="absolute right-2 top-1/2 -translate-y-1/2 z-10
                           rounded-full bg-black/60 p-2 text-white
                           hover:bg-black/80 transition-colors
                           focus-visible:ring-2 focus-visible:ring-white"
              >
                <ChevronRight className="h-5 w-5" aria-hidden="true" />
              </button>
            )}

            <div
              aria-label={`Image ${currentIndex + 1} of ${images.length}`}
              className="absolute bottom-2 left-1/2 -translate-x-1/2
                         text-[10px] text-white/60 tabular-nums"
            >
              {currentIndex + 1} / {images.length}
            </div>
          </div>

          {/* Info + reviews panel — scrollable with fade hint */}
          <div className="relative flex flex-col max-h-[70vh]">
            <div className="p-5 overflow-y-auto flex-1 space-y-4">
              <div className="space-y-1">
                <Link
                  to={`/artist/${image.artistSlug}`}
                  className="font-semibold hover:underline"
                >
                  {image.artistName}
                </Link>
                <p className="text-sm text-muted-foreground">{image.studioName}</p>

                {image.category && (
                  <Badge variant="secondary" className="text-[10px]">
                    {CATEGORIES.find((c) => c.value === image.category)?.label ?? image.category}
                  </Badge>
                )}

                {image.style && (
                  <span className="inline-block text-[10px] font-medium uppercase tracking-wider
                                   px-2 py-0.5 rounded-full bg-muted text-muted-foreground border border-border">
                    {image.style}
                  </span>
                )}

                {image.imageReviewCount > 0 && (
                  <div className="flex items-center gap-1.5">
                    <StarRating value={Math.round(image.imageAverageRating ?? 0)} />
                    <span className="text-xs text-muted-foreground">
                      ({image.imageReviewCount})
                    </span>
                  </div>
                )}
              </div>

              <ReviewSection
                slug={image.artistSlug}
                target="tattoo"
                token={token}
                imageId={image.imageId}
              />

              {/* CTA section — always visible at bottom of info panel */}
              <div className="pt-4 border-t border-border/40 space-y-2">
                <Link
                  to={`/artist/${image.artistSlug}`}
                  onClick={onClose}
                  className="flex items-center justify-center gap-2 w-full
                             rounded-md bg-primary hover:bg-primary-hover
                             text-primary-foreground text-sm font-medium py-2 px-4
                             transition-colors"
                >
                  Book with {image.artistName}
                </Link>
                <Link
                  to={`/artist/${image.artistSlug}`}
                  onClick={onClose}
                  className="flex items-center justify-center w-full
                             text-xs text-muted-foreground hover:text-foreground
                             underline underline-offset-4 transition-colors"
                >
                  View artist profile
                </Link>
              </div>
            </div>

            {/* Fade overlay hints at scrollable content */}
            <div
              aria-hidden="true"
              className="pointer-events-none absolute bottom-0 left-0 right-0 h-8
                         bg-gradient-to-t from-background/90 to-transparent
                         rounded-br-lg"
            />
          </div>
        </div>
      </DialogContent>
    </Dialog>
  );
}

// ── Individual image tile ─────────────────────────────────────────────────────

interface TileProps {
  image:        PortfolioImageResponse;
  isSaved:      boolean;
  onOpen:       (image: PortfolioImageResponse) => void;
  onToggleSave: (imageId: string, isSaved: boolean) => void;
  showBookmark: boolean;
}

function PortfolioTile({ image, isSaved, onOpen, onToggleSave, showBookmark }: TileProps) {
  const [failed, setFailed] = useState(false);

  if (failed) {
    return (
      <div
        role="listitem"
        className="h-40 rounded-lg
                   bg-muted/40 border border-border/30
                   flex flex-col items-center justify-center gap-1 text-center px-3"
        aria-label={`Image unavailable — ${image.artistName}`}
      >
        <p className="text-xs text-muted-foreground">Image unavailable</p>
        <p className="text-[10px] text-muted-foreground">{image.artistName}</p>
      </div>
    );
  }

  return (
    <div
      role="listitem"
      className="relative rounded-lg overflow-hidden group
                 focus-within:ring-2 focus-within:ring-ring focus-within:ring-offset-2"
    >
      {/* Main clickable image */}
      <button
        type="button"
        className="block w-full text-left focus-visible:outline-hidden cursor-pointer"
        aria-label={`View tattoo by ${image.artistName} at ${image.studioName}`}
        onClick={() => onOpen(image)}
      >
        <img
          src={image.imageUrl}
          alt={`Tattoo by ${image.artistName}`}
          loading="lazy"
          decoding="async"
          className="w-full object-cover block transition-transform duration-300
                     group-hover:scale-[1.02]"
          onError={() => setFailed(true)}
        />

        {/* Hover overlay — extra context and CTA */}
        <div
          aria-hidden="true"
          className="absolute inset-0
                     bg-gradient-to-t from-black/80 via-black/20 to-transparent
                     opacity-0 group-hover:opacity-100 group-focus-within:opacity-100
                     transition-opacity duration-200
                     flex flex-col justify-end px-3 pb-10 gap-0.5"
        >
          {image.imageReviewCount > 0 && (
            <div className="flex items-center gap-1">
              <StarRating value={Math.round(image.imageAverageRating ?? 0)} />
              <span className="text-white/60 text-[10px]">({image.imageReviewCount})</span>
            </div>
          )}
          <span className="text-link text-xs font-medium">View tattoo →</span>
        </div>
      </button>

      {/* Distance badge (top-right) */}
      {image.distanceKm !== null && (
        <span
          aria-label={`${image.distanceKm} km away`}
          className="absolute top-2 right-2 z-10
                     bg-black/70 backdrop-blur-sm text-white text-[10px] font-medium
                     px-1.5 py-0.5 rounded-full flex items-center gap-0.5"
        >
          <MapPin className="h-2.5 w-2.5" aria-hidden="true" />
          {image.distanceKm} km
        </span>
      )}

      {/* Bookmark button (top-left) — only when authenticated */}
      {showBookmark && (
        <button
          type="button"
          onClick={(e) => { e.stopPropagation(); onToggleSave(image.imageId, isSaved); }}
          aria-label={isSaved
            ? `Remove ${image.artistName}'s tattoo from saved`
            : `Save ${image.artistName}'s tattoo`}
          aria-pressed={isSaved}
          className={`absolute top-2 left-2 z-10 p-1.5 rounded-full
                      backdrop-blur-sm
                      ${isSaved
                        ? "bg-primary text-primary-foreground"
                        : "bg-black/60 text-white/70 hover:text-white hover:bg-black/80"
                      }
                      opacity-0 group-hover:opacity-100 group-focus-within:opacity-100
                      focus-visible:opacity-100
                      transition-all duration-200`}
        >
          <Bookmark className={`h-3.5 w-3.5 ${isSaved ? "fill-current" : ""}`} aria-hidden="true" />
        </button>
      )}

      {/* Always-visible attribution strip */}
      <div className="bg-zinc-950/85 backdrop-blur-sm px-2.5 py-1.5 flex items-center gap-2">
        <div className="flex-1 min-w-0">
          <p className="text-white text-[11px] font-medium truncate leading-tight">
            {image.artistName}
          </p>
          <p className="text-white/50 text-[10px] truncate leading-tight">
            {image.studioName}
          </p>
        </div>
        {image.reviewCount > 0 && (
          // The rating as text for screen readers; the star and the number are its visible form (a div with no role
          // can't carry aria-label: axe aria-prohibited-attr).
          <div className="flex items-center gap-0.5 shrink-0">
            <span className="sr-only">{`Rating: ${image.averageRating?.toFixed(1) ?? "0"} out of 5`}</span>
            <span aria-hidden="true" className="text-yellow-400 text-[10px]">★</span>
            <span aria-hidden="true" className="text-white/60 text-[10px]">
              {image.averageRating?.toFixed(1)}
            </span>
          </div>
        )}
      </div>
    </div>
  );
}

// ── Masonry grid ──────────────────────────────────────────────────────────────

interface MasonryGridProps {
  images:       PortfolioImageResponse[];
  onOpen:       (image: PortfolioImageResponse) => void;
  savedIds:     ReadonlySet<string>;
  onToggleSave: (imageId: string, isSaved: boolean) => void;
  token:        string | null;
}

function MasonryGrid({ images, onOpen, savedIds, onToggleSave, token }: MasonryGridProps) {
  // CSS multi-column instead of JS index round-robin: the API returns no image
  // width/height, so column assignment can't be height-balanced ahead of time —
  // splitting items across a fixed number of JS-tracked columns by index (i %
  // columnCount) ignores each image's actual rendered height entirely, leaving
  // large unbalanced gaps under whichever column happened to get the shortest
  // images. Letting the browser flow items into columns handles this correctly
  // regardless of item count or height variance.
  return (
    <div
      className="columns-1 page-md:columns-2 page-lg:columns-3 gap-3"
      role="list"
      aria-label="Portfolio images"
    >
      {images.map((img) => (
        <div key={img.imageId} className="mb-3 break-inside-avoid">
          <PortfolioTile
            image={img}
            isSaved={savedIds.has(img.imageId)}
            onOpen={onOpen}
            onToggleSave={onToggleSave}
            showBookmark={token !== null}
          />
        </div>
      ))}
    </div>
  );
}

// ── Main feed component ───────────────────────────────────────────────────────

export function PortfolioFeed({
  lat, lng, radiusKm, nearOnly, keyword, locationSource, locationLabel, initialStyle, onStyleChange, style, emptyState,
}: PortfolioFeedProps) {
  const [ownStyle,      setOwnStyle]     = useState<string>(() => (isKnownStyle(initialStyle) ? initialStyle : ""));
  const activeStyle: string = style === undefined ? ownStyle : isKnownStyle(style) ? style : "";
  const [activeCategory, setActiveCategory] = useState("");
  // The open image is remembered by its ID, never by its position (PB7). A position is only right while the list
  // under it doesn't change: a refetch that re-sorts, a new image arriving first or a filter change would leave the
  // same number pointing at a different tattoo. By ID the lightbox follows its image wherever it moves, and closes
  // when the image is no longer in the list.
  const [lightboxImageId, setLightboxImageId] = useState<string | null>(null);

  const token  = useAppSelector((s) => s.auth.token);
  const userId = useAppSelector((s) => s.auth.user?.id);

  // Effective values actually sent to the backend — distinct from the raw nearOnly/lat/lng
  // props because of the `nearOnly &&` short-circuit below. The feed is keyed by these, not by
  // the raw props: e.g. nearOnly flipping true→false while lat is still null (geolocation
  // still resolving) produces the *same* effective args both before and after, so it is the
  // same feed and nothing is fetched or cleared.
  // A keyword search is global by default — it must NOT silently inherit
  // whatever ambient location DiscoverPage currently has (geolocation result
  // or the Tirana fallback). It only becomes location-scoped when the visitor
  // explicitly searched a city (locationSource === "search") AND "Near me" is
  // still on — so the existing "Near me" pill remains the one on/off switch
  // for location scoping in every case, keyword or not; a keyword just adds
  // one more condition on top when the current location isn't an explicit
  // search. With no keyword, this reduces to exactly today's behavior.
  const hasKeyword        = keyword.trim().length > 0;
  const useLocationScope  = nearOnly && (!hasKeyword || locationSource === "search");
  const effectiveLat      = useLocationScope && lat != null ? lat : undefined;
  const effectiveLng      = useLocationScope && lng != null ? lng : undefined;
  const effectiveRadiusKm = useLocationScope ? radiusKm : 50;

  const feedArgs: PortfolioFeedPagesArgs = {
    lat:      effectiveLat,
    lng:      effectiveLng,
    radiusKm: effectiveRadiusKm,
    style:    activeStyle || undefined,
    category: activeCategory || undefined,
    search:   keyword.trim() || undefined,
  };

  // Every loaded page of THIS feed (these args), kept by RTK Query in one cache entry. `currentData`, not `data`:
  // `data` would go on showing the previous filter's tattoos while the new filter loads. A refetch of the same
  // feed (after a rating) keeps `currentData` and swaps it in place, so the list doesn't blink and the page
  // doesn't jump.
  const { currentData, isFetching, isError, hasNextPage, fetchNextPage, refetch } =
    useGetPortfolioFeedPagesInfiniteQuery(feedArgs);

  // One list from the pages. By ID, first one wins: if a tattoo is uploaded between two page fetches, everything
  // shifts down one place and the last tattoo of a page comes back as the first of the next.
  const allImages = useMemo(() => {
    const seen = new Set<string>();
    return (currentData?.pages.flat() ?? []).filter((image) => !seen.has(image.imageId) && seen.add(image.imageId));
  }, [currentData]);

  const lightboxIndex = lightboxImageId === null ? -1 : allImages.findIndex((i) => i.imageId === lightboxImageId);
  // Gone from the list: forget it, so the lightbox can't open again by itself if the image comes back later.
  // (Adjusting state while rendering is React's own pattern for this; an effect would paint the stale state first.)
  if (lightboxImageId !== null && lightboxIndex < 0) setLightboxImageId(null);

  // Saved image IDs — only fetch when logged in
  const { data: savedIds = [] } = useGetSavedImageIdsQuery(undefined, { skip: !token });
  const [saveImage]   = useSaveImageMutation();
  const [unsaveImage] = useUnsaveImageMutation();

  const savedSet = useMemo(() => new Set(savedIds), [savedIds]);

  // No list to clear when a filter changes: other args are another feed, which starts at page one by itself.
  function handleStyleChange(next: string) {
    if (style === undefined) setOwnStyle(next);
    onStyleChange?.(next);
  }

  const activeStyleLabel = TATTOO_STYLE_OPTIONS.find((option) => option.value === activeStyle)?.label;

  function handleCategoryChange(category: string) {
    setActiveCategory(category);
  }

  function handleToggleSave(imageId: string, isSaved: boolean) {
    if (!userId) return;
    if (isSaved) void unsaveImage(imageId);
    else void saveImage(imageId);
  }

  // Nothing loaded yet for this feed: the first visit, or a filter that was just changed. (Before 7 Dec 2026 a
  // changed filter showed "nothing found" until its answer arrived.)
  if (currentData === undefined && isFetching) return (
    <div className="space-y-4">
      <CategoryTabs activeCategory={activeCategory} onChange={handleCategoryChange} />
      <StyleChips activeStyle={activeStyle} onChange={handleStyleChange} />
      <PortfolioSkeleton />
    </div>
  );

  if (isError && allImages.length === 0) {
    return (
      <div className="space-y-4">
        <CategoryTabs activeCategory={activeCategory} onChange={handleCategoryChange} />
        <StyleChips activeStyle={activeStyle} onChange={handleStyleChange} />
        <div className="flex flex-col items-center gap-4 py-24 text-center">
          <div className="rounded-full bg-destructive/10 p-6">
            <svg
              aria-hidden="true"
              viewBox="0 0 24 24"
              className="h-9 w-9 stroke-current fill-none stroke-[1.5] text-destructive/60"
            >
              <circle cx="12" cy="12" r="10" />
              <line x1="12" y1="8" x2="12" y2="12" strokeLinecap="round" />
              <circle cx="12" cy="16" r="0.5" fill="currentColor" />
            </svg>
          </div>
          <div className="space-y-1.5">
            <p className="text-base font-semibold">Could not load portfolio</p>
            <p className="text-sm text-muted-foreground max-w-xs">
              The server returned an error. Please try again in a moment.
            </p>
          </div>
          <button
            type="button"
            onClick={() => void refetch()}
            className="text-sm text-link hover:text-foreground underline
                       underline-offset-4 transition-colors"
          >
            Retry
          </button>
        </div>
      </div>
    );
  }

  if (allImages.length === 0 && emptyState !== undefined) {
    return (
      <div className="space-y-4">
        <CategoryTabs activeCategory={activeCategory} onChange={handleCategoryChange} />
        <StyleChips activeStyle={activeStyle} onChange={handleStyleChange} />
        {emptyState}
      </div>
    );
  }

  if (allImages.length === 0) {
    return (
      <div className="space-y-4">
        <CategoryTabs activeCategory={activeCategory} onChange={handleCategoryChange} />
        <StyleChips activeStyle={activeStyle} onChange={handleStyleChange} />
        <div className="flex flex-col items-center gap-4 py-24 text-center">
          <div className="rounded-full bg-muted/40 p-6">
            <svg
              aria-hidden="true"
              viewBox="0 0 24 24"
              className="h-9 w-9 stroke-current fill-none stroke-[1.5] text-muted-foreground/40"
            >
              <path strokeLinecap="round" strokeLinejoin="round"
                d="M15.232 5.232l3.536 3.536M9 11l6.768-6.768a2 2 0 112.828 2.828L11.828
                   13.828A2 2 0 0110 14.414l-2.828.414.414-2.828A2 2 0 019
                   10.172V11z" />
            </svg>
          </div>
          <div className="space-y-1.5">
            {/* With a style chip on, the heading names it (LP3 F2): until portfolios exist, every style link from
                the home page lands here, and "No portfolio work yet" would hide that a filter is the reason. */}
            <p className="text-base font-semibold">
              {activeStyleLabel ? styleEmptyHeading(activeStyleLabel) : "No portfolio work yet"}
            </p>
            <p className="text-sm text-muted-foreground max-w-xs">
              {hasKeyword
                ? `No tattoos matching "${keyword.trim()}"${useLocationScope ? ` in ${locationLabel}` : ""} found. Try a different search term${useLocationScope ? " or a wider area" : ""}.`
                : nearOnly
                  ? "No artists with portfolio images found nearby. Try a larger radius or turn off the location filter."
                  : activeStyle && activeCategory
                    ? `No ${activeStyle} ${CATEGORIES.find((c) => c.value === activeCategory)?.label.toLowerCase()} found. Try a different style or category, or browse all.`
                    : activeStyle
                      ? `No ${activeStyle} tattoos found. Try a different style or browse all.`
                      : activeCategory
                        ? `No ${CATEGORIES.find((c) => c.value === activeCategory)?.label.toLowerCase()} found. Try a different filter or browse all.`
                        : "Be among the first artists to show your work here."}
            </p>
          </div>
          {activeStyleLabel && (
            <button
              type="button"
              onClick={() => handleStyleChange("")}
              className={buttonVariants({ variant: "outline", wrapLabel: true, className: "min-h-11" })}
            >
              {SHOW_ALL_STYLES_LABEL}
            </button>
          )}
          <Link
            to="/register"
            className="text-sm text-link hover:text-foreground underline
                       underline-offset-4 transition-colors"
          >
            Start your free trial →
          </Link>
        </div>
      </div>
    );
  }


  return (
    <div className="space-y-4">
      <CategoryTabs activeCategory={activeCategory} onChange={handleCategoryChange} />
      <StyleChips activeStyle={activeStyle} onChange={handleStyleChange} />

      <MasonryGrid
        images={allImages}
        onOpen={(img) => setLightboxImageId(img.imageId)}
        savedIds={savedSet}
        onToggleSave={handleToggleSave}
        token={token}
      />

      {hasNextPage && (
        <div className="flex justify-center pt-2 pb-6">
          <Button
            variant="outline"
            onClick={() => void fetchNextPage()}
            disabled={isFetching}
            aria-label={isFetching ? "Loading more images" : "Load more portfolio images"}
            className="min-w-[140px]"
          >
            {isFetching ? "Loading…" : "Load more"}
          </Button>
        </div>
      )}

      {lightboxIndex >= 0 && (
        <PortfolioLightbox
          images={allImages}
          currentIndex={lightboxIndex}
          token={token}
          onClose={() => setLightboxImageId(null)}
          onNavigate={(idx) => setLightboxImageId(allImages[idx]?.imageId ?? null)}
        />
      )}
    </div>
  );
}
