import "leaflet/dist/leaflet.css";
import { divIcon } from "leaflet";
import { useEffect, type ReactElement, type ReactNode } from "react";
import { MapContainer, Marker, Popup, TileLayer, useMap } from "react-leaflet";
import { Link } from "react-router-dom";
import { MapPin } from "lucide-react";
import { useGetStudioMapQuery, type StudioMapItem } from "@/features/studios";
import { buildGoogleMapsDirectionsUrl, hasPinnedLocation } from "@/shared/utils/googleMaps";
import { DEFAULT_LAT, DEFAULT_LNG } from "../defaultLocation";
import { boundsAround, boundsOf, type MapBounds, type RadiusChoice } from "../discoverLocation";
import { MAP_DIRECTIONS, MAP_ERROR, MAP_REGION, MAP_VIEW_STUDIO, mapStudiosCount } from "../discoverCopy";
import { DiscoverErrorState } from "./DiscoverStates";

// Discover's map (DISCOVER-FIXES D7, 19 Dec 2026). Loaded on demand by DiscoverView.tsx. The full-page map at /map
// (features/map/StudioMapPage.tsx) stays as it is; this one shows the studios of the list it stands in for.

// The /map page's pin in the page's own colours: that one's near-black can't be seen on the ink map.
const studioPin = divIcon({
  className: "",
  html: `<svg xmlns="http://www.w3.org/2000/svg" viewBox="-1 -1 26 38" width="26" height="38" aria-hidden="true">
    <path d="M12 0C5.373 0 0 5.373 0 12c0 9 12 24 12 24S24 21 24 12C24 5.373 18.627 0 12 0z" style="fill:var(--color-primary);stroke:var(--color-foreground)" stroke-width="1.5"/>
    <circle cx="12" cy="12" r="4.5" style="fill:var(--color-foreground)"/>
  </svg>`,
  iconSize: [26, 38],
  iconAnchor: [13, 37],
  popupAnchor: [0, -38],
});

const DEFAULT_CENTER: [number, number] = [DEFAULT_LAT, DEFAULT_LNG];
const DEFAULT_ZOOM: number = 6;
/** A single pin, or a few in one street, shouldn't fill the map with one street. */
const MAX_FIT_ZOOM: number = 13;

// Leaflet's stylesheet isn't in a cascade layer, so it beats every utility that isn't marked important.
const POPUP_CLASS: string =
  "[&_.leaflet-popup-content-wrapper]:bg-card! [&_.leaflet-popup-content-wrapper]:text-card-foreground! "
  + "[&_.leaflet-popup-content-wrapper]:rounded-md! [&_.leaflet-popup-tip]:bg-card! [&_.leaflet-popup-close-button]:text-card-foreground!";
const POPUP_LINK: string = "block py-1 text-sm font-medium text-link! underline underline-offset-4";

/** Moves the map when the place, the distance or the pins change. An effect because the map is Leaflet's, not React's. */
function FitView({ bounds }: { bounds: MapBounds | null }): null {
  const map = useMap();
  const key: string = JSON.stringify(bounds);
  useEffect(() => {
    const target = JSON.parse(key) as MapBounds | null;
    if (target === null) map.setView(DEFAULT_CENTER, DEFAULT_ZOOM, { animate: false });
    else map.fitBounds(target, { padding: [24, 24], maxZoom: MAX_FIT_ZOOM, animate: false });
  }, [map, key]);
  return null;
}

export interface DiscoverMapProps {
  lat:     number | null;
  lng:     number | null;
  /** How far the list reaches. With a distance the map shows that area; with Anywhere, the pins. */
  radius:  RadiusChoice;
  /** Whether this studio is one of the list's. */
  isShown: (studio: StudioMapItem) => boolean;
  /** The list is still loading: no pins yet, and nothing to say about there being none. */
  busy:    boolean;
  /** What to say when there are no pins. */
  empty:   ReactNode;
}

