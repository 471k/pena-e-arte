import { discoverSearchPath } from "../homePage";
import type { SearchParts } from "./parseSearchQuery";

/** Discover's address for a search: `/discover?style=…&q=…&where=…` (REDESIGN-INK P2). */
export function searchPath(parts: SearchParts): string {
  return discoverSearchPath(parts.rest, parts.city ?? "", parts.style ?? "");
}
