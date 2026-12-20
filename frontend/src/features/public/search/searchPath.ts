import { discoverSearchPath } from "../homePage";
import type { SearchParts } from "./parseSearchQuery";

/** Discover's address for a search: `/discover?style=…&q=…&where=…` (REDESIGN-INK P2). */
export function searchPath(parts: SearchParts): string {
  return discoverSearchPath(parts.rest, parts.city ?? "", parts.style ?? "");
}

/** The same search with no limit on distance: what a link that drops the city means ("in every city"). */
export function searchEverywherePath(parts: SearchParts): string {
  const path: string = searchPath(parts);
  return `${path}${path.includes("?") ? "&" : "?"}km=anywhere`;
}
