import type { RadiusChoice } from "./discoverLocation";
import { NEARBY_STUDIOS_MAX } from "./discoverLocation";
import { DEFAULT_CITY } from "./defaultLocation";

// Discover's own words (DISCOVER-FIXES, 19 Dec 2026). Engineering's wording ships (D9); every string here is on
// Marketing's copy sheet (claude-shared/handoffs/code-to-marketing-discover-copy-sheet-2026-12-19.md).
// `city` is "" while the visitor's point is known but its town isn't: the words then say "near you", never a
// city nobody checked.

export const DISCOVER_HEADING_WORK: string = "Find tattoo work";
export const DISCOVER_HEADING_STUDIOS: string = "Find a studio";
export const TAB_WORK: string = "Tattoo work";
export const TAB_STUDIOS: string = "Studios";

// The location button and its picker
export const LOCATION_PENDING: string = "Finding your location…";
export const LOCATION_PICKER_TITLE: string = "Where should we look?";
export const LOCATION_CITY_LABEL: string = "City or town";
export const LOCATION_USE_MINE: string = "Use my location";
export const LOCATION_DISTANCE_LABEL: string = "How far";
export const LOCATION_CANCEL: string = "Cancel";
export const LOCATION_SUBMIT: string = "Show results";
export const LOCATION_CITY_REQUIRED: string = "Type a city or town, or choose Anywhere.";

export function radiusLabel(radius: RadiusChoice): string {
  return radius === "anywhere" ? "Anywhere" : `${radius} km`;
}

/** The button's whole text, which is also its accessible name (WCAG 2.5.3). */
export function locationButtonText(city: string, radius: RadiusChoice): string {
  if (radius === "anywhere") return city ? `${city} · Anywhere` : "Anywhere";
  return `Near ${city || "you"} · ${radius} km`;
}

/** After "Use my location" that the browser refused or couldn't answer. */
export function locationFailed(fallbackCity: string): string {
  return `We couldn't find your location, so you're seeing ${fallbackCity}. You can type another city instead.`;
}

// Filters
export const FILTER_SHOW: string = "Show";
export const FILTER_STYLE: string = "Style";
export const ALL_STYLES: string = "All styles";

// The result bar
export const SORT_LABEL: string = "Sort";
export const SORT_NEWEST: string = "Newest";
export const SORT_NEAREST: string = "Nearest";

/** "in Tirana", "near you", or "everywhere". */
export function inPlace(city: string, radius: RadiusChoice): string {
  if (radius === "anywhere") return "everywhere";
  return city ? `in ${city}` : "near you";
}

/** "8 works in Tirana". Without a total (no X-Total-Count header) it says no number rather than a wrong one. */
export function worksCount(total: number, place: string): string {
  if (Number.isNaN(total)) return `Tattoo work ${place}`;
  return `${total} ${total === 1 ? "work" : "works"} ${place}`;
}

export function studiosCount(shown: number, place: string): string {
  const count: string = shown >= NEARBY_STUDIOS_MAX ? `${NEARBY_STUDIOS_MAX}+` : String(shown);
  return `${count} ${shown === 1 ? "studio" : "studios"} ${place}`;
}

// Automatic widening (D3)
export function widenedNotice(city: string, what: "work" | "studios"): string {
  return `Nothing near ${city || "you"} yet, so you're seeing ${what} from everywhere.`;
}
export function onlyNear(city: string): string {
  return `Only near ${city || "you"}`;
}

// The Studios tab before the page knows where to look (DISCOVER-LEFTOVERS, 20 Dec 2026). `city` is the one a link
// named, while it is being looked up. The cards show a distance, so the line says what it is measured from.
export function studiosWhilePending(city: string): string {
  return `Finding ${city || "your location"}… Meanwhile, here are studios from everywhere. Distances are from ${DEFAULT_CITY.split(",")[0]}.`;
}

// Empty and error states
export function emptyLine(ways: number): string {
  return `TattooOS is new, so studios are still joining.${ways > 1 ? " Try one of these:" : ""}`;
}
export const EMPTY_ALL_WORK: string = "All work";
export const EMPTY_BROWSE_WORK: string = "Browse all work";
export const EMPTY_BROWSE_STUDIOS: string = "Browse studios";
export const EMPTY_SEE_WORK: string = "See tattoo work";
export const EMPTY_STUDIOS_ANYWHERE: string = "Studios anywhere";
export const WORK_ERROR: string = "Couldn't load tattoo work. Check your connection and try again.";
export const STUDIOS_ERROR: string = "Couldn't load studios. Check your connection and try again.";
export const TRY_AGAIN: string = "Try again";

export interface EmptyWork {
  /** The style's label, or "". */
  style:    string;
  /** The category's value (categoryConstants.ts), or "". */
  category: string;
  words:    string;
  city:     string;
  radius:   RadiusChoice;
}

/** "No work in Tirana yet", "No healed Fineline work in Tirana yet", "No work matching “koi” yet". */
export function emptyWorkHeading({ style, category, words, city, radius }: EmptyWork): string {
  return [
    "No",
    category === "fresh" || category === "healed" ? category : "",
    style,
    category === "design" ? "flash or designs" : "work",
    words ? `matching “${words}”` : "",
    radius === "anywhere" ? "" : inPlace(city, radius),
    "yet",
  ].filter((part) => part !== "").join(" ");
}

export function emptyStudiosHeading(city: string, radius: RadiusChoice): string {
  return radius === "anywhere" ? "No studios yet" : `No studios ${inPlace(city, radius)} yet`;
}

/** "Fineline anywhere"; with no style, "Tattoo work anywhere". */
export function workAnywhere(style: string): string {
  return `${style || TAB_WORK} anywhere`;
}

/** "Every style in Tirana", or "Every style" when the search is already everywhere. */
export function everyStyle(city: string, radius: RadiusChoice): string {
  return radius === "anywhere" ? "Every style" : `Every style ${inPlace(city, radius)}`;
}

// The List / Map switch (D7)
export const VIEW_LABEL: string = "View";
export const VIEW_LIST: string = "List";
export const VIEW_MAP: string = "Map";
export const MAP_REGION: string = "Map of studios";
export const MAP_WORK_NOTE: string = "Pins show the studios behind the work in the list.";
export const MAP_EMPTY: string = "No studios to show on the map here yet.";
export const MAP_VIEW_STUDIO: string = "View studio →";
export const MAP_DIRECTIONS: string = "Get directions →";
export const MAP_ERROR: string = "Couldn't load the map's studios. Check your connection and try again.";
export const MAP_CHUNK_ERROR: string = "Couldn't load the map. Check your connection and try again.";

export function mapStudiosCount(count: number): string {
  return `${count} ${count === 1 ? "studio" : "studios"} on the map`;
}

// The studio line (D11)
export const STUDIO_LINE: string = "Run a tattoo studio?";
export const STUDIO_LINE_LINK: string = "Start your free trial";
