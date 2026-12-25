import { adChoice, siteDomain } from "./adConsent";
import { adPixelId } from "./adPixelId";

// Meta's pixel (META-PIXEL, 24 Dec 2026): how many visitors of our pages for studios came from an ad, and how many of them
// signed a studio up. Only for visitors who allowed it, only on the four pages below, and without anything about the person.

const SCRIPT_SRC = "https://connect.facebook.net/en_US/fbevents.js";
/** The pages our ads lead to. The script is never fetched on another page, and nothing is sent from one. */
const PAGES: ReadonlySet<string> = new Set(["/features", "/pricing", "/faq", "/register"]);
/** What Meta's script can leave in the browser, read from the script itself (25 Dec 2026). None of these names is ours. */
const META_COOKIES = ["_fbp", "_fbc", "_fbleid"] as const;
const META_STORAGE = ["multiFbc", "fbcEbpOrigin", "lastExternalReferrer", "lastExternalReferrerTime"] as const;

type FbqArguments =
  | [command: "set", key: "autoConfig", value: false, pixelId: string]
  | [command: "consent", state: "grant" | "revoke"]
  | [command: "init", pixelId: string]
  | [command: "track", event: "PageView" | "CompleteRegistration"];

/** Meta's queue function, as far as we use it. Their script takes it over: it empties `queue` and sets `callMethod`. */
interface Fbq {
  (...args: FbqArguments): void;
  callMethod?: (...args: FbqArguments) => void;
  queue: FbqArguments[];
  push: Fbq;
  loaded: boolean;
  version: string;
  disablePushState?: boolean;
  allowDuplicatePageViews?: boolean;
}

declare global {
  interface Window {
    fbq?: Fbq;
    _fbq?: Fbq;
  }
}

/** How often, and how many times, a page view asks again whether Meta is ready: half a minute, for a slow phone. */
const RETRY_MS = 500;
const MAX_TRIES = 60;

let started = false;
/** What Meta was told last. */
let granted = false;
/** The page the visitor is on, and whether Meta has its PageView. */
let visit: { path: string; counted: boolean; tries: number } | null = null;
let retry: number | undefined;

/** React Router matches in any case and with a slash at the end, so this does too. */
const normalise = (path: string): string => path.toLowerCase().replace(/\/+$/, "") || "/";
const isOurPage = (path: string): boolean => PAGES.has(normalise(path));

/**
 * Meta also reads which page this one was opened from, and between two pages of ours a browser says so in full. Someone who
 * came from a password link or a shared design (their address holds a secret) isn't counted at all.
 */
function cameFromHarmlessPage(): boolean {
  if (!document.referrer) return true;
  try {
    const from = new URL(document.referrer);
    return from.origin !== window.location.origin || from.pathname === "/" || isOurPage(from.pathname);
  } catch {
    return false;
  }
}

/** Nothing about Meta may ever change what the visitor sees: a script that is blocked, slow or broken is their loss only. */
function quietly(action: () => void): void {
  try {
    action();
  } catch {
    // On purpose.
  }
}

function start(pixelId: string): void {
  if (started) return;
  started = true;
  granted = true;
  quietly(() => {
    const fbq = ((...args: FbqArguments): void => {
      if (fbq.callMethod) fbq.callMethod(...args);
      else fbq.queue.push(args);
    }) as Fbq;
    fbq.push = fbq;
    fbq.loaded = true;
    fbq.version = "2.0";
    fbq.queue = [];
    fbq.disablePushState = true; // no PageView of its own when the route changes: it would report signed-in pages
    fbq.allowDuplicatePageViews = true; // or only the first page of a visit counts
    window.fbq = fbq;
    window._fbq = fbq;
    fbq("set", "autoConfig", false, pixelId); // no button clicks, no page details
    fbq("consent", "grant");
    fbq("init", pixelId); // no third argument: Advanced Matching stays off

    const script = document.createElement("script");
    script.src = SCRIPT_SRC;
    script.async = true;
    document.head.append(script);
  });
}

/**
 * The one place an event leaves from; it says whether the event left. Meta reads the page's address when it sends, not when
 * it is asked, and its script holds events back in `queue` until the pixel's own settings have arrived too. So an event
 * that is still in there is taken out again: a missing count is better than a dashboard address at Meta.
 */
function send(event: "PageView" | "CompleteRegistration"): boolean {
  const fbq = window.fbq;
  if (!fbq?.callMethod || adChoice() !== "allow" || !isOurPage(window.location.pathname)) return false;
  quietly(() => fbq("track", event));
  const waiting = fbq.queue.findIndex(([command]) => command === "track");
  if (waiting === -1) return true;
  fbq.queue.splice(waiting);
  return false;
}

/** Tells Meta about the page the visitor is on, once it can be told, and only while they are still there. */
function countVisit(): void {
  window.clearTimeout(retry);
  const pixelId = adPixelId();
  if (!pixelId || !visit || visit.counted || !isOurPage(visit.path) || adChoice() !== "allow" || !cameFromHarmlessPage()) return;
  start(pixelId);
  visit.counted = send("PageView");
  if (!visit.counted && ++visit.tries < MAX_TRIES) retry = window.setTimeout(countVisit, RETRY_MS);
}

/** Call it with every address the visitor opens: leaving a page is what makes the next visit to it a new one. */
export function trackPage(pathname: string): void {
  const path = normalise(pathname);
  if (visit?.path !== path) visit = { path, counted: false, tries: 0 };
  countVisit();
}

/** A studio was created. Call it once, before anything leads away from the page. */
export function trackStudioSignUp(): void {
  send("CompleteRegistration");
}

/** Brings Meta in line with the visitor's answer: at the start, and whenever it may have changed. */
export function followAdChoice(): void {
  const isAllowed = adChoice() === "allow";
  if (started && isAllowed !== granted) {
    granted = isAllowed;
    quietly(() => window.fbq?.("consent", isAllowed ? "grant" : "revoke"));
  }
  if (isAllowed) countVisit();
  else removeMetaCookies();
}

/** Removes what Meta left in this browser. It sets its cookies for the widest domain it can, so every form goes. */
export function removeMetaCookies(): void {
  quietly(() => META_STORAGE.forEach((key) => localStorage.removeItem(key)));
  quietly(() => {
    const host = window.location.hostname;
    const domain = siteDomain(host);
    for (const name of META_COOKIES)
      for (const scope of ["", `; Domain=${host}`, ...(domain ? [`; Domain=${domain}`] : [])])
        document.cookie = `${name}=; Path=/; Max-Age=0${scope}`;
  });
}
