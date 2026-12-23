/**
 * A `?redirect=` value as a path of this site, or "" when it leads anywhere else. The value comes from the address bar,
 * so it is resolved the way a browser would: "//host", "/\host" and "/<tab>/host" all name another site. React Router
 * refuses those, but by throwing, which left people on a sign-in page that did nothing after a correct password.
 */
export function safeRedirect(raw: string | null): string {
  if (!raw?.startsWith("/")) return "";
  try {
    const url = new URL(raw, window.location.origin);
    return url.origin === window.location.origin ? url.pathname + url.search + url.hash : "";
  } catch {
    return "";
  }
}
