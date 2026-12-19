import { useCallback, useEffect, useRef, useState, type FormEvent } from "react";
import { Link, useSearchParams } from "react-router-dom";
import { Locate, MapPin, Search } from "lucide-react";
import { Button }         from "@/shared/components/ui/button";
import { PortfolioFeed }  from "./PortfolioFeed";
import { StudioCard, StudioSkeleton } from "./StudioCard";
import { AuthenticatedNav, BrandMark } from "./PublicPageHeader";
import { useGetNearbyStudiosQuery } from "../publicApi";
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
import { SEARCH_SUBMIT, studiosTabScopeLine, type ChipKind } from "../search/searchCopy";

// ── Constants ─────────────────────────────────────────────────────────────────

const RADII = [10, 25, 50, 100] as const;
type Radius = (typeof RADII)[number];

// The fallback location (Tirana since LP3, D7) lives in ../defaultLocation so the home page reads the same one.

type ActiveTab = "portfolio" | "studios";

/** The search state Discover keeps in its address (LP3 D11), next to the existing `tab`. */
type DiscoverParam = "q" | "where" | "style" | "tab";

// ── Types ─────────────────────────────────────────────────────────────────────

interface NominatimResult {
  lat:          string;
  lon:          string;
  display_name: string;
}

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

export function DiscoverPage() {
  // window.isSecureContext guards against Chrome logging "A Geolocation request can
  // only be fulfilled in a secure context" on every mount when the app is reached over
  // plain HTTP on a non-localhost origin (e.g. a LAN IP) — the API object is present
  // either way, but calling it there is a guaranteed, noisy failure.
  const hasGeo = "geolocation" in navigator && window.isSecureContext;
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
  // A city in the URL takes the place of the automatic location lookup: asking the browser as well would race
  // the geocode, and whichever answered last would win.
  const autoGeo = hasGeo && initialWhere === "";
  const locationPending = autoGeo || initialWhere !== "";

  function writeParams(changes: Partial<Record<DiscoverParam, string>>) {
    setSearchParams((prev) => {
      const next = new URLSearchParams(prev);
      for (const [key, value] of Object.entries(changes)) {
        if (value) next.set(key, value);
        else next.delete(key);
      }
      return next;
    }, { replace: true });
  }

  const [lat,           setLat]           = useState<number | null>(locationPending ? null : DEFAULT_LAT);
  const [lng,           setLng]           = useState<number | null>(locationPending ? null : DEFAULT_LNG);
  const [locationName,  setLocationName]  = useState<string>(locationPending ? "" : DEFAULT_CITY);
  const [isGeoLocating, setIsGeoLocating] = useState<boolean>(autoGeo);
  const [radiusKm,      setRadiusKm]      = useState<Radius>(50);
  const [searchError,   setSearchError]   = useState<string | null>(null);
  // Default on: once the user's location resolves, the feed should immediately
  // prioritize nearby work rather than requiring an extra click on "Near me"
  // (the header already displays the resolved location, implying it's in use).
  const [nearOnly,      setNearOnly]      = useState(true);

  // Tracks WHY lat/lng currently holds the value it does — needed because a
  // keyword search must ignore ambient location ("geo"/"default") but must
  // respect an explicit city search ("search"). See PortfolioFeed.tsx's
  // useLocationScope for how this is consumed.
  type LocationSource = "geo" | "default" | "search";
  const [locationSource, setLocationSource] = useState<LocationSource>(autoGeo ? "geo" : "default");

  // The words searched for: the search's words part, applied when the search is (no request per keystroke; P2
  // dropped the old "What" field's 400 ms debounce with the field). Since P2 they apply on the Portfolio tab only
  // still: the Studios tab's query can't take them, and says so.
  const keyword: string = committed.rest.trim();

  // Tab state lives in the URL so a shared /discover?tab=studios link opens on the
  // right tab instead of always defaulting to portfolio.
  const activeTab: ActiveTab = searchParams.get("tab") === "studios" ? "studios" : "portfolio";
  function setActiveTab(tab: ActiveTab) {
    writeParams({ tab: tab === "portfolio" ? "" : tab });
  }

  // ── Reverse geocode ───────────────────────────────────────────────────────
  const reverseGeocode = useCallback(async (latitude: number, longitude: number) => {
    try {
      const res  = await fetch(
        `https://nominatim.openstreetmap.org/reverse?format=json&lat=${latitude}&lon=${longitude}`,
        { headers: { "Accept-Language": "en" } },
      );
      const data = (await res.json()) as {
        address?: { city?: string; town?: string; village?: string; country?: string };
      };
      const place   = data.address?.city ?? data.address?.town ?? data.address?.village ?? "";
      const country = data.address?.country ?? "";
      setLocationName(place && country ? `${place}, ${country}` : place || DEFAULT_CITY);
    } catch {
      setLocationName(DEFAULT_CITY);
    }
  }, []);

  // Geolocation denied/unavailable/timed out — don't silently pretend DEFAULT_CITY was
  // the user's detected location: that combined with nearOnly's default 50km radius
  // made real, unrelated-city results disappear with no indication anything failed.
  // Falling back to the default anchor with nearOnly off shows all results instead.
  function handleGeoFailure() {
    setLat(DEFAULT_LAT);
    setLng(DEFAULT_LNG);
    setLocationName(DEFAULT_CITY);
    setLocationSource("default");
    setNearOnly(false);
    setIsGeoLocating(false);
  }

  // ── Geolocation on mount ──────────────────────────────────────────────────
  // Acceptable useEffect: browser API side-effect, not data fetching.
  useEffect(() => {
    if (!autoGeo) return;
    navigator.geolocation.getCurrentPosition(
      async (pos) => {
        setLat(pos.coords.latitude);
        setLng(pos.coords.longitude);
        setIsGeoLocating(false);
        setLocationSource("geo");
        await reverseGeocode(pos.coords.latitude, pos.coords.longitude);
      },
      () => handleGeoFailure(),
      // 8s was too tight for a cold location fix (Windows Location Services can take
      // several seconds to warm up on the first request of a session) — a real,
      // reproduced timeout on first mount fell through to handleGeoFailure below even
      // though a retry moments later resolved correctly.
      { timeout: 15_000, maximumAge: 60_000 },
    );
  }, [autoGeo, reverseGeocode]);

  // ── ?where= on load ───────────────────────────────────────────────────────
  // Runs the same city search a submit runs, once (F3: one Nominatim call per page load, the call a submit
  // makes; useAddressGeocode calls the same service from an effect too). The ref keeps StrictMode's double
  // mount from geocoding twice.
  const geocodedWhereRef = useRef(false);
  useEffect(() => {
    if (initialWhere === "" || geocodedWhereRef.current) return;
    geocodedWhereRef.current = true;
    void handleLocationSearch(initialWhere, true);
    // eslint-disable-next-line react-hooks/exhaustive-deps -- once, on mount, with the URL's value
  }, []);

  // ── Re-trigger geolocation ────────────────────────────────────────────────
  function handleUseMyLocation() {
    if (!hasGeo) return;
    setIsGeoLocating(true);
    setLocationName("");
    writeParams({ where: "" });
    setSearchText(joinSearchText({ ...committed, city: null }));
    navigator.geolocation.getCurrentPosition(
      async (pos) => {
        setLat(pos.coords.latitude);
        setLng(pos.coords.longitude);
        setIsGeoLocating(false);
        setLocationSource("geo");
        await reverseGeocode(pos.coords.latitude, pos.coords.longitude);
      },
      () => handleGeoFailure(),
      { timeout: 15_000, maximumAge: 0 },
    );
  }

  // ── Forward geocode ───────────────────────────────────────────────────────
  // fromUrl: the city came from ?where= on load. Nothing else has set a location then, so a failed lookup
  // falls back to the default city (as a denied geolocation does) instead of leaving the page without one.
  async function handleLocationSearch(query: string, fromUrl: boolean = false) {
    const q = query.trim();
    if (!q) return;
    setSearchError(null);
    try {
      const res     = await fetch(
        `https://nominatim.openstreetmap.org/search?format=json&q=${encodeURIComponent(q)}&limit=1`,
        { headers: { "Accept-Language": "en" } },
      );
      const results = (await res.json()) as NominatimResult[];
      if (results.length === 0) {
        setSearchError("Location not found. Try a different city name.");
        if (fromUrl) handleGeoFailure();
        return;
      }
      const [first] = results;
      setLat(parseFloat(first.lat));
      setLng(parseFloat(first.lon));
      setLocationName(first.display_name.split(",").slice(0, 2).join(", ").trim());
      setLocationSource("search");
    } catch {
      setSearchError("Could not reach location service. Try again.");
      if (fromUrl) handleGeoFailure();
    }
  }

  // ── The one search field (REDESIGN-INK P2) ────────────────────────────────
  // Runs a search: the URL takes all three parts (style, words, city), the field shows them back, and only a city
  // that changed is looked up (a city taken away shows every city, as a denied location does).
  function applySearch(parts: SearchParts) {
    setSearchText(joinSearchText(parts));
    writeParams({ style: parts.style ?? "", q: parts.rest.trim(), where: parts.city ?? "" });
    if ((parts.city ?? "") === (committed.city ?? "")) return;
    if (parts.city) void handleLocationSearch(parts.city);
    else handleGeoFailure();
  }

  function handleSearchSubmit(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    applySearch(fieldParts);
  }

  // A chip's ✕ takes its part out of the text and out of the search.
  function removePart(kind: ChipKind) {
    applySearch({ ...fieldParts, [kind]: kind === "rest" ? "" : null });
  }

  const title: string = searchTitle(committed);
  const isSearch: boolean = committed.style !== null || committed.city !== null;

  // ── Studios query (only runs on Studios tab) ──────────────────────────────
  const { data: studios, isLoading: isStudiosLoading, isFetching: isStudiosFetching } =
    useGetNearbyStudiosQuery(
      { lat: lat!, lng: lng!, radiusKm },
      { skip: activeTab !== "studios" || lat === null || lng === null },
    );

  const isLoadingStudios = lat === null || isStudiosLoading || isStudiosFetching;

  // ── Render ────────────────────────────────────────────────────────────────
  return (
    <div className="min-h-screen bg-background flex flex-col">
      <DiscoverMeta />

      {/* ── Sticky header ───────────────────────────────────────────────── */}
      {/* Not sticky on a short viewport (short-viewport, max-height 30rem; see index.css): at 400% zoom (320x256)
          this header is 234px tall and would leave 22px of the viewport for the page and for any focused control
          (WCAG 2.4.11). A portrait phone has the height, so it stays pinned there. */}
      <header className="sticky short-viewport:relative top-0 z-[100] border-b bg-background/95 backdrop-blur-sm">
        {/* Top row: brand + nav */}
        {/* flex-wrap on the row and the nav (LP3), as in PublicPageHeader: at 200% text the links drop to
            another line instead of running past a 320px screen. */}
        <div className="flex flex-wrap items-center justify-between gap-y-1 px-4 py-2.5">
          {/* REDESIGN-INK: Discover is always the ink palette (router.tsx), so the logo uses its on-dark files in both schemes. */}
          <BrandMark fullFrom={390} surface="dark" />

          <nav className="flex flex-wrap items-center justify-end gap-1" aria-label="Site navigation">
            <Link to="/map"
              className="text-xs text-muted-foreground hover:text-foreground
                         transition-colors px-3 py-2 rounded-md hover:bg-muted/40">
              Map
            </Link>

            {token ? (
              <AuthenticatedNav user={user} role={role} />
            ) : (
              <>
                <Link to="/login"
                  className="text-xs text-muted-foreground hover:text-foreground
                             transition-colors px-3 py-2 rounded-md hover:bg-muted/40">
                  Sign in
                </Link>
                <Link to="/client-register"
                  className="text-xs text-muted-foreground hover:text-foreground
                             transition-colors px-3 py-2 rounded-md hover:bg-muted/40">
                  Sign up
                </Link>
                {/* "For studios" replaced "Register studio" here (LP1, 2026-12-04); registration stays one
                    click away in this page's footer. Same classes as PublicPageHeader's link. */}
                <Link to="/features"
                  className="text-xs font-medium px-3 py-2 rounded-md
                             border-2 border-primary text-link bg-accent/40 hover:bg-accent
                             transition-colors
                             focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring">
                  For studios
                </Link>
              </>
            )}
          </nav>
        </div>

        {/* Value-prop strip for logged-out visitors */}
        {!token && (
          <div className="px-4 pt-1 pb-2.5 border-b border-border/40">
            <p className="text-xs text-muted-foreground max-w-sm">
              Discover tattoo artists and studios near you. Browse portfolios, read
              reviews, and book your next session.
            </p>
          </div>
        )}

        {/* Bottom row: search + tabs + location toggle. flex-wrap: the search takes the full row below page-md
            (800, slice 6e; REDESIGN-INK P2.4), and sits beside the tabs and the location chip from there. */}
        <div className="flex flex-wrap items-start gap-2 px-4 pb-2.5 pt-2.5">
          {/* The one search field (REDESIGN-INK P2.4): the full row below 800px, beside the tabs from there. */}
          <form
            role="search"
            aria-label="Search studios"
            onSubmit={handleSearchSubmit}
            className="min-w-full flex-1 page-md:min-w-0 page-md:max-w-xl"
          >
            <SearchField
              text={searchText}
              onTextChange={setSearchText}
              parts={fieldParts}
              onSearch={applySearch}
              onRemovePart={removePart}
              fieldClassName="grid grid-cols-[minmax(0,1fr)_auto] gap-x-2 gap-y-1"
              labelClassName="col-span-2 text-xs text-muted-foreground"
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

          {/* Tab toggle — underline style with pronounce active state */}
          <div
            role="tablist"
            aria-label="Content type"
            // flex-wrap (LP3): at 200% text the two tabs are wider than a 320px screen; the second drops below.
            className="flex flex-wrap items-center gap-0 border-b border-border/40"
          >
            {(["portfolio", "studios"] as const).map((tab) => (
              <button
                key={tab}
                role="tab"
                id={`tab-${tab}`}
                aria-selected={activeTab === tab}
                aria-controls={`panel-${tab}`}
                onClick={() => setActiveTab(tab)}
                className={`px-4 py-2 text-xs font-medium transition-colors capitalize
                            border-b-2 -mb-px
                            ${activeTab === tab
                              ? "border-primary text-foreground font-semibold"
                              : "border-transparent text-muted-foreground hover:text-foreground"
                            }`}
              >
                {tab === "portfolio" ? "Portfolio" : "Studios"}
              </button>
            ))}
          </div>

          {/* Location state. flex-wrap + min-w-0 (LP3): at 200% text on a 320px screen it ran past the edge. */}
          <div className="flex flex-wrap min-w-0 items-center gap-1.5 ml-auto">
            {isGeoLocating ? (
              <span className="text-xs text-muted-foreground animate-pulse flex items-center gap-1">
                <Locate className="h-3 w-3" aria-hidden="true" />
                Detecting…
              </span>
            ) : locationName ? (
              <>
                {/* "Near me" toggle — shown only on portfolio tab */}
                {activeTab === "portfolio" && lat !== null && (
                  <button
                    type="button"
                    aria-pressed={nearOnly}
                    aria-label={nearOnly
                      ? "Location filter active — click to show all"
                      : "Filter to near me"}
                    onClick={() => setNearOnly((v) => !v)}
                    className={`flex items-center gap-1 text-xs px-2 py-1 rounded-full border
                                transition-colors ${
                                  nearOnly
                                    ? "bg-primary/20 border-primary/60 text-link"
                                    : "border-border text-muted-foreground hover:text-foreground"
                                }`}
                  >
                    <MapPin className="h-3 w-3" aria-hidden="true" />
                    Near me
                  </button>
                )}
                <span aria-hidden="true" className="text-border select-none hidden sm:block">·</span>
                <span className="text-xs text-muted-foreground hidden sm:block truncate max-w-[140px]"
                      aria-label={`Current location: ${locationName}`}>
                  {locationName}
                </span>
              </>
            ) : hasGeo ? (
              <button
                type="button"
                onClick={handleUseMyLocation}
                className="flex items-center gap-1 text-xs text-link hover:text-foreground transition-colors"
              >
                <Locate className="h-3 w-3" aria-hidden="true" />
                Use my location
              </button>
            ) : null}
          </div>
        </div>

        {searchError && (
          <p className="px-4 pb-2 text-xs text-destructive-text" role="alert">{searchError}</p>
        )}
      </header>

      {/* ── Content area ─────────────────────────────────────────────────── */}
      <main className="flex-1 px-4 py-5 max-w-6xl mx-auto w-full">

        {/* Exactly one h1 in every state. The visible one belongs to the hero below, which only a signed-out
            visitor with no location yet sees; everyone else got a page with no h1 at all. The design has no
            visible heading once the feed is showing, so it is visually hidden: a screen reader still lands on
            it and the page still has a name in the heading outline. */}
        {/* P2.4: with a search, the h1 reads it ("Blackwork in Durrës", "Japanese", "Studios in Elbasan"). */}
        {title ? (
          <h1 className="mb-4 text-[clamp(1.75rem,4vw,2.5rem)] font-semibold leading-tight tracking-[-0.03em] [overflow-wrap:anywhere]">
            {title}
          </h1>
        ) : (token || locationName) && (
          <h1 className="sr-only">Discover tattoo artists and studios</h1>
        )}

        {/* Value-prop hero for first-time logged-out visitors (before location is known) */}
        {!title && !token && !locationName && (
          <section aria-labelledby="hero-heading" className="py-10 text-center space-y-3">
            <h1 id="hero-heading" className="text-2xl font-bold tracking-tight">
              Discover tattoo artists near you
            </h1>
            <p className="text-sm text-muted-foreground max-w-md mx-auto">
              Browse portfolios from studios worldwide, filter by style, and find the
              artist who matches your vision.
            </p>
            <div className="flex items-center justify-center gap-3 pt-1">
              <Link to="/login"
                className="text-sm text-link hover:text-foreground underline
                           underline-offset-4 transition-colors">
                Sign in
              </Link>
              <span aria-hidden="true" className="text-border">·</span>
              <Link to="/client-register"
                className="text-sm text-link hover:text-foreground underline
                           underline-offset-4 transition-colors">
                Sign up as a client
              </Link>
              <span aria-hidden="true" className="text-border">·</span>
              <Link to="/register"
                className="text-sm font-medium px-4 py-1.5 rounded-md
                           bg-primary hover:bg-primary-hover text-primary-foreground transition-colors">
                Start your free trial
              </Link>
            </div>
          </section>
        )}

        {/* Tab panel with fade transition on switch */}
        <div key={activeTab} className="animate-in fade-in">
          {/* Portfolio tab */}
          <div
            id="panel-portfolio"
            role="tabpanel"
            aria-labelledby="tab-portfolio"
            hidden={activeTab !== "portfolio"}
          >
            {activeTab === "portfolio" && (
              <PortfolioFeed
                lat={lat}
                lng={lng}
                radiusKm={radiusKm}
                nearOnly={nearOnly}
                keyword={keyword}
                locationSource={locationSource}
                locationLabel={locationName}
                style={committed.style ?? ""}
                onStyleChange={(style) => applySearch({ ...committed, style: style || null })}
                emptyState={isSearch ? <NoSearchResults parts={committed} onSearch={applySearch} /> : undefined}
              />
            )}
          </div>

          {/* Studios tab */}
          <div
            id="panel-studios"
            role="tabpanel"
            aria-labelledby="tab-studios"
            hidden={activeTab !== "studios"}
          >
            {activeTab === "studios" && (
              <div className="space-y-4">
                {/* Radius selector */}
                <div className="flex items-center gap-2">
                  <span className="text-xs text-muted-foreground">Within</span>
                  <select
                    value={radiusKm}
                    onChange={(e) => setRadiusKm(parseInt(e.target.value, 10) as Radius)}
                    aria-label="Search radius"
                    className="h-9 rounded-md border bg-background px-3 text-sm text-foreground
                               focus:outline-hidden focus:ring-2 focus:ring-ring"
                  >
                    {RADII.map((r) => (
                      <option key={r} value={r}>{r} km</option>
                    ))}
                  </select>
                </div>

                {isLoadingStudios ? (
                  <StudioSkeleton />
                ) : (!studios || studios.length === 0) && isSearch ? (
                  <NoSearchResults parts={committed} onSearch={applySearch} />
                ) : !studios || studios.length === 0 ? (
                  <div className="flex flex-col items-center gap-4 py-20 text-center">
                    <MapPin className="h-8 w-8 text-muted-foreground/40" aria-hidden="true" />
                    <div className="space-y-1">
                      <p className="text-base font-semibold">No studios found nearby</p>
                      <p className="text-sm text-muted-foreground">Try a larger radius.</p>
                    </div>
                    <Link to="/register"
                      className="text-sm text-link hover:text-foreground underline underline-offset-4">
                      Start your free trial →
                    </Link>
                  </div>
                ) : (
                  <>
                    {/* P2.4: the nearby query takes no style or words; say so rather than seem to apply them. */}
                    {(committed.style !== null || keyword !== "") && (
                      <p className="text-sm text-muted-foreground" data-testid="studios-scope-line">
                        {studiosTabScopeLine(committed, committed.city ?? locationName)}
                      </p>
                    )}
                    <p
                      className="text-sm font-medium"
                      aria-live="polite"
                      aria-atomic="true"
                    >
                      {studios.length} studio{studios.length !== 1 ? "s" : ""} near{" "}
                      <span className="text-foreground/70">{locationName}</span>{" "}
                      within {radiusKm} km
                    </p>
                    <div className="grid grid-cols-1 gap-4 page-md:grid-cols-2 page-lg:grid-cols-3">
                      {studios.map((s) => (
                        <StudioCard key={s.studioId} studio={s} />
                      ))}
                    </div>
                  </>
                )}
              </div>
            )}
          </div>
        </div>
      </main>

      {/* ── Footer ───────────────────────────────────────────────────────── */}
      <footer className="py-5 border-t border-border/40">
        <div className="max-w-6xl mx-auto px-4 flex flex-col page-md:flex-row items-center
                        justify-between gap-3 text-xs text-foreground/65">
          <span>© {new Date().getFullYear()} TattooOS. All rights reserved.</span>
          <nav aria-label="Footer links" className="flex items-center gap-4">
            <Link to="/map" className="hover:text-foreground/80 transition-colors">
              Map
            </Link>
            {!token && (
              <>
                <Link to="/client-register" className="hover:text-foreground/80 transition-colors">
                  Sign up
                </Link>
                <Link to="/register" className="hover:text-foreground/80 transition-colors">
                  Start free trial
                </Link>
              </>
            )}
          </nav>
        </div>
      </footer>
    </div>
  );
}
