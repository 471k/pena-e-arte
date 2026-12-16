/** How long a signed storage link works, from its own X-Amz-Expires; null for a link that never expires. */
export function signedLinkLifetimeMs(url: string): number | null {
  const seconds = Number(queryOf(url)?.get("X-Amz-Expires") ?? NaN);
  return Number.isFinite(seconds) && seconds > 0 ? seconds * 1000 : null;
}

/** Does the file behind this address end in the extension? Looks at the path only: a signed link has a long query. */
export function hasExtension(url: string, extension: string): boolean {
  return url.split(/[?#]/, 1)[0].toLowerCase().endsWith(`.${extension}`);
}

function queryOf(url: string): URLSearchParams | null {
  const start = url.indexOf("?");
  return start < 0 ? null : new URLSearchParams(url.slice(start + 1));
}
