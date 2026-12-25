/**
 * Meta's pixel id, or null where the site has none (META-PIXEL). The one switch for all of it: without an id there is no
 * cookie choice, no "Cookie settings", no new text in the Privacy Policy and no script. Set at build time, in the
 * production image only (cd.yml).
 */
export function adPixelId(): string | null {
  const id: unknown = import.meta.env.VITE_META_PIXEL_ID;
  return typeof id === "string" && /^\d{10,20}$/.test(id) ? id : null;
}
