// The public home page's rules (LP3, 6 Dec 2026), outside the component so it stays fast-refresh friendly.

// S2 / S3 thresholds (LP3 D3, D4, D6): the rows switch on by themselves once enough studios have published.
/** "Featured" = nearest to Tirana within this radius (D6; F1 in the PR: studios elsewhere in Albania don't count). */
export const HOME_NEARBY_RADIUS_KM: number = 100;
/** The studios row shows only from this many studios; below it, the one-line studio invitation (D3). */
export const HOME_NEARBY_MIN: number = 3;
/** At most this many cards in the row (D6). */
export const HOME_NEARBY_MAX: number = 6;
/** The latest-work strip shows only when the feed returns this many photos (D4); the page asks for exactly this many. */
export const HOME_LATEST_MIN: number = 12;
/** Discover's feed radius when there is no location (PortfolioFeed); ignored by the API without lat/lng. */
export const FEED_RADIUS_KM: number = 50;

/**
 * `/discover` with the search's non-empty parts as `style`, `q` and `where` (D11; `style` since REDESIGN-INK P2,
 * from the one field's parser), or plain `/discover`.
 */
export function discoverSearchPath(what: string, where: string, style: string = ""): string {
  const params: URLSearchParams = new URLSearchParams();
  if (style.trim()) params.set("style", style.trim());
  if (what.trim()) params.set("q", what.trim());
  if (where.trim()) params.set("where", where.trim());
  const query: string = params.toString();
  return query ? `/discover?${query}` : "/discover";
}
