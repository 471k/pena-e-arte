import { useEffect, useId, useMemo, useRef, useState, type ReactNode } from "react";
import { Link } from "react-router-dom";
import { Bookmark, MapPin, X, ChevronLeft, ChevronRight } from "lucide-react";
import { Button } from "@/shared/components/ui/button";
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
import { FilterChips } from "./FilterChips";
import { MapView, ViewSwitch } from "./DiscoverView";
import { DiscoverEmptyState, DiscoverErrorState, ResultBar, WidenedNotice, type EmptyAction } from "./DiscoverStates";
import {
  DEFAULT_RADIUS,
  radiusInKm,
  sortFromParam,
  type DiscoverView,
  type FeedSort,
  type LocationSource,
  type RadiusChoice,
} from "../discoverLocation";
import {
  ALL_STYLES,
  EMPTY_ALL_WORK,
  EMPTY_BROWSE_STUDIOS,
  EMPTY_BROWSE_WORK,
  emptyWorkHeading,
  everyStyle,
  FILTER_STYLE,
  inPlace,
  MAP_EMPTY,
  MAP_WORK_NOTE,
  onlyNear,
  SORT_LABEL,
  SORT_NEAREST,
  SORT_NEWEST,
  widenedNotice,
  WORK_ERROR,
  workAnywhere,
  worksCount,
} from "../discoverCopy";

// ── Props ─────────────────────────────────────────────────────────────────────

interface PortfolioFeedProps {
  /** The photos, or a map of the studios behind them (D7). */
  view:           DiscoverView;
  onViewChange:   (view: DiscoverView) => void;
  lat:            number | null;
  lng:            number | null;
  /** How far around lat/lng. */
  radius:         RadiusChoice;
  keyword:        string;
  locationSource: LocationSource;
  /** The place's name; "" when the point is known but its town isn't. */
  city:           string;
  sort:           FeedSort;
  onSortChange:   (sort: FeedSort) => void;
  /** The visitor chose "Only near …" on this visit: an empty place stays empty instead of widening (D3). */
  stayNear:       boolean;
  onStayNear:     () => void;
  onRadiusChange: (radius: RadiusChoice) => void;
  onClearWords:   () => void;
  onBrowseStudios: () => void;
  /** The style chip to start on (Discover's ?style=, LP3). Ignored unless it is one of TATTOO_STYLE_OPTIONS' values. */
  initialStyle?:  string;
  /** Told about every style chip change, so Discover can keep ?style= in step. */
  onStyleChange?: (style: string) => void;
  /**
   * The style, held by the page instead (REDESIGN-INK P2: Discover's one search field sets it too). When given, the
   * chips show it and report changes through onStyleChange; initialStyle is then unused.
   */
  style?:         string;
  /** Shown instead of the usual empty state when the search named a city (Discover's no-results, P2.6). */
  noResults?:     ReactNode;
}

function isKnownStyle(value: string | undefined): value is string {
  return value !== undefined && TATTOO_STYLE_OPTIONS.some((option) => option.value === value);
}

// ── Style chips ───────────────────────────────────────────────────────────────

