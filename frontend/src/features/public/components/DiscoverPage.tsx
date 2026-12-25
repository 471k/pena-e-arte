import { useEffect, useRef, useState, type FormEvent, type KeyboardEvent, type ReactElement } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { Search } from "lucide-react";
import { Button }         from "@/shared/components/ui/button";
import { SiteFooter }     from "@/shared/components/SiteFooter";
import { cn }             from "@/shared/utils/cn";
import { PortfolioFeed }  from "./PortfolioFeed";
import { DiscoverLocation } from "./DiscoverLocation";
import { DiscoverStudios }  from "./DiscoverStudios";
import { ViewSwitch }       from "./DiscoverView";
import { AuthenticatedNav, BrandMark } from "./PublicPageHeader";
import { DEFAULT_CITY, DEFAULT_LAT, DEFAULT_LNG } from "../defaultLocation";
import { useDocumentMeta } from "@/shared/utils/useDocumentMeta";
import { useAppSelector } from "@/app/hooks";
import { SITE_URL } from "@/shared/constants/legalEntity";
import { ROUTE_META } from "@/shared/seo/siteRoutes";
import { SearchField } from "../search/SearchField";
import { NoSearchResults } from "../search/NoSearchResults";
import {
  joinSearchText,
  parseSearchQuery,
  partsFromParams,
  searchTitle,
  type SearchParts,
} from "../search/parseSearchQuery";
import { SEARCH_SUBMIT, type ChipKind } from "../search/searchCopy";
import {
  cityAt,
  DEFAULT_RADIUS,
  lookUpCity,
  radiusFromParam,
  sortFromParam,
  viewFromParam,
  type CityLookup,
  type DiscoverView,
  type FoundPlace,
  type LocationSource,
  type RadiusChoice,
} from "../discoverLocation";
import {
  DISCOVER_HEADING_STUDIOS,
  DISCOVER_HEADING_WORK,
  locationFailed,
  STUDIO_LINE,
  STUDIO_LINE_LINK,
  TAB_STUDIOS,
  TAB_WORK,
} from "../discoverCopy";

// Discover (DISCOVER-FIXES Step 5, 19 Dec 2026): one column with one left edge; a heading that says what the page is
// for, the search beside one location button, two tabs, labelled filters, a count, and never a dead end.

// ── Constants ─────────────────────────────────────────────────────────────────

/** The fallback city's short name ("Tirana"); the location itself lives in ../defaultLocation (LP3, D7). */
const FALLBACK_CITY: string = DEFAULT_CITY.split(",")[0];

type ActiveTab = "portfolio" | "studios";
const TABS: ReadonlyArray<{ value: ActiveTab; label: string }> = [
  { value: "portfolio", label: TAB_WORK },
  { value: "studios",   label: TAB_STUDIOS },
];

/** What Discover keeps in its address (LP3 D11): the search, the tab, the distance, the order and the view. */
type DiscoverParam = "q" | "where" | "style" | "tab" | "km" | "sort" | "view";

/** Where the page looks. `lat`/`lng` are null until the browser, or the lookup of a link's city, has answered. */
interface DiscoverPlace {
  lat:    number | null;
  lng:    number | null;
  /** "" while the point is known but its town isn't: the page then says "near you". */
  city:   string;
  source: LocationSource;
}

const FALLBACK_PLACE: DiscoverPlace = { lat: DEFAULT_LAT, lng: DEFAULT_LNG, city: FALLBACK_CITY, source: "default" };

// One column for every block of the page, so they all share a left edge.
const COLUMN: string = "mx-auto w-full max-w-6xl px-4";
const NAV_LINK: string =
  "inline-flex items-center rounded-md px-3 py-2 text-xs text-muted-foreground transition-colors hover:bg-muted/40 hover:text-foreground";

// ── Meta ──────────────────────────────────────────────────────────────────────

function DiscoverMeta() {
  useDocumentMeta({
    title:       ROUTE_META["/discover"].title,
    description: ROUTE_META["/discover"].description,
    canonical:   `${SITE_URL}/discover`,
  });
  return null;
}

// ── Main page ─────────────────────────────────────────────────────────────────

