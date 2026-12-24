import { matchPath } from "react-router-dom";

/**
 * The public pages with the help button. A list of where it is, not of where it isn't: a new page has none until someone
 * decides so. Left out on purpose: /embed (it shows inside other people's sites), /share, the payment pages,
 * /unsubscribe, and the sign-in, sign-up, password and email pages.
 */
const PAGES_WITH_HELP: readonly string[] = [
  "/", "/features", "/pricing", "/use/:page", "/faq", "/contact", "/map", "/discover", "/s/:slug", "/artist/:slug", "/book",
];

/** Signed in, "/" leads on to the person's own first page, and /book has the signed-in header with a button of its own. */
const SIGNED_OUT_ONLY: ReadonlySet<string> = new Set(["/", "/book"]);

export function hasPublicHelp(pathname: string, signedIn: boolean): boolean {
  return PAGES_WITH_HELP.some((path) => matchPath(path, pathname) !== null && !(signedIn && SIGNED_OUT_ONLY.has(path)));
}