// Keep in sync with TattooStyle.cs constants on the backend.
const STYLES: ReadonlyArray<{ value: string; label: string }> = [
  { value: "", label: ALL_STYLES },
  ...TATTOO_STYLE_OPTIONS,
];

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
  view, onViewChange, lat, lng, radius, keyword, locationSource, city, sort, onSortChange, stayNear, onStayNear, onRadiusChange,
  onClearWords, onBrowseStudios, initialStyle, onStyleChange, style, noResults,
}: PortfolioFeedProps) {
  const [ownStyle,      setOwnStyle]     = useState<string>(() => (isKnownStyle(initialStyle) ? initialStyle : ""));
  const activeStyle: string = style === undefined ? ownStyle : isKnownStyle(style) ? style : "";
  const [activeCategory, setActiveCategory] = useState("");
  // The open image is remembered by its ID, never by its position (PB7). A position is only right while the list
  // under it doesn't change: a refetch that re-sorts, a new image arriving first or a filter change would leave the
  // same number pointing at a different tattoo. By ID the lightbox follows its image wherever it moves, and closes
  // when the image is no longer in the list.
  const [lightboxImageId, setLightboxImageId] = useState<string | null>(null);
  const panelRef = useRef<HTMLDivElement>(null);
  const sortId: string = useId();

  const token  = useAppSelector((s) => s.auth.token);
  const userId = useAppSelector((s) => s.auth.user?.id);

  const words: string = keyword.trim();
  // Until the browser answers there is no point to measure from, so the feed is everyone's, newest first ("nearest"
  // without a point is refused by the API).
  const located: boolean = lat !== null && lng !== null;
  const scope: RadiusChoice = located ? radius : "anywhere";

  function argsFor(choice: RadiusChoice): PortfolioFeedPagesArgs {
    return {
      lat:      lat ?? undefined,
      lng:      lng ?? undefined,
      radiusKm: located ? radiusInKm(choice) : radiusInKm(DEFAULT_RADIUS),
      style:    activeStyle || undefined,
      category: activeCategory || undefined,
      search:   words || undefined,
      sort:     located && sort === "nearest" ? "nearest" : undefined,
    };
  }

  // Every loaded page of THIS feed (these args), kept by RTK Query in one cache entry. `currentData`, not `data`:
  // `data` would go on showing the previous filter's tattoos while the new filter loads. A refetch of the same
  // feed (after a rating) keeps `currentData` and swaps it in place, so the list doesn't blink and the page
  // doesn't jump.
  const near = useGetPortfolioFeedPagesInfiniteQuery(argsFor(scope));

  // D3: nothing near a place the visitor didn't choose, and nothing filtered, so show everywhere's work and say so.
  // With a filter or a chosen city the empty state offers the wider search as a button instead. One extra request,
  // and only then. The first page's own length says "none" even when the total's header is missing.
  const nearIsEmpty: boolean = near.currentData !== undefined && near.currentData.pages[0].items.length === 0;
  const mayWiden: boolean = nearIsEmpty && scope !== "anywhere" && locationSource !== "search" && !stayNear
    && words === "" && activeStyle === "" && activeCategory === "";
  const wide = useGetPortfolioFeedPagesInfiniteQuery(argsFor("anywhere"), { skip: !mayWiden });
  const widePending: boolean = mayWiden && wide.currentData === undefined && !wide.isError;
  const wideIsEmpty: boolean = mayWiden && wide.currentData !== undefined && wide.currentData.pages[0].items.length === 0;
  const widened: boolean = mayWiden && wide.currentData !== undefined && !wideIsEmpty;

  const { currentData, isFetching, isError, hasNextPage, fetchNextPage, refetch } = widened ? wide : near;
  const shownScope: RadiusChoice = widened ? "anywhere" : scope;

  // One list from the pages. By ID, first one wins: if a tattoo is uploaded between two page fetches, everything
  // shifts down one place and the last tattoo of a page comes back as the first of the next.
  const allImages = useMemo(() => {
    const seen = new Set<string>();
    return (currentData?.pages.flatMap((page) => page.items) ?? [])
      .filter((image) => !seen.has(image.imageId) && seen.add(image.imageId));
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

  // For a button that its own click takes off the page (the notice's, the empty state's): the focus goes to the
  // results it changed, not back to the top of the page.
  function thenFocusResults(run: () => void): () => void {
    return () => {
      run();
      panelRef.current?.focus();
    };
  }

  function handleToggleSave(imageId: string, isSaved: boolean) {
    if (!userId) return;
    if (isSaved) void unsaveImage(imageId);
    else void saveImage(imageId);
  }

  const studioSlugs = useMemo(() => new Set(allImages.map((image) => image.studioSlug)), [allImages]);
  const styleName: string = TATTOO_STYLE_OPTIONS.find((option) => option.value === activeStyle)?.label ?? "";
  // Nothing loaded yet for this feed: the first visit, or a filter that was just changed. (Before 7 Dec 2026 a
  // changed filter showed "nothing found" until its answer arrived.)
  const loading: boolean = (currentData === undefined && isFetching) || widePending;
  const failed:  boolean = !loading && isError && allImages.length === 0;
  const empty:   boolean = !loading && !failed && allImages.length === 0;

  const emptyActions: EmptyAction[] = [
    // Not offered when everywhere was just asked and has nothing either.
    ...(scope !== "anywhere" && !wideIsEmpty
      ? [{ label: workAnywhere(styleName), run: thenFocusResults(() => onRadiusChange("anywhere")) }] : []),
    ...(activeStyle ? [{ label: everyStyle(city, scope), run: thenFocusResults(() => handleStyleChange("")) }] : []),
    ...(activeCategory ? [{ label: EMPTY_ALL_WORK, run: thenFocusResults(() => setActiveCategory("")) }] : []),
    ...(words ? [{ label: EMPTY_BROWSE_WORK, run: thenFocusResults(onClearWords) }] : []),
    { label: EMPTY_BROWSE_STUDIOS, run: onBrowseStudios },
  ];

  // A search that named a city has its own answer (REDESIGN-INK P2.6), unless a category is what emptied it.
  const emptyState: ReactNode = noResults !== undefined && activeCategory === "" ? noResults : (
    <DiscoverEmptyState
      heading={emptyWorkHeading({ style: styleName, category: activeCategory, words, city, radius: scope })}
      actions={emptyActions}
    />
  );

  return (
    <div ref={panelRef} tabIndex={-1} className="space-y-4 outline-hidden">
      <CategoryTabs activeCategory={activeCategory} onChange={setActiveCategory} />
      <FilterChips label={FILTER_STYLE} options={STYLES} value={activeStyle} onChange={handleStyleChange} />

      <WidenedNotice
        text={widened ? widenedNotice(city, "work") : null}
        action={onlyNear(city)}
        onAction={thenFocusResults(onStayNear)}
      />

      <ResultBar
        text={loading || failed ? "" : worksCount(currentData?.pages[0].total ?? NaN, inPlace(city, shownScope))}
      >
        {/* Stays while a new order loads, so the keyboard focus isn't lost; nothing to sort in an empty feed. */}
        {!empty && !failed && (
          <div className="flex items-center gap-2.5">
            <label htmlFor={sortId} className="text-sm text-muted-foreground">{SORT_LABEL}</label>
            <select
              id={sortId}
              value={sort}
              onChange={(event) => onSortChange(sortFromParam(event.target.value))}
              className="h-11 rounded-md border border-input bg-background px-3 text-sm text-foreground
                         focus:outline-hidden focus:ring-2 focus:ring-ring"
            >
              <option value="newest">{SORT_NEWEST}</option>
              <option value="nearest">{SORT_NEAREST}</option>
            </select>
          </div>
        )}
        <ViewSwitch view={view} onViewChange={onViewChange} className="inline-flex page-md:hidden" />
      </ResultBar>

      {view === "map" && !failed && (
        <>
          {!empty && <p className="text-sm text-muted-foreground">{MAP_WORK_NOTE}</p>}
          <MapView
            lat={lat}
            lng={lng}
            radius={shownScope}
            isShown={(studio) => studioSlugs.has(studio.slug)}
            busy={loading}
            empty={empty ? emptyState : <DiscoverEmptyState heading={MAP_EMPTY} actions={emptyActions} />}
          />
        </>
      )}

      {view === "list" && loading && <PortfolioSkeleton />}

      {failed && <DiscoverErrorState message={WORK_ERROR} onRetry={() => void refetch()} />}

      {view === "list" && empty && emptyState}

      {view === "list" && !loading && allImages.length > 0 && (
        <MasonryGrid
          images={allImages}
          onOpen={(img) => setLightboxImageId(img.imageId)}
          savedIds={savedSet}
          onToggleSave={handleToggleSave}
          token={token}
        />
      )}

      {!loading && hasNextPage && (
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