export function DiscoverPage(): ReactElement {
  // window.isSecureContext guards against Chrome logging "A Geolocation request can
  // only be fulfilled in a secure context" on every mount when the app is reached over
  // plain HTTP on a non-localhost origin (e.g. a LAN IP) — the API object is present
  // either way, but calling it there is a guaranteed, noisy failure.
  const hasGeo: boolean = "geolocation" in navigator && window.isSecureContext;
  const token  = useAppSelector((s) => s.auth.token);
  const user   = useAppSelector((s) => s.auth.user);
  const role   = useAppSelector((s) => s.auth.role);

  // The search lives in the URL (LP3 D11): ?style= the style, ?where= the city, ?q= the other words, next to ?tab=.
  // Since REDESIGN-INK P2 one field writes all three (its parser splits the text); the URL is what the page searches
  // with, read on every render. Changes are written back with replace (no history entry per search), so a shared
  // link, or Back from a studio page, reproduces the same view. An older link's ?q=fineline&where=Tirana still works:
  // a style or city typed into ?q= is read as its own part (partsFromParams).
  const [searchParams, setSearchParams] = useSearchParams();
  const committed: SearchParts = partsFromParams(searchParams);
  const [initialWhere] = useState<string>(() => committed.city ?? "");
  // The field's text. It shows the search the page holds; while it is being edited, the chips read the edit.
  const [searchText, setSearchText] = useState<string>(() => joinSearchText(committed));
  const fieldParts: SearchParts = searchText === joinSearchText(committed) ? committed : parseSearchQuery(searchText);

  /** One call per action: React Router hands every call in the same tick the same `prev`, so a second one would undo the first. */
  function writeParams(changes: Partial<Record<DiscoverParam, string>>): void {
    setSearchParams((prev) => {
      const next = new URLSearchParams(prev);
      for (const [key, value] of Object.entries(changes)) {
        if (value) next.set(key, value);
        else next.delete(key);
      }
      return next;
    }, { replace: true });
  }

  // ── Where, and how far ────────────────────────────────────────────────────
  // A city in the URL takes the place of the automatic location lookup: asking the browser as well would race
  // the geocode, and whichever answered last would win.
  const autoGeo: boolean = hasGeo && initialWhere === "";
  const [place, setPlace] = useState<DiscoverPlace>(() =>
    initialWhere !== "" ? { lat: null, lng: null, city: initialWhere, source: "search" }
      : autoGeo ? { lat: null, lng: null, city: "", source: "geo" }
        : FALLBACK_PLACE);
  const [locating,    setLocating]    = useState<boolean>(autoGeo);
  const [searchError, setSearchError] = useState<string | null>(null);
  // "Only near …" after an automatic widening (D3): for this visit, so in state, not in the URL.
  const [stayNear,    setStayNear]    = useState<boolean>(false);
  // The browser and the city lookup can answer in any order; only the last thing asked for may set the place.
  const placeRequest = useRef<number>(0);

  const chosenRadius: RadiusChoice | null = radiusFromParam(searchParams.get("km"));
  const radius: RadiusChoice = chosenRadius ?? DEFAULT_RADIUS;

  // The words searched for, applied when the search is (no request per keystroke), on the work tab only: the Studios
  // tab's query can't take them, and says so.
  const keyword: string = committed.rest.trim();

  // Tab state lives in the URL so a shared /discover?tab=studios link opens on the right tab.
  const activeTab: ActiveTab = searchParams.get("tab") === "studios" ? "studios" : "portfolio";

  const view: DiscoverView = viewFromParam(searchParams.get("view"));
  const changeView = (next: DiscoverView): void => writeParams({ view: next === "map" ? "map" : "" });

  // Words search everywhere unless the visitor named a city or chose a distance: someone looking for an artist by
  // name must not miss them because of a location the page guessed. The button then says "Anywhere" too.
  const shownRadius: RadiusChoice =
    activeTab === "portfolio" && keyword !== "" && place.source !== "search" && chosenRadius === null ? "anywhere" : radius;

  /** Asks the browser. `byHand`: the visitor pressed "Use my location", so a refusal is said out loud. */
  function askBrowser(byHand: boolean): void {
    const request: number = ++placeRequest.current;
    navigator.geolocation.getCurrentPosition(
      (position) => {
        if (request !== placeRequest.current) return;
        const { latitude, longitude } = position.coords;
        setLocating(false);
        setPlace({ lat: latitude, lng: longitude, city: "", source: "geo" });
        void cityAt(latitude, longitude).then((city) => {
          if (request === placeRequest.current) setPlace({ lat: latitude, lng: longitude, city, source: "geo" });
        });
      },
      () => {
        if (request !== placeRequest.current) return;
        setLocating(false);
        setPlace(FALLBACK_PLACE);
        if (byHand) setSearchError(locationFailed(FALLBACK_CITY));
      },
      // 8s was too tight for a cold location fix (Windows Location Services can take
      // several seconds to warm up on the first request of a session) — a real,
      // reproduced timeout on first mount fell through to the fallback even
      // though a retry moments later resolved correctly.
      { timeout: 15_000, maximumAge: byHand ? 0 : 60_000 },
    );
  }

  /** The search names a city: find it. `fromUrl`: nothing else has set a place yet, so a failure needs the fallback. */
  function findCity(city: string, fromUrl: boolean): void {
    const request: number = ++placeRequest.current;
    void lookUpCity(city).then((found: CityLookup) => {
      if (request !== placeRequest.current) return;
      if (found.ok) {
        setPlace({ lat: found.place.lat, lng: found.place.lng, city: found.place.label, source: "search" });
        return;
      }
      setSearchError(found.message);
      if (fromUrl) setPlace(FALLBACK_PLACE);
    });
  }

  // On load: ask the browser, or look up the link's city, once. Acceptable useEffect: a browser API's side effect,
  // and one lookup per page load (the one a search makes); the ref keeps StrictMode's double mount from asking twice.
  const startedRef = useRef<boolean>(false);
  useEffect(() => {
    if (startedRef.current) return;
    startedRef.current = true;
    if (initialWhere !== "") findCity(initialWhere, true);
    else if (autoGeo) askBrowser(false);
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once, on mount, with the URL's value
  }, []);

  function forgetCity(): void {
    placeRequest.current += 1;
    setLocating(false);
    setSearchError(null);
    setPlace(FALLBACK_PLACE);
  }

  // ── The location picker ───────────────────────────────────────────────────
  function handlePlace(found: FoundPlace, chosen: RadiusChoice): void {
    placeRequest.current += 1;
    setLocating(false);
    setSearchError(null);
    setPlace({ lat: found.lat, lng: found.lng, city: found.label, source: "search" });
    setSearchText(joinSearchText({ ...committed, city: found.where }));
    writeParams({ where: found.where, km: String(chosen) });
  }

  function handleNoCity(): void {
    forgetCity();
    setSearchText(joinSearchText({ ...committed, city: null }));
    writeParams({ where: "", km: "anywhere" });
  }

  function handleUseMyLocation(chosen: RadiusChoice): void {
    setSearchError(null);
    setLocating(true);
    setSearchText(joinSearchText({ ...committed, city: null }));
    writeParams({ where: "", km: String(chosen) });
    askBrowser(true);
  }

  // ── The one search field (REDESIGN-INK P2) ────────────────────────────────
  // Runs a search: the URL takes all three parts (style, words, city), the field shows them back, and only a city
  // that changed is looked up. A city taken away means every city ("Japanese in every city"), so the distance goes
  // to Anywhere with it; a new city after that starts from the usual distance again.
  function applySearch(parts: SearchParts): void {
    const changes: Partial<Record<DiscoverParam, string>> = {
      style: parts.style ?? "", q: parts.rest.trim(), where: parts.city ?? "",
    };
    const cityChanged: boolean = (parts.city ?? "") !== (committed.city ?? "");
    if (cityChanged && !parts.city) changes.km = "anywhere";
    else if (cityChanged && radius === "anywhere") changes.km = "";
    setSearchText(joinSearchText(parts));
    writeParams(changes);
    if (!cityChanged) return;
    if (!parts.city) {
      forgetCity();
      return;
    }
    setLocating(false);
    setSearchError(null);
    findCity(parts.city, false);
  }

  function handleSearchSubmit(event: FormEvent<HTMLFormElement>): void {
    event.preventDefault();
    applySearch(fieldParts);
  }

  // A chip's ✕ takes its part out of the text and out of the search.
  function removePart(kind: ChipKind): void {
    applySearch({ ...fieldParts, [kind]: kind === "rest" ? "" : null });
  }

  // ── Tabs (the APG tabs pattern: one tab stop, the arrow keys move and select) ─────────────────────────────
  const tabRefs = useRef<Record<ActiveTab, HTMLButtonElement | null>>({ portfolio: null, studios: null });

  function selectTab(tab: ActiveTab): void {
    writeParams({ tab: tab === "portfolio" ? "" : tab });
  }

  function goToTab(tab: ActiveTab): void {
    selectTab(tab);
    tabRefs.current[tab]?.focus();
  }

  function handleTabKey(event: KeyboardEvent<HTMLButtonElement>): void {
    const other: ActiveTab = activeTab === "portfolio" ? "studios" : "portfolio";
    const target: ActiveTab | null =
      event.key === "ArrowRight" || event.key === "ArrowLeft" ? other
        : event.key === "Home" ? TABS[0].value
          : event.key === "End" ? TABS[TABS.length - 1].value
            : null;
    if (target === null) return;
    event.preventDefault();
    goToTab(target);
  }

  // P2.4: with a search, the h1 reads it ("Blackwork in Durrës", "Japanese", "Studios in Elbasan").
  const heading: string = searchTitle(committed) || (activeTab === "studios" ? DISCOVER_HEADING_STUDIOS : DISCOVER_HEADING_WORK);

  // ── Render ────────────────────────────────────────────────────────────────
  return (
    <div className="@container min-h-screen bg-background flex flex-col pb-[var(--cookie-bar-h,0px)]">
      <DiscoverMeta />

      {/* ── Sticky header ───────────────────────────────────────────────── */}
      {/* Not sticky on a short viewport (short-viewport, max-height 30rem; see index.css): at 400% zoom it would cover
          too much of the page and of any focused control (WCAG 2.4.11). z-40, below the dialogs' z-50: the location
          picker and the photo viewer open over it.
          Nor where it wraps (23 Dec 2026): at 200% text on a small phone it and the cookie notice covered the whole page.
          The page root is a size container for this. Measured in Chromium with the micro mark: the row needs 20.5rem
          signed out; signed in, 12.5rem covers every width at which it wraps at 200% text. */}
      <header
        className={cn(
          "sticky short-viewport:relative top-0 z-40 border-b border-rule bg-background/95 backdrop-blur-sm",
          token ? "@max-[12.5rem]:relative" : "@max-[20.5rem]:relative",
        )}
      >
        {/* flex-wrap on the row and the nav (LP3), as in PublicPageHeader: at 200% text the links drop to
            another line instead of running past a 320px screen. */}
        <div className={cn(COLUMN, "flex flex-wrap items-center justify-between gap-y-1 py-2.5")}>
          {/* REDESIGN-INK: Discover is always the ink palette (router.tsx), so the logo uses its on-dark files in both schemes. */}
          <BrandMark fullFrom={390} surface="dark" />

          <nav className="flex flex-wrap items-center justify-end gap-1" aria-label="Site navigation">
            <Link to="/map" className={NAV_LINK}>Map</Link>

            {token ? (
              <AuthenticatedNav user={user} role={role} />
            ) : (
              <>
                <Link to="/login" className={NAV_LINK}>Sign in</Link>
                <Link to="/client-register" className={NAV_LINK}>Sign up</Link>
                {/* "For studios" replaced "Register studio" here (LP1, 2026-12-04). A plain outline since
                    DISCOVER-FIXES 5.2: the one filled violet on the page is the Search button. */}
                <Link to="/features"
                  className="inline-flex items-center rounded-md border border-border px-3 py-2 text-xs font-medium text-foreground
                             transition-colors hover:bg-accent hover:text-accent-foreground
                             focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring">
                  For studios
                </Link>
              </>
            )}
          </nav>
        </div>
      </header>

      {/* ── Content area ─────────────────────────────────────────────────── */}
      <main className={cn(COLUMN, "flex-1 pb-8 pt-7 page-md:pt-10")}>
        <h1 className="mb-5 text-3xl font-semibold leading-tight tracking-[-0.01em] [overflow-wrap:anywhere] page-md:text-4xl">
          {heading}
        </h1>

        {/* The search, and the location beside it from page-md (800px), under it and full width on a phone. */}
        <div className="flex flex-col gap-3 page-md:flex-row page-md:items-start">
          <form role="search" aria-label="Search studios" data-support-target="discover-search" onSubmit={handleSearchSubmit} className="min-w-0 page-md:flex-1">
            <SearchField
              text={searchText}
              onTextChange={setSearchText}
              parts={fieldParts}
              onSearch={applySearch}
              onRemovePart={removePart}
              fieldClassName="grid grid-cols-[minmax(0,1fr)_auto] gap-x-2 gap-y-1"
              labelClassName="col-span-2 text-sm text-muted-foreground"
              inputClassName="h-11 w-full min-w-0 rounded-md border border-input bg-background px-3 text-base text-foreground
                              placeholder:text-muted-foreground focus:outline-hidden focus:ring-2 focus:ring-ring"
              decoration={
                <Button
                  type="submit"
                  aria-label={SEARCH_SUBMIT}
                  className="h-11 w-11 bg-primary p-0 text-primary-foreground hover:bg-primary-hover border-0"
                >
                  <Search className="h-4 w-4" aria-hidden="true" />
                </Button>
              }
            />
          </form>
          {/* pt-6: the search label's line and the gap under it, so the button sits level with the field. */}
          <div className="min-w-0 page-md:max-w-xs page-md:shrink-0 page-md:pt-6">
            <DiscoverLocation
              city={place.city}
              radius={shownRadius}
              locating={locating}
              hasGeo={hasGeo}
              onPlace={handlePlace}
              onRadius={(chosen) => writeParams({ km: String(chosen) })}
              onNoCity={handleNoCity}
              onUseMyLocation={handleUseMyLocation}
            />
          </div>
        </div>

        {searchError && <p className="mt-3 text-sm text-destructive-text" role="alert">{searchError}</p>}

        {/* flex-wrap (LP3): at 200% text the two tabs are wider than a 320px screen; the second drops below. The switch
            is beside the tabs from page-md (800px), and in the result bar below it. */}
        <div className="mt-6 flex items-end justify-between gap-4 border-b border-rule">
          <div role="tablist" aria-label="What to show" className="flex flex-wrap">
            {TABS.map((tab) => {
              const selected: boolean = activeTab === tab.value;
              return (
                <button
                  key={tab.value}
                  ref={(element) => { tabRefs.current[tab.value] = element; }}
                  type="button"
                  role="tab"
                  id={`tab-${tab.value}`}
                  aria-selected={selected}
                  aria-controls={`panel-${tab.value}`}
                  tabIndex={selected ? 0 : -1}
                  onClick={() => selectTab(tab.value)}
                  onKeyDown={handleTabKey}
                  className={cn(
                    "-mb-px min-h-12 border-b-2 px-[16px] text-base transition-colors",
                    "focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-inset focus-visible:ring-ring",
                    selected
                      ? "border-primary font-semibold text-foreground"
                      : "border-transparent font-medium text-muted-foreground hover:text-foreground",
                  )}
                >
                  {tab.label}
                </button>
              );
            })}
          </div>
          <ViewSwitch view={view} onViewChange={changeView} className="mb-1.5 hidden shrink-0 page-md:inline-flex" />
        </div>

        {/* Tab panel with fade transition on switch */}
        <div key={activeTab} className="animate-in fade-in pt-5">
          <div id="panel-portfolio" role="tabpanel" aria-labelledby="tab-portfolio" hidden={activeTab !== "portfolio"}>
            {activeTab === "portfolio" && (
              <PortfolioFeed
                view={view}
                onViewChange={changeView}
                lat={place.lat}
                lng={place.lng}
                radius={shownRadius}
                keyword={keyword}
                locationSource={place.source}
                city={place.city}
                sort={sortFromParam(searchParams.get("sort"))}
                onSortChange={(sort) => writeParams({ sort: sort === "newest" ? "" : sort })}
                stayNear={stayNear}
                onStayNear={() => setStayNear(true)}
                onRadiusChange={(chosen) => writeParams({ km: String(chosen) })}
                onClearWords={() => applySearch({ ...committed, rest: "" })}
                onBrowseStudios={() => goToTab("studios")}
                style={committed.style ?? ""}
                onStyleChange={(style) => applySearch({ ...committed, style: style || null })}
                noResults={committed.city !== null ? <NoSearchResults parts={committed} onSearch={applySearch} /> : undefined}
              />
            )}
          </div>

          <div id="panel-studios" role="tabpanel" aria-labelledby="tab-studios" hidden={activeTab !== "studios"}>
            {activeTab === "studios" && (
              <DiscoverStudios
                view={view}
                onViewChange={changeView}
                lat={place.lat}
                lng={place.lng}
                radius={radius}
                locationSource={place.source}
                city={place.city}
                search={committed}
                onSearch={applySearch}
                stayNear={stayNear}
                onStayNear={() => setStayNear(true)}
                onRadiusChange={(chosen) => writeParams({ km: String(chosen) })}
                onSeeWork={() => goToTab("portfolio")}
              />
            )}
          </div>
        </div>

        {/* D11: the studios' way in, once, after the clients' results. */}
        {!token && (
          <p className="mt-10 border-t border-rule pt-5 text-sm text-muted-foreground">
            {STUDIO_LINE}{" "}
            <Link
              to="/register"
              className="text-link underline underline-offset-4 hover:text-foreground focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
            >
              {STUDIO_LINE_LINK}
            </Link>
          </p>
        )}
      </main>

      <SiteFooter />
    </div>
  );
}
