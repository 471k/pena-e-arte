// The one search field's words (REDESIGN-INK P2). Engineering's wording ships (D9); every string here is on
// Marketing's copy sheet (claude-shared/handoffs/code-to-marketing-redesign-ink-copy-sheet-2026-12-18.md).

import type { ArtistSuggestion } from "../publicApi";
import { inPlace, TAB_WORK } from "../discoverCopy";
import type { RadiusChoice } from "../discoverLocation";
import { styleLabel, type SearchParts } from "./parseSearchQuery";

export type ChipKind = "style" | "city" | "rest";

export const SEARCH_FIELD_LABEL: string = "Search styles, artists or cities";
export const SEARCH_FIELD_PLACEHOLDER: string = "e.g. fineline in Tirana";
export const SEARCH_FIELD_HINT: string =
  "Type it the way you'd say it, like \u201cJapanese sleeve artist\u201d or \u201cblackwork near Durrës\u201d.";
export const SEARCH_UNDERSTOOD_AS: string = "Understood as";
export const SEARCH_SUGGESTIONS_LABEL: string = "Suggestions";
export const SEARCH_SUGGESTION_ARTISTS: string = "Artists";
export const SEARCH_SUGGESTION_STYLES_AND_CITIES: string = "Styles and cities";
export const SEARCH_SUGGESTION_EVERY_CITY: string = "Every city";
export const SEARCH_SUGGESTION_EVERY_STYLE: string = "Every style";
export const SEARCH_SUBMIT: string = "Search";

/** The full-search suggestion's second line: "Search with both" when it holds a style and a city. */
export function searchSuggestionDetail(parts: SearchParts): string {
  return parts.style && parts.city ? "Search with both" : "Search";
}

/** An artist suggestion's second line: "Blackwork, Realism · Studio Hije, Durrës" (styles left out when none). */
export function artistSuggestionDetail(artist: ArtistSuggestion): string {
  const styles: string = artist.specializations.map(styleLabel).join(", ");
  const place: string = [artist.studioName, artist.city].filter((s) => s.trim() !== "").join(", ");
  return styles ? `${styles} \u00b7 ${place}` : place;
}

export function chipKindLabel(kind: ChipKind): string {
  return kind === "style" ? "Style" : kind === "city" ? "City" : "Words";
}

/** The chip's name for a screen reader: "Remove style: Blackwork". */
export function removeChipLabel(kind: ChipKind, value: string): string {
  return `Remove ${chipKindLabel(kind).toLowerCase()}: ${value}`;
}

// Discover (P2.4, P2.6)
/** The Studios tab's line when the search has words or a style it can't apply. */
export function studiosTabScopeLine(parts: SearchParts, city: string, radius: RadiusChoice): string {
  const what: string = parts.style && parts.rest.trim() ? "the style and your words" : parts.style ? "the style" : "your words";
  const where: string = radius === "anywhere" ? "" : ` ${inPlace(city, radius)}`;
  return `Showing every studio${where}. To filter by ${what}, open the ${TAB_WORK} tab.`;
}

/** No results (P2.6): "No studios in Elbasan do Japanese yet", "No studios in Elbasan yet", "No studios do Japanese yet". */
export function noResultsHeading(parts: SearchParts): string {
  const style: string | null = parts.style ? styleLabel(parts.style) : null;
  if (style && parts.city) return `No studios in ${parts.city} do ${style} yet`;
  if (parts.city) return `No studios in ${parts.city} yet`;
  return `No studios do ${style ?? "that"} yet`;
}
export const NO_RESULTS_LINE: string = "TattooOS is new, so studios are still joining. Try one of these instead.";
export function noResultsEveryCity(style: string): string {
  return `${styleLabel(style)} in every city`;
}
export function noResultsEveryStudioIn(city: string): string {
  return `Every studio in ${city}`;
}
export const NO_RESULTS_BROWSE_ALL: string = "Browse all studios";
