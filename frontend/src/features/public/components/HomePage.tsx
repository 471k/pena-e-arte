import { useState, type FormEvent, type ReactElement } from "react";
import { Link, useNavigate } from "react-router-dom";
import { Check } from "lucide-react";
import { PublicContentLayout } from "./PublicContentLayout";
import { StudioCard, StudioSkeleton } from "./StudioCard";
import { SITE_TAGLINE, SITE_META_DESCRIPTION } from "@/shared/constants/legalEntity";
import { TATTOO_STYLE_OPTIONS } from "@/shared/constants/tattooStyles";
import { buttonVariants } from "@/shared/components/ui/button";
import { cn } from "@/shared/utils/cn";
import { useGetNearbyStudiosQuery, useGetPortfolioFeedQuery } from "../publicApi";
import { DEFAULT_LAT, DEFAULT_LNG } from "../defaultLocation";
import {
  HOME_NEARBY_RADIUS_KM,
  HOME_NEARBY_MIN,
  HOME_NEARBY_MAX,
  HOME_LATEST_MIN,
  FEED_RADIUS_KM,
} from "../homePage";
import { SearchField } from "../search/SearchField";
import { searchPath } from "../search/searchPath";
import { joinSearchText, parseSearchQuery, type SearchParts } from "../search/parseSearchQuery";
import type { ChipKind } from "../search/searchCopy";
import {
  HOME_HEADLINE,
  HOME_SUBLINE,
  HOME_STUDIOS_HEADING,
  HOME_STUDIOS_SENTENCE,
  HOME_STUDIOS_ACTION,
  HOME_SEARCH_LABEL,
  HOME_SEARCH_SUBMIT,
  HOME_STYLES_HEADING,
  HOME_STYLES_ALL,
  HOME_NEARBY_HEADING,
  HOME_NEARBY_SEE_ALL,
  HOME_FIRST_STUDIOS_SENTENCE,
  HOME_FIRST_STUDIOS_LINK,
  HOME_LATEST_HEADING,
  HOME_LATEST_SEE_MORE,
  HOME_HOW_HEADING,
  HOME_HOW_STEP_TITLES,
  HOME_HOW_STEP_LINES,
  HOME_STUDIOS_BULLETS,
  HOME_STUDIOS_PRICING_ACTION,
  HOME_STUDIOS_REGISTER_ACTION,
  HOME_STUDIOS_FAQ_ACTION,
  HOME_EYEBROW,
  HOME_PLATE_CAPTION,
  HOME_STUDIOS_DISPLAY,
  HOME_STUDIOS_TAGLINE,
} from "../homeCopy";

// REDESIGN-INK P1 (18 Dec 2026): the page is the After Hours ink (data-theme="public-ink", dark in both colour
// schemes, decisions D1 and D2), with ivory "paper" sections and the violet For studios band. The layout follows the
// design canvas's Main and HomePhone screens; the measurements below come from there.

/** Each band's content width: 1440px at most, with the screen's side padding (20px below 900, up to 80px). */
const CONTAINER: string = "mx-auto w-full max-w-[90rem] px-5 min-[900px]:px-[clamp(1.25rem,5.5vw,5rem)]";
const SECTION_GAP: string = "pt-[clamp(4rem,8vw,7.5rem)]";
const ROW_HEADING: string = "text-[clamp(1.875rem,3.4vw,3rem)] font-semibold leading-[1.04] tracking-[-0.04em]";
const BIG_HEADING: string = "text-[clamp(2.125rem,4.2vw,3.75rem)] font-semibold leading-[1.02] tracking-[-0.04em]";
const ROW_LINK: string =
  "inline-flex min-h-11 items-center text-[17px] font-medium text-link underline underline-offset-4 hover:text-foreground " +
  "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring rounded-sm";
const EYEBROW: string = "text-[13px] font-medium uppercase tracking-[0.15em]";
// D4: the hero h1 and the band's display line in the brand display face, scoped to this page by --font-brand-display.
const DISPLAY: string = "font-brand-display font-bold tracking-[-0.02em]";
/** Text in the hero sits above the cartridge (index.css .ink-cartridge is z-index 1). */
const ABOVE_ART: string = "relative z-[2]";

