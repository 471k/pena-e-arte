import { afterEach, beforeEach, describe, expect, it, vi } from "vitest";

// META-PIXEL §5.2. Meta's script is never fetched here. `scriptArrives()` and `settingsArrive()` do what the real one does
// (read from version 2.9.451 on 25 Dec 2026): it empties the queue, locks itself at `init`, puts whatever comes meanwhile
// back into the queue, and works that off, with the address of that moment, once the pixel's settings are there.
const ID = "123456789012345";
const PREPARED = [["set", "autoConfig", false, ID], ["consent", "grant"], ["init", ID]];

type Pixel = typeof import("../metaPixel");
let pixel: Pixel;
let consent: typeof import("../adConsent");
let told: unknown[][];

const script = (): HTMLScriptElement | null => document.head.querySelector('script[src*="facebook"]');
/** The page the visitor is on, as the router and the address bar both say. */
function open(path: string): void {
  window.history.pushState(null, "", path);
  pixel.trackPage(window.location.pathname);
}
let isLocked = false;
function scriptArrives(): void {
  const fbq = window.fbq!;
  isLocked = false;
  fbq.callMethod = (...args) => {
    if (isLocked && args[0] !== "consent") { fbq.queue.push(args); return; }
    if (args[0] === "init") isLocked = true;
    told.push(args[0] === "track" ? [...args, window.location.pathname] : args);
  };
  workOffQueue();
}
function settingsArrive(): void {
  isLocked = false;
  workOffQueue();
}
function workOffQueue(): void {
  const fbq = window.fbq!;
  while (fbq.queue.length > 0 && !isLocked) fbq.callMethod!(...fbq.queue.shift()!);
}
/** Both are there, and the page view that was waiting has asked again. */
function ready(): void {
  scriptArrives();
  settingsArrive();
  vi.advanceTimersByTime(500);
}
const sent = (): string[] => told.filter(([command]) => command === "track").map(([, event, path]) => `${String(event)} ${String(path)}`);
const events = (): string[] => sent().map((line) => line.split(" ")[0]);

beforeEach(async () => {
  vi.useFakeTimers();
  vi.resetModules();
  vi.stubEnv("VITE_META_PIXEL_ID", ID);
  document.cookie = "tattooos_ad_cookies=; Path=/; Max-Age=0";
  consent = await import("../adConsent");
  pixel = await import("../metaPixel");
  told = [];
});
afterEach(() => {
  script()?.remove();
  delete window.fbq;
  delete window._fbq;
  document.cookie = "tattooos_ad_cookies=; Path=/; Max-Age=0";
  vi.clearAllTimers();
  vi.useRealTimers();
  vi.unstubAllEnvs();
  vi.restoreAllMocks();
  window.history.pushState(null, "", "/");
});

describe("before a yes, nothing", () => {
  it.each([
    ["without an answer", () => undefined],
    ["after Essential only", () => consent.saveAdChoice("essential")],
  ])("no script and no function on the four pages %s", (_when, answer) => {
    answer();
    for (const path of ["/features", "/pricing", "/faq", "/register"]) open(path);
    pixel.trackStudioSignUp();
    expect(script()).toBeNull();
    expect(window.fbq).toBeUndefined();
  });

  it.each(["", "abc", "123", "123456789012345678901"])("no script with the id %j, even after a yes", (id) => {
    vi.stubEnv("VITE_META_PIXEL_ID", id);
    consent.saveAdChoice("allow");
    open("/pricing");
    expect(script()).toBeNull();
  });

  it.each(["/", "/discover", "/login", "/dashboard", "/s/tinta-alma", "/book", "/register/artist", "/pricing/old"])(
    "no script on %s, even after a yes", (path) => {
      consent.saveAdChoice("allow");
      open(path);
      expect(script()).toBeNull();
    });
});

