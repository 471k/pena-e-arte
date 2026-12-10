import type { FormEvent, ReactElement } from "react";
import { Link, useNavigate } from "react-router-dom";
import { PublicContentLayout } from "./PublicContentLayout";
import { StudioCard, StudioSkeleton } from "./StudioCard";
import { SITE_TAGLINE, SITE_META_DESCRIPTION } from "@/shared/constants/legalEntity";
import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import { buttonVariants } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";
import { Input } from "@/shared/components/ui/input";
import { Label } from "@/shared/components/ui/label";
import { useGetNearbyStudiosQuery, useGetPortfolioFeedQuery } from "../publicApi";
import { DEFAULT_LAT, DEFAULT_LNG } from "../defaultLocation";
import {
  HOME_NEARBY_RADIUS_KM,
  HOME_NEARBY_MIN,
  HOME_NEARBY_MAX,
  HOME_LATEST_MIN,
  FEED_RADIUS_KM,
  discoverSearchPath,
} from "../homePage";
import {
  HOME_HEADLINE,
  HOME_SUBLINE,
  HOME_STUDIOS_HEADING,
  HOME_STUDIOS_SENTENCE,
  HOME_STUDIOS_ACTION,
  HOME_SEARCH_LABEL,
  HOME_SEARCH_WHAT_LABEL,
  HOME_SEARCH_WHAT_PLACEHOLDER,
  HOME_SEARCH_WHERE_LABEL,
  HOME_SEARCH_WHERE_PLACEHOLDER,
  HOME_SEARCH_SUBMIT,
  HOME_STYLES_HEADING,
  HOME_NEARBY_HEADING,
  HOME_NEARBY_SEE_ALL,
  HOME_FIRST_STUDIOS_SENTENCE,
  HOME_FIRST_STUDIOS_LINK,
  HOME_LATEST_HEADING,
  HOME_LATEST_SEE_MORE,
  HOME_HOW_HEADING,
  HOME_HOW_STEPS,
  HOME_STUDIOS_BULLETS,
  HOME_STUDIOS_PRICING_ACTION,
  HOME_EYEBROW,
  HOME_PLATE_LABEL,
  HOME_PLATE_SERIES,
  HOME_PLATE_CAPTION,
  HOME_STUDIOS_DISPLAY,
  HOME_STUDIOS_TAGLINE,
} from "../homeCopy";

const BAND_LINK: string = "text-link underline underline-offset-2";
const SECTION: string = "mt-12";
const SECTION_HEADING: string = "text-xl font-semibold";
// Text blocks keep a readable measure inside the wide container (D8).
const MEASURE: string = "max-w-prose";
// D3 (2026-12-10), from the brand master's "Before the ink" composition: the small caps line above a display
// heading, the brand display face (scoped to this page by --font-brand-display) and the 64x3 accent rule in the
// action violet (the logo's fixed violet stays inside the logo asset).
const EYEBROW: string = "text-xs font-medium uppercase tracking-[0.15em] text-muted-foreground";
const DISPLAY: string = "font-brand-display font-bold leading-[1.06] tracking-tight";
const ACCENT_RULE: string = "block h-[3px] w-16 bg-primary";

// The hero plate (D9): the brand's engraved cartridge, converted once to WebP (480/800/1254 w; the command is in
// the LP3 PR). Decorative: the headline carries the meaning.
const PLATE_SRC: string = "/images/home/engraved-plate-800.webp";
const PLATE_SRCSET: string =
  "/images/home/engraved-plate-480.webp 480w, /images/home/engraved-plate-800.webp 800w, /images/home/engraved-plate-1254.webp 1254w";
const PLATE_SIZES: string = "(min-width: 1024px) 34rem, calc(100vw - 2rem)";

