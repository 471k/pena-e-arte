/**
 * OPT2: the signed token from the email-preferences page's URL fragment (`/email-preferences#t=<token>`).
 * Browsers never send a fragment to a server, so the token stays out of every access log; the page posts it in a
 * request body.
 */
export function readPreferenceTokenFromHash(hash: string): string | null {
  const params = new URLSearchParams(hash.startsWith("#") ? hash.slice(1) : hash);
  const token = params.get("t");
  return token && token.length > 0 ? token : null;
}
