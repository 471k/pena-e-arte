import { useRef, type ReactElement, type ReactNode } from "react";
import { useGetNearbyStudiosQuery, type NearbyStudioResponse } from "../publicApi";
import { DEFAULT_LAT, DEFAULT_LNG } from "../defaultLocation";
import { radiusInKm, type DiscoverView, type LocationSource, type RadiusChoice } from "../discoverLocation";
import {
  EMPTY_SEE_WORK,
  EMPTY_STUDIOS_ANYWHERE,
  emptyStudiosHeading,
  inPlace,
  MAP_EMPTY,
  onlyNear,
  STUDIOS_ERROR,
  studiosCount,
  studiosWhilePending,
  widenedNotice,
} from "../discoverCopy";
import { NoSearchResults } from "../search/NoSearchResults";
import type { SearchParts } from "../search/parseSearchQuery";
import { studiosTabScopeLine } from "../search/searchCopy";
import { StudioCard, StudioSkeleton } from "./StudioCard";
import { MapView, ViewSwitch } from "./DiscoverView";
import { DiscoverEmptyState, DiscoverErrorState, ResultBar, WidenedNotice, type EmptyAction } from "./DiscoverStates";

interface DiscoverStudiosProps {
  /** The studio cards, or the same studios on a map (D7). */
  view:           DiscoverView;
  onViewChange:   (view: DiscoverView) => void;
  lat:            number | null;
  lng:            number | null;
  radius:         RadiusChoice;
  locationSource: LocationSource;
  /** The place's name; "" when the point is known but its town isn't. */
  city:           string;
  /** The page's search. This tab uses its city only, and says so when there is more. */
  search:         SearchParts;
  onSearch:       (parts: SearchParts) => void;
  /** See PortfolioFeed's props of the same names. */
  stayNear:       boolean;
  onStayNear:     () => void;
  onRadiusChange: (radius: RadiusChoice) => void;
  onSeeWork:      () => void;
}

/** Discover's Studios tab: the studios around the page's location, nearest first (the API's order). */
export function DiscoverStudios({
  view, onViewChange, lat, lng, radius, locationSource, city, search, onSearch, stayNear, onStayNear, onRadiusChange, onSeeWork,
}: DiscoverStudiosProps): ReactElement {
  const panelRef = useRef<HTMLDivElement>(null);
  // Until the browser's location question is answered (which may be never) there is no "near": list studios from
  // everywhere, as the Tattoo work tab shows everyone's work. The located query takes over as soon as there is a point.
  const located: boolean = lat !== null && lng !== null;
  const scope: RadiusChoice = located ? radius : "anywhere";
  const near = useGetNearbyStudiosQuery({ lat: lat ?? DEFAULT_LAT, lng: lng ?? DEFAULT_LNG, radiusKm: radiusInKm(scope) });

  const leftOut: boolean = search.style !== null || search.rest.trim() !== "";
  // D3, the same rule as the work feed's (PortfolioFeed.tsx).
  const mayWiden: boolean = located && near.currentData?.length === 0 && radius !== "anywhere" && locationSource !== "search"
    && !stayNear && !leftOut;
  const wide = useGetNearbyStudiosQuery({ lat: lat ?? 0, lng: lng ?? 0, radiusKm: radiusInKm("anywhere") }, { skip: !mayWiden });
  const widePending: boolean = mayWiden && wide.currentData === undefined && !wide.isError;
  const wideIsEmpty: boolean = mayWiden && wide.currentData?.length === 0;
  const widened: boolean = mayWiden && wide.currentData !== undefined && !wideIsEmpty;

  const shown = widened ? wide : near;
  const studios: NearbyStudioResponse[] = shown.currentData ?? [];
  const failed:  boolean = shown.isError && shown.currentData === undefined;
  const loading: boolean = !failed && (shown.currentData === undefined || widePending);
  const empty:   boolean = !loading && !failed && studios.length === 0;

  // The focus goes to the results when the button that changed them is taken off the page.
  function thenFocusResults(run: () => void): () => void {
    return () => {
      run();
      panelRef.current?.focus();
    };
  }

  const emptyActions: EmptyAction[] = [
    ...(scope !== "anywhere" && !wideIsEmpty
      ? [{ label: EMPTY_STUDIOS_ANYWHERE, run: thenFocusResults(() => onRadiusChange("anywhere")) }] : []),
    { label: EMPTY_SEE_WORK, run: onSeeWork },
  ];

  const studioIds: ReadonlySet<string> = new Set(studios.map((studio) => studio.studioId));
  function emptyState(heading: string): ReactNode {
    return search.city !== null
      ? <NoSearchResults parts={search} onSearch={onSearch} />
      : <DiscoverEmptyState heading={heading} actions={emptyActions} />;
  }

  return (
    <div ref={panelRef} tabIndex={-1} className="space-y-4 outline-hidden">
      {/* One or the other, so one wrapper: two empty regions would leave two gaps. Like the notice's, the pending
          line's region is always there and only its text comes and goes. */}
      <div>
        <WidenedNotice
          text={widened ? widenedNotice(city, "studios") : null}
          action={onlyNear(city)}
          onAction={thenFocusResults(onStayNear)}
        />
        <div role="status">
          {!located && studios.length > 0 && (
            <p className="text-sm text-muted-foreground" data-testid="studios-pending-line">{studiosWhilePending(city)}</p>
          )}
        </div>
      </div>

      <ResultBar text={loading || failed ? "" : studiosCount(studios.length, inPlace(city, widened ? "anywhere" : scope))}>
        <ViewSwitch view={view} onViewChange={onViewChange} className="inline-flex page-md:hidden" />
      </ResultBar>

      {view === "list" && loading && <StudioSkeleton />}

      {failed && <DiscoverErrorState message={STUDIOS_ERROR} onRetry={() => void shown.refetch()} />}

      {view === "list" && empty && emptyState(emptyStudiosHeading(city, scope))}

      {/* P2.4: the nearby query takes no style or words; say so rather than seem to apply them. */}
      {!loading && studios.length > 0 && leftOut && (
        <p className="text-sm text-muted-foreground" data-testid="studios-scope-line">
          {studiosTabScopeLine(search, city, scope)}
        </p>
      )}

      {view === "map" && !failed && (
        <MapView
          lat={lat}
          lng={lng}
          radius={widened ? "anywhere" : scope}
          isShown={(studio) => studioIds.has(studio.id)}
          busy={loading}
          empty={emptyState(MAP_EMPTY)}
        />
      )}

      {view === "list" && !loading && studios.length > 0 && (
        <div className="grid grid-cols-1 gap-4 page-md:grid-cols-2 page-lg:grid-cols-3">
          {studios.map((studio) => (
            <StudioCard key={studio.studioId} studio={studio} />
          ))}
        </div>
      )}
    </div>
  );
}