// First-touch public landing surface for unauthenticated root visits (signed-in users are redirected by
// IndexRedirect and never see it). Clients first since LP1 (2026-12-04): one main action, now the search form's
// "Discover studios" button; the studio owners' path is the "For studios" band and the header's link. LP3
// (2026-12-06) fills the page with content that needs no venues (search, style links, how booking works, the
// band) plus two rows that appear once studios exist (studios near Tirana, latest work). No location prompt
// here (D7): the studios row reads around Tirana.
export function HomePage(): ReactElement {
  const navigate = useNavigate();
  const nearby = useGetNearbyStudiosQuery({ lat: DEFAULT_LAT, lng: DEFAULT_LNG, radiusKm: HOME_NEARBY_RADIUS_KM });
  const latest = useGetPortfolioFeedQuery({ radiusKm: FEED_RADIUS_KM, page: 1, pageSize: HOME_LATEST_MIN });

  const studios = nearby.data ?? [];
  const showStudiosRow: boolean = !nearby.isError && studios.length >= HOME_NEARBY_MIN;
  const photos = latest.data ?? [];
  const showLatest: boolean = !latest.isError && photos.length >= HOME_LATEST_MIN;

  function handleSearch(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    const form: FormData = new FormData(event.currentTarget);
    navigate(discoverSearchPath(String(form.get("q") ?? ""), String(form.get("where") ?? "")));
  }

  return (
    <PublicContentLayout title={SITE_TAGLINE} description={SITE_META_DESCRIPTION} canonicalPath="/" wide>
      {/* Hero: the whole "Before the ink" composition (D3): one framed surface, the copy (eyebrow, display h1,
          accent rule, subline, search) left and the plate right from 1024px; one column (plate after the search)
          below. */}
      <div className="grid items-stretch overflow-hidden rounded-lg border border-border bg-card lg:grid-cols-2">
        <div className="flex min-w-0 flex-col justify-center px-5 py-8 sm:px-10 sm:py-12">
          <p className={EYEBROW}>{HOME_EYEBROW}</p>
          <h1 className={`mt-4 text-[clamp(2.25rem,4.4vw,3.75rem)] ${DISPLAY}`}>{HOME_HEADLINE}</h1>
          <span aria-hidden="true" data-testid="home-hero-rule" className={`mt-6 ${ACCENT_RULE}`} />
          <p className={`mt-6 text-muted-foreground ${MEASURE}`}>{HOME_SUBLINE}</p>

          {/* S1: the search hands over to Discover through the URL (D11). No geolocation on this page. */}
          <form role="search" aria-label={HOME_SEARCH_LABEL} onSubmit={handleSearch} className="mt-6 space-y-4">
            <div className="grid gap-4 sm:grid-cols-2">
              <div className="min-w-0 space-y-1.5">
                <Label htmlFor="home-search-what">{HOME_SEARCH_WHAT_LABEL}</Label>
                <Input id="home-search-what" name="q" type="search" autoComplete="off" size={1}
                       placeholder={HOME_SEARCH_WHAT_PLACEHOLDER} className="h-11" />
              </div>
              <div className="min-w-0 space-y-1.5">
                <Label htmlFor="home-search-where">{HOME_SEARCH_WHERE_LABEL}</Label>
                <Input id="home-search-where" name="where" type="search" autoComplete="address-level2" size={1}
                       placeholder={HOME_SEARCH_WHERE_PLACEHOLDER} className="h-11" />
              </div>
            </div>
            <button type="submit" className={cn(buttonVariants({ variant: "default", size: "lg", wrapLabel: true, className: "min-h-11" }))}>
              {HOME_SEARCH_SUBMIT}
            </button>
          </form>
        </div>

        {/* S7: the plate, on its own dark ground in both schemes, as the composition frames it: a label strip
            (decorative, hidden from assistive tech), the engraving (decorative, alt="") and the caption. */}
        <figure aria-labelledby="home-plate-caption" className="mx-3 mb-3 flex min-w-0 flex-col justify-between gap-3 rounded-md border border-(--home-plate-border)
                           bg-(--home-plate-bg) p-3 sm:mx-6 sm:mb-6 sm:p-[18px] lg:my-6 lg:ml-0">
          <div aria-hidden="true" data-testid="home-plate-strip"
               className="flex justify-between gap-3 text-[10px] uppercase tracking-[0.13em] text-(--home-plate-muted)">
            <span>{HOME_PLATE_LABEL}</span>
            <span className="hidden sm:inline">{HOME_PLATE_SERIES}</span>
          </div>
          <img
            src={PLATE_SRC}
            srcSet={PLATE_SRCSET}
            sizes={PLATE_SIZES}
            width={1254}
            height={1254}
            alt=""
            loading="eager"
            decoding="async"
            className="block aspect-square h-auto w-full"
          />
          <figcaption id="home-plate-caption" className="font-brand-display text-xl font-bold text-(--home-plate-fg) sm:text-[23px]">
            {HOME_PLATE_CAPTION}
          </figcaption>
        </figure>
      </div>

      {/* S8: style links into Discover's style filter (D11). */}
      <section aria-labelledby="home-styles" className={SECTION}>
        <h2 id="home-styles" className={SECTION_HEADING}>{HOME_STYLES_HEADING}</h2>
        <ul className="mt-4 flex flex-wrap gap-2">
          {TATTOO_STYLE_OPTIONS.map((style) => (
            <li key={style.value}>
              <Link
                to={`/discover?style=${encodeURIComponent(style.value)}`}
                className="inline-flex min-h-11 items-center rounded-full border border-border px-4 text-sm font-medium
                           hover:bg-accent hover:text-accent-foreground
                           focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2"
              >
                {style.label}
              </Link>
            </li>
          ))}
        </ul>
      </section>

      {/* S2: studios near Tirana from 3 studios; below that (or on an error, never shown) one line for studios. */}
      {nearby.isLoading ? (
        <section aria-labelledby="home-nearby" className={SECTION}>
          <h2 id="home-nearby" className={SECTION_HEADING}>{HOME_NEARBY_HEADING}</h2>
          <div className="mt-4"><StudioSkeleton count={3} /></div>
        </section>
      ) : showStudiosRow ? (
        <section aria-labelledby="home-nearby" className={SECTION}>
          <h2 id="home-nearby" className={SECTION_HEADING}>{HOME_NEARBY_HEADING}</h2>
          <ul className="mt-4 grid grid-cols-1 gap-4 sm:grid-cols-2 lg:grid-cols-3">
            {studios.slice(0, HOME_NEARBY_MAX).map((studio) => (
              <li key={studio.studioId} className="min-w-0"><StudioCard studio={studio} /></li>
            ))}
          </ul>
          <p className="mt-4">
            <Link to="/discover?tab=studios" className={`${BAND_LINK} inline-flex min-h-11 items-center`}>
              {HOME_NEARBY_SEE_ALL}
            </Link>
          </p>
        </section>
      ) : (
        <p className={`${SECTION} ${MEASURE}`}>
          {HOME_FIRST_STUDIOS_SENTENCE}{" "}
          <Link to="/register" className={`${BAND_LINK} inline-flex min-h-11 items-center`}>{HOME_FIRST_STUDIOS_LINK}</Link>
        </p>
      )}

      {/* S3: latest work, only with 12 or more published photos; otherwise nothing in its place (D4). */}
      {showLatest && (
        <section aria-labelledby="home-latest" className={SECTION}>
          <h2 id="home-latest" className={SECTION_HEADING}>{HOME_LATEST_HEADING}</h2>
          <ul className="mt-4 grid grid-cols-3 gap-2 sm:grid-cols-4 lg:grid-cols-6">
            {photos.slice(0, HOME_LATEST_MIN).map((photo) => (
              <li key={photo.imageId} className="min-w-0">
                <Link
                  to={`/artist/${photo.artistSlug}`}
                  className="block overflow-hidden rounded-md bg-muted focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring focus-visible:ring-offset-2"
                >
                  <img
                    src={photo.imageUrl}
                    alt={`Tattoo by ${photo.artistName} at ${photo.studioName}`}
                    width={400}
                    height={400}
                    loading="lazy"
                    className="aspect-square h-auto w-full object-cover"
                  />
                </Link>
              </li>
            ))}
          </ul>
          <p className="mt-4">
            <Link to="/discover" className={`${BAND_LINK} inline-flex min-h-11 items-center`}>{HOME_LATEST_SEE_MORE}</Link>
          </p>
        </section>
      )}

      {/* S4: how booking works. */}
      <section aria-labelledby="home-how" className={SECTION}>
        <h2 id="home-how" className={SECTION_HEADING}>{HOME_HOW_HEADING}</h2>
        <ol className={`mt-4 list-decimal space-y-2 pl-6 ${MEASURE}`}>
          {HOME_HOW_STEPS.map((step) => <li key={step}>{step}</li>)}
        </ol>
      </section>

      {/* S6: the For studios band. */}
      <section aria-labelledby="home-for-studios" className="mt-12 border-t pt-8">
        {/* D3: the composition's studio-facing words live here, for studios: eyebrow, display line, rule,
            tagline. The eyebrow stays inside the h2 (with a real space) so heading navigation still reads
            "For studios" first. */}
        <h2 id="home-for-studios">
          <span className={`block ${EYEBROW}`}>{HOME_STUDIOS_HEADING}</span>{" "}
          <span className={`mt-3 block text-4xl sm:text-5xl ${DISPLAY}`}>{HOME_STUDIOS_DISPLAY}</span>
        </h2>
        <span aria-hidden="true" data-testid="home-studios-rule" className={`mt-5 ${ACCENT_RULE}`} />
        <p className={`mt-5 text-lg ${MEASURE}`}>{HOME_STUDIOS_TAGLINE}</p>
        <p className={`mt-2 text-muted-foreground ${MEASURE}`}>{HOME_STUDIOS_SENTENCE}</p>
        <ul className={`mt-4 list-disc space-y-1 pl-6 ${MEASURE}`}>
          {HOME_STUDIOS_BULLETS.map((bullet) => <li key={bullet}>{bullet}</li>)}
        </ul>
        <div className="mt-4 flex flex-wrap gap-3">
          <Link to="/features" className={cn(buttonVariants({ variant: "outline", wrapLabel: true, className: "min-h-11" }))}>
            {HOME_STUDIOS_ACTION}
          </Link>
          <Link to="/pricing" className={cn(buttonVariants({ variant: "outline", wrapLabel: true, className: "min-h-11" }))}>
            {HOME_STUDIOS_PRICING_ACTION}
          </Link>
        </div>

        {/* Policy links are not repeated here — SiteFooter (below, via PublicContentLayout) already
            renders them identically on every public page, Home included; a second copy on this page
            was pure duplication (found 2026-09-27, both rows visible on screen at once). */}
        <nav aria-label="For studios" className="mt-6 flex flex-wrap gap-x-4 gap-y-2 text-sm">
          <Link to="/features" className={BAND_LINK}>
            Features
          </Link>
          <Link to="/pricing" className={BAND_LINK}>
            Pricing
          </Link>
          <Link to="/faq" className={BAND_LINK}>
            FAQ
          </Link>
        </nav>
      </section>
    </PublicContentLayout>
  );
}