describe("after a yes", () => {
  beforeEach(() => consent.saveAdChoice("allow"));

  it("prepares Meta in exactly this order, and only then fetches its script, once", () => {
    // Written down here and compared below: start() swallows every error, a failed expectation too.
    const whenAdded: unknown[] = [];
    vi.spyOn(document.head, "append").mockImplementation((node) => {
      const { queue, disablePushState, allowDuplicatePageViews } = window.fbq!;
      whenAdded.push({ queue: [...queue], disablePushState, allowDuplicatePageViews });
      document.head.appendChild(node as Node);
    });
    open("/pricing");
    open("/faq");
    expect(whenAdded).toEqual([{ queue: PREPARED, disablePushState: true, allowDuplicatePageViews: true }]);
    expect(script()!.src).toBe("https://connect.facebook.net/en_US/fbevents.js");
    expect(script()!.async).toBe(true);
  });

  it.each(["/features", "/PRICING", "/faq/", "/Register/"])("counts %s", (path) => {
    open(path);
    ready();
    expect(events()).toEqual(["PageView"]);
  });

  it("one PageView for each visit to a page, not for each time the router says something", () => {
    open("/features");
    ready();
    pixel.trackPage("/features");
    pixel.trackPage("/features/");
    open("/pricing");
    open("/discover");
    open("/pricing");
    expect(events()).toEqual(["PageView", "PageView", "PageView"]);
  });

  it("a page left before the script came is not sent, and the one the visitor is on then is", () => {
    open("/pricing");
    open("/login");
    ready();
    expect(sent()).toEqual([]);
    open("/faq");
    expect(sent()).toEqual(["PageView /faq"]);
  });

  it("a page left while Meta waits for its settings is not sent either, not even with the next page's address", () => {
    open("/pricing");
    scriptArrives();
    vi.advanceTimersByTime(1000);
    expect(window.fbq!.queue).toEqual([]); // nothing of ours waits in there
    open("/login");
    settingsArrive();
    vi.advanceTimersByTime(60_000);
    expect(sent()).toEqual([]);
  });

  it("the address bar decides, not what we were told: with the back button it changes before the router says so", () => {
    open("/pricing");
    window.history.pushState(null, "", "/dashboard");
    ready();
    pixel.trackStudioSignUp();
    expect(sent()).toEqual([]);
  });

  it("someone who stays is counted once the slow script is there, and asked about for half a minute only", () => {
    open("/pricing");
    vi.advanceTimersByTime(20_000);
    ready();
    vi.advanceTimersByTime(60_000);
    expect(sent()).toEqual(["PageView /pricing"]);

    open("/login");
    expect(vi.getTimerCount()).toBe(0);
  });

  it("stops asking when the script never comes", () => {
    open("/pricing");
    vi.advanceTimersByTime(30_000);
    expect(vi.getTimerCount()).toBe(0);
  });

  it.each([
    ["", true], ["https://www.facebook.com/", true], ["http://localhost/", true], ["http://localhost/Pricing/", true],
    ["http://localhost/reset-password?token=secret", false], ["http://localhost/share/secret", false],
    ["http://localhost/dashboard", false], ["not an address", false],
  ])("Meta also reads where the page was opened from (%j): counted %s", (referrer, isCounted) => {
    vi.spyOn(document, "referrer", "get").mockReturnValue(referrer);
    open("/pricing");
    expect(script() !== null).toBe(isCounted);
    if (isCounted) ready();
    pixel.trackStudioSignUp();
    expect(told.length > 0).toBe(isCounted);
  });

  it("a studio sign-up is one event without details", () => {
    open("/register");
    ready();
    pixel.trackStudioSignUp();
    expect(told.at(-1)).toEqual(["track", "CompleteRegistration", "/register"]);
    expect(events()).toEqual(["PageView", "CompleteRegistration"]);
  });

  it("a sign-up that finishes before Meta is ready is not sent, then or later", () => {
    open("/register");
    pixel.trackStudioSignUp();
    scriptArrives();
    pixel.trackStudioSignUp();
    settingsArrive();
    vi.advanceTimersByTime(60_000);
    expect(events()).toEqual(["PageView"]);
  });

  it("nothing is thrown when Meta's function throws, or when its script can't be fetched", () => {
    open("/register");
    script()!.dispatchEvent(new Event("error"));
    expect(() => pixel.trackStudioSignUp()).not.toThrow();
    ready();
    window.fbq!.callMethod = () => { throw new Error("broken"); };
    vi.spyOn(Storage.prototype, "removeItem").mockImplementation(() => { throw new DOMException("blocked", "SecurityError"); });
    expect(() => { pixel.trackStudioSignUp(); open("/faq"); consent.saveAdChoice("essential"); pixel.followAdChoice(); }).not.toThrow();
  });
});

describe("changing the answer", () => {
  it("withdrawing stops it at once, tells Meta, and removes its cookies; a second yes needs no second init", () => {
    consent.saveAdChoice("allow");
    open("/pricing");
    ready();
    document.cookie = "_fbp=fb.0.1.2; Path=/";
    document.cookie = "_fbc=fb.0.1.3; Path=/";

    consent.saveAdChoice("essential");
    pixel.followAdChoice();
    pixel.followAdChoice(); // the window got the focus: nothing new to say
    open("/faq");
    open("/register");
    pixel.trackStudioSignUp();
    expect(told.slice(PREPARED.length)).toEqual([["track", "PageView", "/pricing"], ["consent", "revoke"]]);
    expect(document.cookie).not.toMatch(/_fb[pc]/);

    consent.saveAdChoice("allow");
    pixel.followAdChoice();
    expect(told.slice(PREPARED.length + 2)).toEqual([["consent", "grant"], ["track", "PageView", "/register"]]);
    expect(document.head.querySelectorAll('script[src*="facebook"]')).toHaveLength(1);
  });

  it("the answer alone is enough: nothing leaves between a withdrawal elsewhere and our hearing of it", () => {
    consent.saveAdChoice("allow");
    open("/pricing");
    ready();
    document.cookie = "tattooos_ad_cookies=essential; Path=/"; // the other address
    open("/faq");
    expect(events()).toEqual(["PageView"]);
  });

  it("withdrawing before the script came leaves nothing to send", () => {
    consent.saveAdChoice("allow");
    open("/pricing");
    consent.saveAdChoice("essential");
    pixel.followAdChoice();
    ready();
    expect(told).toEqual([...PREPARED, ["consent", "revoke"]]);
  });

  it("a yes on the page itself counts that page, once", () => {
    open("/pricing");
    consent.saveAdChoice("allow");
    pixel.followAdChoice();
    ready();
    pixel.followAdChoice();
    expect(events()).toEqual(["PageView"]);
  });

  it("clears what a withdrawal on the other address left behind, and nothing of ours", () => {
    document.cookie = "_fbp=fb.0.1.2; Path=/";
    for (const key of ["multiFbc", "fbcEbpOrigin", "lastExternalReferrer", "lastExternalReferrerTime", "cookie-consent"]) localStorage.setItem(key, "x");
    pixel.followAdChoice();
    expect(document.cookie).not.toContain("_fbp");
    expect(Object.keys(localStorage)).toEqual(["cookie-consent"]);
    expect(script()).toBeNull();
    localStorage.clear();
  });
});