export function DiscoverMap({ lat, lng, radius, isShown, busy, empty }: DiscoverMapProps): ReactElement {
  const { data: studios, isError, refetch } = useGetStudioMapQuery();
  if (isError && studios === undefined) return <DiscoverErrorState message={MAP_ERROR} onRetry={() => void refetch()} />;

  const pins: StudioMapItem[] = busy ? []
    : (studios ?? []).filter((studio) => hasPinnedLocation(studio.latitude, studio.longitude) && isShown(studio));
  const nothing: boolean = !busy && studios !== undefined && pins.length === 0;
  const bounds: MapBounds | null = radius !== "anywhere" && lat !== null && lng !== null
    ? boundsAround(lat, lng, radius)
    : boundsOf(pins.map((studio) => [studio.latitude, studio.longitude]));

  return (
    <div className="space-y-4">
      {/* Before the map, not after it: below a map this tall nobody would see why it has no pins. */}
      {nothing && empty}

      {/* isolate: Leaflet's own z-indexes go up to 1000 and would cover the page's header. */}
      <section
        aria-label={MAP_REGION}
        className="relative isolate h-[60vh] min-h-[360px] overflow-hidden rounded-md border border-border page-md:h-[640px]"
      >
        {/* No zoom on the mouse wheel: the map is part of a page that scrolls. */}
        <MapContainer center={DEFAULT_CENTER} zoom={DEFAULT_ZOOM} scrollWheelZoom={false} className="h-full w-full font-sans!">
          <TileLayer
            attribution='&copy; <a href="https://www.openstreetmap.org/copyright">OpenStreetMap</a> contributors'
            url="https://{s}.tile.openstreetmap.org/{z}/{x}/{y}.png"
          />
          <FitView bounds={bounds} />
          {pins.map((studio) => (
            // The title is the pin's name for screen readers: Leaflet makes it a button, and its picture has no text.
            <Marker key={studio.id} position={[studio.latitude, studio.longitude]} icon={studioPin} title={studio.name}>
              <Popup className={POPUP_CLASS}>
                <div className="min-w-[160px]">
                  <p className="my-0! text-sm font-semibold leading-tight">{studio.name}</p>
                  <p className="my-1! flex items-center gap-1 text-xs text-muted-foreground">
                    <MapPin className="h-3 w-3 shrink-0" aria-hidden="true" />
                    {studio.city}
                  </p>
                  <Link to={`/s/${studio.slug}`} className={POPUP_LINK}>{MAP_VIEW_STUDIO}</Link>
                  <a
                    href={buildGoogleMapsDirectionsUrl(studio.latitude, studio.longitude)}
                    target="_blank"
                    rel="noopener noreferrer"
                    className={POPUP_LINK}
                  >
                    {MAP_DIRECTIONS}
                  </a>
                </div>
              </Popup>
            </Marker>
          ))}
        </MapContainer>
      </section>

      {/* The same studios as a list, right after the map: pins are hard to reach one by one with a keyboard. */}
      {pins.length > 0 && (
        <div data-testid="map-studios">
          <h2 className="text-sm font-semibold">{mapStudiosCount(pins.length)}</h2>
          <ul className="mt-1 grid grid-cols-1 gap-x-4 page-md:grid-cols-2 page-lg:grid-cols-3">
            {pins.map((studio) => (
              <li key={studio.id} className="min-w-0">
                <Link
                  to={`/s/${studio.slug}`}
                  className="flex min-h-11 flex-wrap items-center gap-x-2 rounded-sm text-sm text-link underline-offset-4 hover:underline
                             focus-visible:outline-hidden focus-visible:ring-2 focus-visible:ring-ring"
                >
                  <span className="min-w-0 [overflow-wrap:anywhere]">{studio.name}</span>{" "}
                  <span className="text-muted-foreground">{studio.city}</span>
                </Link>
              </li>
            ))}
          </ul>
        </div>
      )}
    </div>
  );
}
