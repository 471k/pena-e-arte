/**
 * Where the public pages start when the visitor's location is unknown (LP3 D7, Phi 6 Dec 2026): Tirana.
 * Discover falls back to it when geolocation is denied, unavailable or times out, and the home page's
 * "Studios near Tirana" row reads around it. One place, so `/` and `/discover` never disagree.
 * (It was Lisbon until LP3, a leftover from before the product's launch market was Albania.)
 */
export const DEFAULT_LAT: number = 41.3275;
export const DEFAULT_LNG: number = 19.8187;
export const DEFAULT_CITY: string = "Tirana, Albania";