// The cartridge (images/home/README.md): needle tip at 16.27 % / 78.63 % of the image. Decorative, alt="".
const CARTRIDGE_SRC: string = "/images/home/cartridge-cutout-1254.webp";
const CARTRIDGE_SRCSET: string =
  "/images/home/cartridge-cutout-800.webp 800w, /images/home/cartridge-cutout-1254.webp 1254w";
const CARTRIDGE_SIZES: string = "(min-width: 900px) clamp(620px, 65vw, 936px), 404px";

const HOW_IMAGES: readonly string[] = ["stencil", "line", "shade"];

const FIELD_LABEL: string = "relative z-[2] block text-[15px] text-muted-foreground";
const FIELD_INPUT: string =
  "block h-[60px] w-full min-w-0 border-0 bg-transparent p-0 text-[clamp(1.25rem,2vw,1.625rem)] font-medium " +
  "tracking-[-0.02em] text-foreground placeholder:text-muted-foreground " +
  "focus-visible:outline-2 focus-visible:outline-offset-2 focus-visible:outline-ring";

// First-touch public landing surface for unauthenticated root visits (signed-in users are redirected by
// IndexRedirect and never see it). Clients first since LP1 (2026-12-04): one main action, the search form's
// "Discover studios" button; the studio owners' path is the "For studios" band and the header's link. LP3
// (2026-12-06): two rows appear once studios exist (studios near Tirana, latest work). No location prompt here (D7):
// the studios row reads around Tirana.
export function HomePage(): ReactElement {
  const navigate = useNavigate();
  const nearby = useGetNearbyStudiosQuery({ lat: DEFAULT_LAT, lng: DEFAULT_LNG, radiusKm: HOME_NEARBY_RADIUS_KM });
  const latest = useGetPortfolioFeedQuery({ radiusKm: FEED_RADIUS_KM, page: 1, pageSize: HOME_LATEST_MIN });

  const studios = nearby.data ?? [];
  const showStudiosRow: boolean = !nearby.isError && studios.length >= HOME_NEARBY_MIN;
  const photos = latest.data?.items ?? [];
  const showLatest: boolean = !latest.isError && photos.length >= HOME_LATEST_MIN;

  // P2: one field, read by the parser as the visitor types; the search goes to Discover as style, where and q.
  const [searchText, setSearchText] = useState<string>("");
  const parsed: SearchParts = parseSearchQuery(searchText);

  function handleSearch(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    navigate(searchPath(parsed));
  }

  function removePart(kind: ChipKind): void {
    setSearchText(joinSearchText({ ...parsed, [kind]: kind === "rest" ? "" : null }));
  }

  return (
    <PublicContentLayout
      title={SITE_TAGLINE}
      description={SITE_META_DESCRIPTION}
      canonicalPath="/"
      theme="public-ink"
      bleed
    >
      {/* overflow-x: clip, so the cartridge can run off the side of the window without a sideways scroll. */}
      <div className="overflow-x-clip">
        {/* ── Hero: eyebrow, h1, subline, the search; the cartridge's needle draws the search line. ── */}
        <section aria-labelledby="home-hero" className={`ink-hero ${CONTAINER} pb-[clamp(4rem,7vw,6.5rem)]`}>
          {/* Below 900px: the line across the page that the needle tip rests on (index.css). */}
          <span aria-hidden="true" className="ink-phone-rule" />
          <p className={`${ABOVE_ART} ${EYEBROW} text-muted-foreground`}>{HOME_EYEBROW}</p>
          <h1
            id="home-hero"
            className={`${ABOVE_ART} ${DISPLAY} mt-4 max-w-[7.4em] text-[clamp(2.875rem,6vw,5.5rem)] leading-[1.02] text-balance`}
          >
            {HOME_HEADLINE}
          </h1>
          <p className={`${ABOVE_ART} mt-6 max-w-[42ch] text-[clamp(1.0625rem,1.4vw,1.25rem)] text-muted-foreground`}>
            {HOME_SUBLINE}
          </p>

          {/* S1: the search hands over to Discover through the URL (D11). No geolocation on this page. P2: one field
              (a combobox with suggestions), the chips under its line read back what it understood. */}
          <form role="search" aria-label={HOME_SEARCH_LABEL} onSubmit={handleSearch} className="mt-[clamp(2rem,4vw,3.5rem)] max-w-[690px]">
            <SearchField
              text={searchText}
              onTextChange={setSearchText}
              parts={parsed}
              onSearch={(parts) => navigate(searchPath(parts))}
              onRemovePart={removePart}
              fieldClassName="ink-fields"
              labelClassName={FIELD_LABEL}
              inputClassName={`${ABOVE_ART} ${FIELD_INPUT}`}
              aboveClassName={ABOVE_ART}
              // The list takes up room under the search line and pushes the chips, the hint and "Discover studios"
              // down, so it never covers the button (REDESIGN-INK-RELAND R4; the 18 Dec live check failed on that).
              listPlacement="inline"
              decoration={
                <>
                  {/* The search line under the field (16.86:1), drawn from 70 % on load. */}
                  <div aria-hidden="true" data-testid="home-search-line" className="ink-line h-0.5 bg-foreground" />
                  <div aria-hidden="true" data-testid="home-cartridge" className="ink-cartridge">
                    <img
                      src={CARTRIDGE_SRC}
                      srcSet={CARTRIDGE_SRCSET}
                      sizes={CARTRIDGE_SIZES}
                      width={1254}
                      height={1254}
                      alt=""
                      loading="eager"
                      decoding="async"
                    />
                  </div>
                </>
              }
            />
            <button
              type="submit"
              // Keeps focus in the field on mouse-down, so the list doesn't close and move the button out from under
              // the pointer before the click lands. Keyboard users are unaffected: Tab moves focus (the list closes),
              // then Enter submits.
              onMouseDown={(event) => event.preventDefault()}
              className={cn(buttonVariants({
                variant: "default",
                size: "lg",
                wrapLabel: true,
                className: `${ABOVE_ART} mt-7 min-h-[60px] px-8 text-lg font-semibold`,
              }))}
            >
              {HOME_SEARCH_SUBMIT}
            </button>
          </form>

          {/* D4: the caption beside the cartridge, from 900px only (index.css). */}
          <p className={`ink-hero-caption absolute right-[clamp(1.25rem,5.5vw,5rem)] bottom-[clamp(4rem,7vw,6.5rem)] z-[2] ${DISPLAY} text-[23px]`}>
            {HOME_PLATE_CAPTION}
          </p>
        </section>

        {/* ── S8: Browse by style, eight drawn tiles on paper, each into Discover's style filter (D11). ── */}
        <section aria-labelledby="home-styles" className="bg-paper text-paper-foreground">
          <div className={`${CONTAINER} flex flex-wrap items-end justify-between gap-x-8 gap-y-3 pt-[clamp(3rem,6vw,5.5rem)] pb-[clamp(1.75rem,3vw,2.75rem)]`}>
            <h2 id="home-styles" className={BIG_HEADING}>{HOME_STYLES_HEADING}</h2>
            <Link
              to="/discover"
              className="inline-flex min-h-11 items-center rounded-sm text-[17px] font-medium text-paper-link underline underline-offset-4
                         focus-visible:outline-hidden focus-visible:ring-[3px] focus-visible:ring-paper-link"
            >
              {HOME_STYLES_ALL}
            </Link>
          </div>
          {/* 1px ink lines between the tiles: the list's own colour shows through a 1px gap. */}
          <ul data-testid="home-style-tiles" className="grid grid-cols-2 gap-px bg-paper-foreground py-px min-[900px]:grid-cols-4">
            {TATTOO_STYLE_OPTIONS.map((style) => (
              <li key={style.value} className="min-w-0 bg-paper">
                <Link
                  to={`/discover?style=${encodeURIComponent(style.value)}`}
                  className="ink-flash-tile relative flex h-full min-h-11 flex-col justify-between
                             px-[clamp(0.875rem,1.6vw,1.5rem)] pt-[clamp(1rem,2.2vw,2rem)] pb-[clamp(0.875rem,1.4vw,1.25rem)]
                             text-paper-foreground no-underline
                             focus-visible:outline-hidden focus-visible:ring-[3px] focus-visible:ring-inset focus-visible:ring-paper-link"
                >
                  <img
                    src={`/images/home/flash/${style.value}-900.webp`}
                    srcSet={`/images/home/flash/${style.value}-480.webp 480w, /images/home/flash/${style.value}-900.webp 900w`}
                    sizes="(min-width: 900px) 25vw, 50vw"
                    width={900}
                    height={900}
                    alt=""
                    loading="lazy"
                    decoding="async"
                    className="block aspect-square h-auto w-full"
                  />
                  {/* overflow-wrap: two tiles share a 320px screen, so at 200 % text "Watercolor" must be able to break. */}
                  <span className="mt-[clamp(0.75rem,1.6vw,1.5rem)] min-w-0 text-[clamp(1.0625rem,1.6vw,1.375rem)] font-semibold tracking-[-0.02em] [overflow-wrap:anywhere]">
                    {style.label}
                  </span>
                </Link>
              </li>
            ))}
          </ul>
        </section>

        {/* ── S2: studios near Tirana from 3 studios; below that (or on an error, never shown) one line for studios. ── */}
        {nearby.isLoading ? (
          <section aria-labelledby="home-nearby" className={`${CONTAINER} ${SECTION_GAP}`}>
            <h2 id="home-nearby" className={ROW_HEADING}>{HOME_NEARBY_HEADING}</h2>
            <div className="mt-8"><StudioSkeleton count={3} /></div>
          </section>
        ) : showStudiosRow ? (
          <section aria-labelledby="home-nearby" className={`${CONTAINER} ${SECTION_GAP}`}>
            <div className="flex flex-wrap items-end justify-between gap-x-8 gap-y-3">
              <h2 id="home-nearby" className={ROW_HEADING}>{HOME_NEARBY_HEADING}</h2>
              <Link to="/discover?tab=studios" className={ROW_LINK}>{HOME_NEARBY_SEE_ALL}</Link>
            </div>
            <ul className="mt-8 grid grid-cols-[repeat(auto-fit,minmax(min(280px,100%),1fr))] gap-x-6 gap-y-10">
              {studios.slice(0, HOME_NEARBY_MAX).map((studio) => (
                <li key={studio.studioId} className="min-w-0"><StudioCard studio={studio} variant="ink" /></li>
              ))}
            </ul>
          </section>
        ) : (
          <div className={`${CONTAINER} ${SECTION_GAP}`}>
            <p className="max-w-prose text-[17px]">
              {HOME_FIRST_STUDIOS_SENTENCE}{" "}
              <Link to="/register" className={ROW_LINK}>{HOME_FIRST_STUDIOS_LINK}</Link>
            </p>
          </div>
        )}

        {/* ── S3: latest work, only with 12 or more published photos; otherwise nothing in its place (D5). ── */}
        {showLatest && (
          <section aria-labelledby="home-latest" className={`${CONTAINER} ${SECTION_GAP}`}>
            <div className="flex flex-wrap items-end justify-between gap-x-8 gap-y-3">
              <h2 id="home-latest" className={ROW_HEADING}>{HOME_LATEST_HEADING}</h2>
              <Link to="/discover" className={ROW_LINK}>{HOME_LATEST_SEE_MORE}</Link>
            </div>
            <ul className="mt-8 grid grid-cols-3 gap-2 sm:grid-cols-4 lg:grid-cols-6">
              {photos.slice(0, HOME_LATEST_MIN).map((photo) => (
                <li key={photo.imageId} className="min-w-0 bg-paper">
                  <Link
                    to={`/artist/${photo.artistSlug}`}
                    className="block p-1.5 sm:p-2.5 focus-visible:outline-hidden focus-visible:ring-[3px] focus-visible:ring-inset focus-visible:ring-paper-link"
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
          </section>
        )}

        {/* ── S4: how booking works, three steps with their drawings. ── */}
        <section aria-labelledby="home-how" className={`${CONTAINER} ${SECTION_GAP} pb-[clamp(4rem,8vw,7.5rem)]`}>
          <h2 id="home-how" className={BIG_HEADING}>{HOME_HOW_HEADING}</h2>
          <ol className="mt-[clamp(2rem,4vw,3.5rem)] grid list-none grid-cols-[repeat(auto-fit,minmax(min(300px,100%),1fr))] gap-x-[clamp(1.5rem,4vw,4rem)] gap-y-14 p-0">
            {HOME_HOW_STEP_TITLES.map((title, i) => (
              <li key={title} className="flex flex-col gap-3">
                <img
                  src={`/images/home/how/${HOW_IMAGES[i]}-1280.webp`}
                  srcSet={`/images/home/how/${HOW_IMAGES[i]}-640.webp 640w, /images/home/how/${HOW_IMAGES[i]}-1280.webp 1280w`}
                  sizes="(min-width: 900px) 420px, 220px"
                  width={1280}
                  height={1200}
                  alt=""
                  loading="lazy"
                  decoding="async"
                  className="mb-3 block h-auto w-full max-w-[220px] min-[900px]:max-w-[420px]"
                />
                <h3 className="text-2xl font-semibold leading-tight tracking-[-0.02em] text-balance">{`${i + 1}. ${title}`}</h3>
                <p className="max-w-[36ch] text-[17px] text-muted-foreground">{HOME_HOW_STEP_LINES[i]}</p>
              </li>
            ))}
          </ol>
        </section>

        {/* ── S6: the For studios band (D6): one main button, then plain links. ── */}
        <section aria-labelledby="home-for-studios" className="bg-(--ink-band) text-primary-foreground">
          <div className={`${CONTAINER} py-[clamp(3rem,6vw,5.5rem)]`}>
            {/* The eyebrow stays inside the h2 (with a real space) so heading navigation reads "For studios" first. */}
            <h2 id="home-for-studios">
              <span className={`block ${EYEBROW}`}>{HOME_STUDIOS_HEADING}</span>{" "}
              <span className={`mt-3 block text-[clamp(2.75rem,5.4vw,4.75rem)] leading-none ${DISPLAY}`}>{HOME_STUDIOS_DISPLAY}</span>
            </h2>
            <p className="mt-5 text-[clamp(1.25rem,1.8vw,1.625rem)] font-medium">{HOME_STUDIOS_TAGLINE}</p>
            <p className="mt-2.5 max-w-[40em] text-lg">{HOME_STUDIOS_SENTENCE}</p>
            <ul className="mt-6 flex flex-wrap gap-x-8 gap-y-2.5 text-[17px]">
              {HOME_STUDIOS_BULLETS.map((bullet) => (
                <li key={bullet} className="flex items-center gap-2.5">
                  <Check aria-hidden="true" className="h-[18px] w-[18px] shrink-0" strokeWidth={2.25} />
                  {bullet}
                </li>
              ))}
            </ul>
            <div className="mt-[clamp(1.75rem,3vw,2.75rem)] flex flex-wrap items-center gap-x-7 gap-y-3">
              <Link
                to="/register"
                data-testid="home-studios-register"
                className="inline-flex min-h-[60px] items-center rounded-sm bg-background px-7 text-lg font-semibold text-foreground no-underline
                           hover:bg-card focus-visible:outline-hidden focus-visible:ring-[3px] focus-visible:ring-primary-foreground
                           focus-visible:ring-offset-2 focus-visible:ring-offset-(--ink-band)"
              >
                {HOME_STUDIOS_REGISTER_ACTION}
              </Link>
              {([["/features", HOME_STUDIOS_ACTION], ["/pricing", HOME_STUDIOS_PRICING_ACTION], ["/faq", HOME_STUDIOS_FAQ_ACTION]] as const).map(
                ([to, label]) => (
                  <Link
                    key={to}
                    to={to}
                    className="inline-flex min-h-11 items-center rounded-sm text-lg font-medium text-primary-foreground underline underline-offset-4
                               focus-visible:outline-hidden focus-visible:ring-[3px] focus-visible:ring-primary-foreground"
                  >
                    {label}
                  </Link>
                ),
              )}
            </div>
          </div>
        </section>
      </div>
    </PublicContentLayout>
  );
}
