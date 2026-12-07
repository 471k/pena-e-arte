/**
 * Where the app starts when a location is unknown (LP3 D7, Phi 6 Dec 2026): Tirana.
 * Discover falls back to it when geolocation is denied, unavailable or times out, and the home page's
 * "Studios near Tirana" row reads around it. The Studio Map opens on it, and so does the studio location
 * picker (registration and Studio Settings) until a pin or the visitor's own location is known.
 * One place, so no two screens disagree.
 * (It was Lisbon until LP3, a leftover from before the product's launch market was Albania; the map and the
 * picker kept their own Lisbon constants until 7 Dec 2026.)
 */
export const DEFAULT_LAT: number = 41.3275;
export const DEFAULT_LNG: number = 19.8187;
export const DEFAULT_CITY: string = "Tirana, Albania";
