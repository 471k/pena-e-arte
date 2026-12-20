import { parseSearchQuery } from "./search/parseSearchQuery";

// Discover's one location (DISCOVER-FIXES D4, 19 Dec 2026): where, how far, and how the page came to know it. Both
// tabs read it; the location button shows it and the picker changes it.

export const RADII = [10, 25, 50, 100] as const;
export type Radius = (typeof RADII)[number];
/** How far: a distance, or no limit. In the address as `km` (absent means DEFAULT_RADIUS). */
export type RadiusChoice = Radius | "anywhere";
export const RADIUS_CHOICES: ReadonlyArray<RadiusChoice> = [...RADII, "anywhere"];
export const DEFAULT_RADIUS: Radius = 50;

/**
 * "Anywhere" as a distance (D5): 20,000 km is half the way round the Earth, so nothing is left out, and the visitor's
 * own point is still sent, so "Nearest" and the distances on the cards keep working. It isn't called "All of Albania":
 * the search knows Prishtina and the feed isn't limited to one country. The API accepts up to this much
 * (PublicEndpoints.cs, MaxNearbyRadiusKm).
 */
export const ANYWHERE_KM: number = 20_000;

/** The API returns at most this many studios (GetNearbyStudiosQuery.cs), so a full list is "40+", not "40". */
export const NEARBY_STUDIOS_MAX: number = 40;

export function radiusInKm(radius: RadiusChoice): number {
  return radius === "anywhere" ? ANYWHERE_KM : radius;
}

/** The `km` of an address; null when it has none, or one the picker doesn't offer. */
export function radiusFromParam(value: string | null): RadiusChoice | null {
  return RADIUS_CHOICES.find((choice) => String(choice) === value) ?? null;
}

/**
 * Where the location came from: the browser, the fallback city, or a city the visitor typed, picked or followed a
 * link to. Only the first two widen by themselves (D3): someone who named a city gets that city.
 */
export type LocationSource = "geo" | "default" | "search";

export type FeedSort = "newest" | "nearest";

export function sortFromParam(value: string | null): FeedSort {
  return value === "nearest" ? "nearest" : "newest";
}

export interface FoundPlace {
  /** The city as the address keeps it (`where`). */
  where: string;
  /** The city as the page shows it. */
  label: string;
  lat:   number;
  lng:   number;
}

export type CityLookup =
  | { ok: true; place: FoundPlace }
  | { ok: false; message: string };

export const CITY_NOT_FOUND: string = "Location not found. Try a different city name.";
export const CITY_LOOKUP_FAILED: string = "Could not reach location service. Try again.";

interface NominatimResult {
  lat:          string;
  lon:          string;
  display_name: string;
}

/**
 * Looks a city up by name (Nominatim). A town the search vocabulary knows is looked up and shown the way it is
 * written there, so "durres" becomes "Durrës"; anything else is shown as the service names it.
 */
export async function lookUpCity(typed: string): Promise<CityLookup> {
  const text: string = typed.trim();
  const parsed = parseSearchQuery(text);
  const known: string | null = parsed.style === null && parsed.rest === "" ? parsed.city : null;
  const where: string = known ?? text;
  try {
    const res: Response = await fetch(
      `https://nominatim.openstreetmap.org/search?format=json&q=${encodeURIComponent(where)}&limit=1`,
      { headers: { "Accept-Language": "en" } },
    );
    const results = (await res.json()) as NominatimResult[];
    if (results.length === 0) return { ok: false, message: CITY_NOT_FOUND };
    const [first] = results;
    const label: string = known ?? (first.display_name.split(",")[0].trim() || where);
    return { ok: true, place: { where, label, lat: parseFloat(first.lat), lng: parseFloat(first.lon) } };
  } catch {
    return { ok: false, message: CITY_LOOKUP_FAILED };
  }
}

/** The town a point is in, or "" when the service doesn't know one or doesn't answer. */
export async function cityAt(latitude: number, longitude: number): Promise<string> {
  try {
    const res: Response = await fetch(
      `https://nominatim.openstreetmap.org/reverse?format=json&lat=${latitude}&lon=${longitude}`,
      { headers: { "Accept-Language": "en" } },
    );
    const data = (await res.json()) as { address?: { city?: string; town?: string; village?: string } };
    return data.address?.city ?? data.address?.town ?? data.address?.village ?? "";
  } catch {
    return "";
  }
}

/** How the results are shown (D7). In the address as `view=map`; absent means the list. */
export type DiscoverView = "list" | "map";

export function viewFromParam(value: string | null): DiscoverView {
  return value === "map" ? "map" : "list";
}

/** South-west and north-east corners, as Leaflet takes them. */
export type MapBounds = [[number, number], [number, number]];

/** The square around a circle of `km` at a point: what the map shows for a distance. */
export function boundsAround(lat: number, lng: number, km: number): MapBounds {
  const KM_PER_DEGREE = 111.32;
  const up: number = km / KM_PER_DEGREE;
  // A degree of longitude gets shorter towards the poles.
  const across: number = km / (KM_PER_DEGREE * Math.max(Math.cos((lat * Math.PI) / 180), 0.01));
  return [[lat - up, lng - across], [lat + up, lng + across]];
}

/** The smallest box around the points; null when there are none. */
export function boundsOf(points: ReadonlyArray<readonly [number, number]>): MapBounds | null {
  if (points.length === 0) return null;
  const lats: number[] = points.map(([lat]) => lat);
  const lngs: number[] = points.map(([, lng]) => lng);
  return [[Math.min(...lats), Math.min(...lngs)], [Math.max(...lats), Math.max(...lngs)]];
}
